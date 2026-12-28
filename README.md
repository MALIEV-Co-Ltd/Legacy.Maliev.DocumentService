# Legacy.Maliev.DocumentService

Public, sanitized .NET 11 extraction of the private legacy PDF service. It preserves the five
authenticated legacy routes under `/Pdfs` while replacing iText 7 with QuestPDF 2026 and embedded
Noto Sans and Noto Sans Thai fonts for correct Thai tone-mark shaping.

The service is stateless. It does not own a database, Redis namespace, Google Cloud Storage bucket,
or CloudNativePG cluster. Callers continue to own storage and pass the legacy DTOs; responses remain
`application/pdf` bytes. This boundary avoids duplicate file metadata and cross-service database
access.

## SDK selection

The service targets `net11.0`. Run validation from this repository with SDK `11.0.100`.
The root `global.json` selects the exact SDK checked by CI even when another patch is installed.
Confirm `dotnet --version` before restoring. The receipt workflow also installs .NET 10 to run
the historical packing-label comparison. Its test-only YAML input leaves the renderer unchanged.
The container build uses its own .NET 11 SDK image and excludes the host selection file.

Order Label comparison tests also require the .NET and ASP.NET Core runtimes at exactly
`10.0.16`, both included in SDK `10.0.405`. Keep SDK `11.0.100` selected for this repository.
When the comparison runtimes are installed separately, set `DOCUMENT_ORACLE_DOTNET_ROOT`
to their installation directory containing `dotnet`. The test project builds the isolated
`tools/DocumentOrderLabelOracle` executable. It compares synthetic input with the stock MVC
`10.0.16` formatter and Newtonsoft.Json `13.0.3`. The original deployed .NET 8 binaries remain
unverified. The helper is absent from the API dependency graph and deployed output.

## API contract

- `POST /Pdfs/invoice`
- `POST /Pdfs/purchaseorder`
- `POST /Pdfs/quotation`
- `POST /Pdfs/receipt`
- `POST /Pdfs/orderlabel`

All routes require JWT authentication and the `legacy.documents.render` permission. Scalar exposes
the OpenAPI document through the shared MALIEV service defaults. JSON retains PascalCase property
names and omits null response properties.

Only the Order Label action uses the MVC Newtonsoft input reader. It preserves the original
seven text fields and three integer quantities, including primitive text conversions and
ordered duplicates where a later null leaves the earlier value intact. Other request types
and JSON responses continue to use System.Text.Json.

The runtime consumes only the public `Legacy.Maliev.ServiceDefaults` and
`Legacy.Maliev.CompatibilityContracts` foundation repositories during CI and image builds. Their
legacy packages preserve the existing CLR namespaces, so dependency isolation does not alter API
or PDF rendering contracts and requires no private package credentials.

## Parity and intentional changes

The test project keeps 22 immutable iText baseline PDFs and a SHA-256/page/text manifest. Renderer
tests verify legacy page geometry, document sections, calculations, two-copy receipts, deterministic
clock behavior, and Thai shaping. The runtime projects contain no iText dependency.

PayPal content is intentionally removed. The invoice keeps bank-transfer information and layout
space without advertising or executing PayPal. Payment provider execution remains outside this
service; future Omise/Opn work belongs to the separate new `Maliev.PaymentService`.

QuestPDF licensing and the Noto SIL OFL notice are documented in `THIRD-PARTY-NOTICES.md`. This
repository is MIT licensed and uses QuestPDF under its Community open-source eligibility category.

## Deployment boundary

Extraction does not deploy. The eventual workload must use the existing GKE cluster and
`maliev-legacy` namespace, with existing Workload Identity and cluster resources only. It requires no
new node pool, Cloud SQL instance, PostgreSQL database, Redis allocation, or paid GitHub feature.
Visual parity and authenticated workflow evidence are validated in this repository. Production
deployment remains intentionally deferred until the complete legacy migration plan is ready, with
malware/tag remediation evidence for the web workload, GitOps manifests, resource limits, rollback
evidence, and the consolidated `maliev-legacy-secrets` integration where secrets are actually
required.

## Validate

To check Order Label binding and rendering in isolation, run the following commands from this
directory with both pinned framework versions available. The full validation commands below
remain required for release.

```powershell
dotnet build Legacy.Maliev.DocumentService.slnx -c Release
dotnet test Legacy.Maliev.DocumentService.Tests -c Release --no-build --filter "FullyQualifiedName~DocumentOrderLabel"
```

For full validation after workflow authorization, run the following commands.

```powershell
dotnet build Legacy.Maliev.DocumentService.slnx -c Release
dotnet test Legacy.Maliev.DocumentService.slnx -c Release --no-build
dotnet format Legacy.Maliev.DocumentService.slnx --verify-no-changes --no-restore
dotnet list Legacy.Maliev.DocumentService.slnx package --vulnerable --include-transitive
gitleaks git . --redact=100 --exit-code 1 --no-banner --no-color
```
