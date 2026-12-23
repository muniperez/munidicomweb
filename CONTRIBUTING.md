# Contributing to munidicom

Thanks for your interest! Issues and pull requests are welcome.

## Development setup

- .NET SDK 10.0.100+ (see `global.json`)
- Docker (optional, for the Azurite / MinIO / PostgreSQL integration tests and the image build)

```bash
dotnet build          # warnings are errors
dotnet test           # container tests are skipped automatically when Docker is unavailable
dotnet run --project src/MuniDicom.Server   # http://localhost:8080
```

## Guidelines

- Keep the server a **drop-in replacement for Azure Health Data Services DICOM** as seen by
  `Microsoft.Health.Dicom.Client`. Any behaviour change on an Azure-compatible endpoint needs a test in
  `tests/MuniDicom.Tests/Compatibility` or `tests/MuniDicom.Tests/Api` that goes through the real client
  where possible.
- Validate every identifier (UIDs, partition names, tag paths) before it reaches the database or a blob key
  (`DicomIdentifierValidator`, `BlobKeys`).
- Never log secrets (API keys, connection strings, tokens).
- Index schema changes need a migration for **both** providers:

  ```bash
  dotnet ef migrations add <Name> -p src/MuniDicom.Core -s src/MuniDicom.Core --context SqliteMuniDicomDbContext -o Data/Migrations/Sqlite
  dotnet ef migrations add <Name> -p src/MuniDicom.Core -s src/MuniDicom.Core --context PostgresMuniDicomDbContext -o Data/Migrations/Postgres
  ```

- Use [Conventional Commits](https://www.conventionalcommits.org/) (`feat:`, `fix:`, `docs:`, `test:`, `chore:` ...).
- Package versions are managed centrally in `Directory.Packages.props`.

## Reporting security issues

Please do not open public issues for vulnerabilities; contact the maintainer privately instead.

## Releasing

1. In a pull request, set `<Version>` in `Directory.Build.props` to the new version, and merge it.
2. Tag the merge commit and push the tag: `git tag vX.Y.Z && git push origin vX.Y.Z`.
3. CI checks that the tag matches `<Version>`, then publishes `ghcr.io/muniperez/munidicomweb:X.Y.Z` and `:X.Y`.
