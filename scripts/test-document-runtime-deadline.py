"""Offline controls for Contact image deadline admission; no network or processes."""
import datetime as dt
import email.utils
import importlib.util
import io
import json
from pathlib import Path
import unittest
from unittest.mock import patch
import os
from urllib.error import HTTPError

spec = importlib.util.spec_from_file_location('deadline', Path(__file__).with_name('document-runtime-deadline.py'))
deadline = importlib.util.module_from_spec(spec)
spec.loader.exec_module(deadline)
NOW = dt.datetime(2026, 1, 1, tzinfo=dt.timezone.utc)

class FrozenDateTime(dt.datetime):
    @classmethod
    def now(cls, tz=None): return NOW

class Response:
    status = 200
    def __init__(self, date=NOW, body=b'{}', headers=None):
        self.headers = headers if headers is not None else {'Date': email.utils.format_datetime(date, usegmt=True)}
        self.body = body
    def __enter__(self): return self
    def __exit__(self, *args): return False
    def read(self, size): return self.body[:size]

class AdmissionTests(unittest.TestCase):
    url = deadline.ROOT + '123/attempts/2'

    def test_scoped_authentication_for_both_metadata_endpoints(self):
        with patch.dict(os.environ, {'DOCUMENT_RUN_METADATA_TOKEN': 'offline-test-token'}), \
             patch.object(deadline.dt, 'datetime', FrozenDateTime), \
             patch.object(deadline, 'open_metadata', return_value=Response()) as api:
            for url in (self.url, self.url + '/jobs?per_page=100'):
                self.assertEqual(({}, NOW), deadline.fetch(url))
                req = api.call_args.args[0]
                self.assertEqual('Bearer offline-test-token', req.get_header('Authorization'))
                self.assertNotIn('Authorization', req.headers)
                self.assertEqual(url, req.full_url)
                self.assertEqual('GET', req.get_method())

    def test_missing_token_or_unexpected_url_never_opens_connection(self):
        env = 'DOCUMENT_RUN_METADATA_TOKEN'
        with patch.dict(os.environ, {env: ''}), patch.object(deadline, 'open_metadata') as api:
            with self.assertRaisesRegex(ValueError, 'missing or invalid metadata token'):
                deadline.fetch(self.url)
            os.environ[env] = 'offline-test-token'
            for url in ('https://example.invalid/', self.url + '/logs', self.url + '?unexpected=1'):
                with self.subTest(url=url), self.assertRaisesRegex(ValueError, 'unexpected metadata URL'):
                    deadline.fetch(url)
            api.assert_not_called()

    def test_opaque_token_supports_current_github_format_and_rejects_newlines(self):
        env = 'DOCUMENT_RUN_METADATA_TOKEN'
        token = 'ghs_12345_eyJhbGciOiJIUzI1NiJ9.cGF5bG9hZA.c2lnbmF0dXJl'
        with patch.dict(os.environ, {env: token}), \
             patch.object(deadline.dt, 'datetime', FrozenDateTime), \
             patch.object(deadline, 'open_metadata', return_value=Response()) as api:
            self.assertEqual(({}, NOW), deadline.fetch(self.url))
            self.assertEqual('Bearer ' + token, api.call_args.args[0].get_header('Authorization'))
            api.reset_mock()
            for invalid in (token + '\r\nUnexpected: value', token + '\n', token + ' '):
                with self.subTest(), patch.dict(os.environ, {env: invalid}):
                    with self.assertRaisesRegex(ValueError, 'missing or invalid metadata token'):
                        deadline.fetch(self.url)
            api.assert_not_called()

    def test_redirect_is_not_followed(self):
        self.assertIsNone(deadline.NoRedirect().redirect_request(None, None, 302, '', {}, 'https://example.invalid/'))

    def test_http_diagnostic_reports_only_static_endpoint_and_bounded_status(self):
        from contextlib import redirect_stderr
        for status in (403, 429, 700):
            error = HTTPError('https://example.invalid/private', status, 'sensitive body', None, None)
            captured = io.StringIO()
            with self.subTest(status=status), patch.object(deadline, 'fetch', side_effect=error), redirect_stderr(captured):
                with self.assertRaises(HTTPError):
                    deadline.fetch_labeled('https://example.invalid/private', 'jobs')
            expected = status if status <= 599 else 'unknown'
            self.assertEqual(f'Document runtime metadata endpoint=jobs HTTP status={expected}\n', captured.getvalue())
        with self.assertRaises(ValueError):
            deadline.fetch_labeled('https://example.invalid/private', 'unexpected')

    def fetch(self, value):
        with patch.dict(os.environ, {'DOCUMENT_RUN_METADATA_TOKEN': 'offline-test-token'}), patch.object(deadline.dt, 'datetime', FrozenDateTime), patch.object(deadline, 'open_metadata', side_effect=value if isinstance(value, Exception) else None, return_value=None if isinstance(value, Exception) else value):
            return deadline.fetch(self.url)

    def test_429_and_timeout_fail_closed(self):
        for error in (HTTPError('https://example.invalid',429,'rate limited',None,None), TimeoutError()):
            with self.subTest(error=type(error).__name__), self.assertRaises(type(error)):
                self.fetch(error)

    def test_missing_or_skewed_date_fails_closed(self):
        for response in (Response(headers={}), Response(NOW + dt.timedelta(seconds=31)), Response(NOW - dt.timedelta(seconds=31))):
            with self.subTest(headers=response.headers), self.assertRaises((KeyError, ValueError)):
                self.fetch(response)

    def test_oversized_response_fails_closed(self):
        with self.assertRaises(ValueError): self.fetch(Response(body=b'x'*(deadline.LIMIT+1)))

    def fixtures(self, elapsed):
        start = NOW-dt.timedelta(seconds=elapsed)
        run = {'id': 123, 'run_attempt': 2, 'run_started_at': start.isoformat()}
        job = {'name':'validate','runner_name':'runner-1','run_id':123,'run_attempt':2,
               'status':'in_progress','started_at':(start+dt.timedelta(seconds=1)).isoformat()}
        return run, {'total_count':1,'jobs':[job]}

    def evaluate(self, phase, elapsed, run_id='123', attempt='2', mutate=None):
        run,jobs=self.fixtures(elapsed)
        if mutate: mutate(run,jobs)
        return deadline.evaluate(phase,run_id,attempt,'validate','runner-1',run,jobs,NOW)

    def test_exact_reserve_boundaries(self):
        for phase, exact in [('validate',300)]:
            with self.subTest(phase=phase):
                self.assertEqual(2700-exact,self.evaluate(phase,exact))
                with self.assertRaises(ValueError): self.evaluate(phase,exact+1)

    def test_invalid_and_mismatched_ids(self):
        for run_id,attempt in [('0','2'),('x','2'),('123','0'),('123','3')]:
            with self.subTest(run_id=run_id,attempt=attempt), self.assertRaises(ValueError):
                self.evaluate('validate',100,run_id,attempt)
        with self.assertRaises(ValueError): self.evaluate('validate',100,mutate=lambda r,j: j['jobs'][0].update(run_id=999))

    def test_missing_duplicate_and_wrong_job_order(self):
        def duplicate(r,j): j['jobs'].append(dict(j['jobs'][0])); j['total_count']=2
        def bad_order(r,j): j['jobs'][0]['started_at']=(NOW-dt.timedelta(seconds=101)).isoformat()
        def truncated(r,j): j['total_count']=2
        for mutate in (duplicate,bad_order,truncated):
            with self.subTest(mutate=mutate.__name__), self.assertRaises(ValueError): self.evaluate('validate',100,mutate=mutate)

if __name__ == '__main__': unittest.main()
