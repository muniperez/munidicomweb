# AGENTS.md — guide for AI coding agents

munidicom is a self-hostable DICOMweb server (.NET 10, ASP.NET Core minimal APIs, fo-dicom 5, EF Core) that is a
drop-in replacement for Azure Health Data Services DICOM as consumed by `Microsoft.Health.Dicom.Client`.

## Layout

| Path | Purpose |
| --- | --- |
| `src/MuniDicom.Core` | Domain: options, validation (`Dicom/`), indexing, QIDO engine (`Query/`), services (`Services/`: store, retrieve, query, delete, update, operations, change feed, extended query tags, workitems, render, transcode), EF Core model + per-provider migrations (`Data/`), `IBlobStore` + file system store (`Storage/`). |
| `src/MuniDicom.Storage` | `AzureBlobStore` and `S3BlobStore`. |
| `src/MuniDicom.Server` | HTTP host: `Program.cs`, `Hosting/` (DI + startup), `Http/` (version/partition path middleware, negotiation, multipart results, errors), `Endpoints/`, `Auth/`. |
| `tests/MuniDicom.Tests` | xUnit v3: `Compatibility/` (real Microsoft client), `Api/`, `Storage/`, `Database/`, `Unit/`, `Infrastructure/` (test host, DICOM generator, Testcontainers fixtures). |

## Commands

```bash
dotnet build                      # must stay warning-free (TreatWarningsAsErrors)
dotnet test                       # 100+ tests; Docker-based ones skip without Docker
dotnet run --project src/MuniDicom.Server
docker build -t munidicom:dev .
```

## Conventions

- Routes are mapped once at the root; `ApiPathMiddleware` moves `/v1|/v1.0-prerelease|/v2` and `/partitions/{name}`
  into `PathBase`. Use `HttpContext.GetPartitionName()` / `GetResourceBaseUrl()`.
- Domain errors: throw `DicomServiceException` (mapped to problem details). STOW returns a DICOM dataset instead.
- Validate UIDs/partition names before using them (`DicomIdentifierValidator`); build blob keys only via `BlobKeys`.
- SQLite writes go through `DatabaseWriteGate`; wrap multi-step writes in a transaction.
- Schema changes require migrations for both `SqliteMuniDicomDbContext` and `PostgresMuniDicomDbContext`.
- Packages: central versions in `Directory.Packages.props`; Microsoft.Health.* packages come from the feed in `nuget.config`.
- Tests: pass `TestContext.Current.CancellationToken`; use unique partitions/UIDs per test; prefer the real client.
- Commits: Conventional Commits.
