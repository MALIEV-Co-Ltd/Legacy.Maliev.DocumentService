"""Offline controls for Document image deadline admission; no network or processes."""
import datetime as dt
import email.utils
import importlib.util
import io
import json
from pathlib import Path
import unittest
from unittest.mock import patch
from urllib.error import HTTPError

spec = importlib.util.spec_from_file_location('deadline', Path(__file__).with_name('document-image-deadline-public.py'))
deadline = importlib.util.module_from_spec(spec)
spec.loader.exec_module(deadline)
RUN_URL = deadline.ROOT + '123/attempts/2'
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
    def test_cache_nonce_is_unique_and_preserves_query(self):
        observed = []
        def capture(request, timeout):
            observed.append((request.full_url, timeout, dict(request.header_items())))
            return Response()
        with patch.object(deadline.dt, 'datetime', FrozenDateTime), patch.object(deadline, 'open_metadata', side_effect=capture):
            deadline.fetch(RUN_URL)
            deadline.fetch(RUN_URL + '/jobs?per_page=100')
        self.assertRegex(observed[0][0], deadline.re.escape(RUN_URL) + r'\?document_admission_nonce=[0-9a-f]{32}$')
        self.assertRegex(observed[1][0], deadline.re.escape(RUN_URL) + r'/jobs\?per_page=100&document_admission_nonce=[0-9a-f]{32}$')
        self.assertNotEqual(observed[0][0].split('=')[-1], observed[1][0].split('=')[-1])
        self.assertTrue(all(timeout == 10 and 'Authorization' not in headers for _, timeout, headers in observed))

    def test_token_scoped_to_main_push_and_does_not_redirect(self):
        token = 'ghs_example'
        self.assertEqual(token, deadline.metadata_token('push', 'refs/heads/main', token))
        self.assertIsNone(deadline.metadata_token('pull_request', 'refs/pull/84/merge', ''))
        for event, ref, value in [('push', 'refs/heads/main', ''), ('push', 'refs/heads/main', 'bad\n'),
                                  ('push', 'refs/heads/develop', token), ('pull_request', 'refs/pull/84/merge', token)]:
            with self.subTest(event=event, ref=ref), self.assertRaises(ValueError):
                deadline.metadata_token(event, ref, value)

        def capture(request, timeout):
            self.assertEqual(timeout, 10)
            self.assertEqual(request.unredirected_hdrs.get('Authorization'), f'Bearer {token}')
            self.assertNotIn('Authorization', request.headers)
            self.assertIsNone(deadline.NoRedirect().redirect_request(
                request, None, 302, 'Found', None, 'https://example.invalid'))
            return Response()

        with patch.object(deadline.dt, 'datetime', FrozenDateTime), patch.object(deadline, 'open_metadata', side_effect=capture) as opener:
            deadline.fetch(RUN_URL, token)
            with self.assertRaises(ValueError):
                deadline.fetch('https://example.invalid/123/attempts/2', token)
            opener.assert_called_once()

    def test_http_diagnostic_excludes_remote_text_and_credentials(self):
        from contextlib import redirect_stderr
        output = io.StringIO()
        error = HTTPError(RUN_URL, 403, 'private remote details', None, io.BytesIO())
        with redirect_stderr(output), patch.object(deadline, 'open_metadata', side_effect=error), self.assertRaises(HTTPError):
            deadline.fetch_labeled(RUN_URL, 'run', 'ghs_example')
        self.assertEqual(output.getvalue(), 'Document image metadata endpoint=run HTTP status=403\n')

    def test_main_uses_token_for_both_metadata_endpoints_only_on_main_push(self):
        from contextlib import redirect_stdout
        run, jobs = self.fixtures(100)
        for event, ref, token in [('push', 'refs/heads/main', 'ghs_example'),
                                  ('pull_request', 'refs/pull/84/merge', None)]:
            with self.subTest(event=event):
                env = {'GITHUB_RUN_ID':'123', 'GITHUB_RUN_ATTEMPT':'2',
                       'GITHUB_REPOSITORY':'MALIEV-Co-Ltd/Legacy.Maliev.DocumentService',
                       'GITHUB_EVENT_NAME':event, 'GITHUB_REF':ref, 'GITHUB_JOB':'image-build',
                       'RUNNER_NAME':'runner-1'}
                if token:
                    env['DOCUMENT_RUN_METADATA_TOKEN'] = token
                with (patch.dict(deadline.os.environ, env, clear=True),
                      patch.object(deadline.sys, 'argv', ['program', 'build']),
                      patch.object(deadline, 'fetch', side_effect=[(run, NOW), (jobs, NOW)]) as fetch,
                      redirect_stdout(io.StringIO()) as output):
                    deadline.main()
                self.assertEqual([((RUN_URL, token), {}), ((RUN_URL + '/jobs?per_page=100', token), {})],
                                 [(call.args, call.kwargs) for call in fetch.call_args_list])
                self.assertEqual(output.getvalue(), 'Admitted build: conservative remaining=2900s\n')

    def test_stale_date_reports_only_bounded_offset_and_refuses(self):
        from contextlib import redirect_stderr
        output = io.StringIO()
        with redirect_stderr(output), self.assertRaises(ValueError):
            self.fetch(Response(NOW - dt.timedelta(days=2)))
        self.assertEqual('Document server date offset seconds: 86400\n', output.getvalue())

    def test_failure_diagnostics_allow_only_known_static_reasons(self):
        self.assertEqual('stale or skewed server clock', deadline.safe_failure(ValueError('stale or skewed server clock')))
        self.assertEqual('current job not uniquely identified', deadline.safe_failure(ValueError('current job not uniquely identified')))
        self.assertEqual('ValueError', deadline.safe_failure(ValueError('private runtime details')))
        self.assertEqual('TimeoutError', deadline.safe_failure(TimeoutError('private runtime details')))

    def fetch(self, value):
        with patch.object(deadline.dt, 'datetime', FrozenDateTime), patch.object(deadline, 'open_metadata', side_effect=value if isinstance(value, Exception) else None, return_value=None if isinstance(value, Exception) else value):
            return deadline.fetch(RUN_URL)

    def test_429_and_timeout_fail_closed(self):
        for error in (HTTPError('https://example.invalid',429,'rate limited',None,io.BytesIO()), TimeoutError()):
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
        job = {'name':'image-build','runner_name':'runner-1','run_id':123,'run_attempt':2,
               'status':'in_progress','started_at':(start+dt.timedelta(seconds=1)).isoformat()}
        return run, {'total_count':1,'jobs':[job]}

    def evaluate(self, phase, elapsed, run_id='123', attempt='2', mutate=None):
        run,jobs=self.fixtures(elapsed)
        if mutate: mutate(run,jobs)
        return deadline.evaluate(phase,run_id,attempt,'image-build','runner-1',run,jobs,NOW)

    def test_exact_reserve_boundaries(self):
        for phase, exact in [('build',360),('startup',2340)]:
            with self.subTest(phase=phase):
                self.assertEqual(3000-exact,self.evaluate(phase,exact))
                with self.assertRaises(ValueError): self.evaluate(phase,exact+1)

    def test_invalid_and_mismatched_ids(self):
        for run_id,attempt in [('0','2'),('x','2'),('123','0'),('123','3')]:
            with self.subTest(run_id=run_id,attempt=attempt), self.assertRaises(ValueError):
                self.evaluate('build',100,run_id,attempt)
        with self.assertRaises(ValueError): self.evaluate('build',100,mutate=lambda r,j: j['jobs'][0].update(run_id=999))

    def test_missing_duplicate_and_wrong_job_order(self):
        def duplicate(r,j): j['jobs'].append(dict(j['jobs'][0])); j['total_count']=2
        def bad_order(r,j): j['jobs'][0]['started_at']=(NOW-dt.timedelta(seconds=101)).isoformat()
        def truncated(r,j): j['total_count']=2
        for mutate in (duplicate,bad_order,truncated):
            with self.subTest(mutate=mutate.__name__), self.assertRaises(ValueError): self.evaluate('build',100,mutate=mutate)

if __name__ == '__main__': unittest.main()
