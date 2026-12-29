# Collector diagnostics on Linux x64

[Issue #92](https://github.com/MALIEV-Co-Ltd/Legacy.Maliev.DocumentService/issues/92) tracks optional evidence. The service and its ordinary tests target .NET 11. The observer is limited to the existing same-repository pull request jobs. Protected pushes skip this capture. Keep every original refusal and verify each future observation independently.

## Reproduce the local controls

Use PowerShell 7 and the unmodified Linux x64 11.0.100 SDK specified in global.json. Set DOTNET_ROOT to its installation root. From the repository root run the following in a disposable local environment.

```powershell
$ErrorActionPreference = 'Stop'
$evidence = './Legacy.Maliev.DocumentService.Tests/Evidence'
. "$evidence/Watch-DocumentTraceProducer.ps1" -Mode Library
. "$evidence/Read-DocumentCollectorTrace.ps1"
. "$evidence/Test-DocumentTraceBounds.ps1"
. "$evidence/Test-DocumentProducerEvidence.ps1"
Test-DocumentTraceBounds
Test-DocumentProducerEnvelope
Test-DocumentProducerLauncher
Test-DocumentProducerReceipt
Test-DocumentProducerSanitization
Test-DocumentSdkProfile $env:DOTNET_ROOT
```

These checks use synthetic records and local SDK bytes. They do not start the observer or the collector. The profile pins the archive location, digests and 93 relative paths. Verify the archive against the Microsoft release index before comparing members. Both the observer and the reader compare all five mapped DLLs against the checked-in inventory. The two sidecars, eight distinct runtime files and 52 satellite files must match exactly. Twenty-six other declared satellite paths and the five adjacent optional PDBs are absent in this release. A missing directory or an access error cannot establish absence.

The SDK packages the collector with net10.0 metadata and requests Microsoft.NETCore.App 11.0.0. Only the observed ordered runtime configuration and dependency file pair is supported for 11.0.100. The separate 10.0.401 parser retains its historical optional forms. Do not infer a profile from command text.

## Read the evidence

The typed trace now uses schema 4. The reader joins event identities privately. It excludes process and thread identifiers, timestamps and monotonic counters from the exported events. An envelope refusal may include only severity, header shape, process-field validity and message relevance. Earlier receipts without these fields remain unclassified. Keep ambiguous observations refused.

A mapped snapshot establishes byte observations only. The installed inventory cannot establish resource loading, producer source, executed collector selection, effective settings, coverage transformation or runtime acceptance. All approval flags stay inactive. Preserve the original ordinary, receipt, runtime and publication checks. A protected-push observation still needs a separate reviewed event and cleanup contract.
