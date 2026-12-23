# munidicom

**munidicom** is a self-hostable, open-source **DICOMweb server** (DICOM PS3.18) for staging, development and small
production deployments. It is a **drop-in replacement for the Azure Health Data Services DICOM service** as seen by
Microsoft's official client, [`Microsoft.Health.Dicom.Client`](https://github.com/microsoft/dicom-server) — including
API versions (`/v1`, `/v2`) and **data partitions** — so applications written against Azure can point their
`HttpClient.BaseAddress` at munidicom and work unchanged.

- .NET 10 / ASP.NET Core, [fo-dicom 5](https://github.com/fo-dicom/fo-dicom) (+ native codecs, ImageSharp rendering)
- Pluggable blob storage: **local file system**, **Azure Blob Storage**, **S3-compatible** (AWS, MinIO, Cloudflare R2, Hetzner, Backblaze B2 …)
- Index database: **SQLite** (default) or **PostgreSQL**, EF Core migrations applied at startup
- Auth: none, static **API keys**, or **JWT bearer** (Entra ID / any OIDC authority)
- Single small container image (non-root, port 8080), amd64 and arm64

## Contents

- [Quick start](#quick-start)
- [Conformance](#conformance)
- [Using it](#using-it) (curl and `Microsoft.Health.Dicom.Client`)
- [Configuration reference](#configuration-reference)
- [Design decisions](#design-decisions)
- [Limitations](#limitations)
- [Development](#development)

## Quick start

```bash
docker run -d --name munidicom -p 8080:8080 -v munidicom-data:/data ghcr.io/muniperez/munidicomweb:latest
curl http://localhost:8080/health          # {"status":"Healthy"}
```

Images for `linux/amd64` and `linux/arm64` are published to `ghcr.io/muniperez/munidicomweb`. Releases are tagged `:X.Y.Z` and `:X.Y`; pin one of these in deployments. `main` also publishes `:latest` and `:sha-<commit>`. To build locally:
`docker build -t munidicom:dev .`

Or with compose (optional `postgres`, `minio` and `azurite` profiles; see comments in `docker-compose.yml`):

```bash
docker compose up -d
docker compose --profile postgres --profile minio up -d
```

Without Docker: `dotnet run --project src/MuniDicom.Server` (listens on `http://localhost:8080`, data in `./data`).

The image builds natively on Apple Silicon and cross-publishes for other architectures:
`docker buildx build --platform linux/amd64 -t munidicom:amd64 .`

## Conformance

All resources are available at the root (`/studies`), under an API version (`/v1`, `/v1.0-prerelease`, `/v2`) and
under a data partition (`/v2/partitions/{partition}/studies`). Requests without a partition use the default partition
**`Microsoft.Default`**. Status codes, media types and response bodies follow the
[Azure DICOM conformance statement v2](https://learn.microsoft.com/azure/healthcare-apis/dicom/dicom-services-conformance-statement-v2).

| Feature | Status | Notes |
| --- | --- | --- |
| **STOW-RS** `POST /studies[/{study}]` | ✅ Implemented | `multipart/related; type="application/dicom"` (streamed part by part to disk) and single-part `application/dicom`. Response dataset with `ReferencedSOPSequence`, `FailedSOPSequence` (+`FailedAttributesSequence`), `WarningReason`, `RetrieveURL`. **200** all stored, **202** partial failure or warnings, **409** all failed, **204** empty body, **415/406** media types. Failure reasons `43264` (validation), `43265` (study UID mismatch), `45070` (already exists), `272` (processing). The 128-byte preamble is zeroed (as Azure does). |
| Azure v2 upsert `PUT /studies[/{study}]` | ✅ Implemented | Replaces existing instances. |
| **WADO-RS** study / series / instance | ✅ Implemented | `multipart/related; type="application/dicom"` (and `application/dicom` for an instance). `transfer-syntax=*` returns the original; when no transfer syntax is requested `1.2.840.10008.1.2.1` is used (Azure default); `*/*` → original. Transcoding via fo-dicom (+ fo-dicom.Codecs: JPEG baseline/lossless, JPEG-LS, JPEG 2000, RLE); unsupported → **406**. `msdicom-request-original: true` returns the pre-update version. |
| WADO-RS metadata (study/series/instance) | ✅ Implemented | `application/dicom+json`; binary VRs (OB, OD, OF, OL, OV, OW, UN) omitted exactly like Azure. `ETag` / `If-None-Match` → **304**. |
| WADO-RS frames `/frames/{list}` | ✅ Implemented | `multipart/related; type="application/octet-stream"` (original or decoded), single-part `application/octet-stream` for one frame. Missing frame → **404**. `image/jp2` etc. frame media types are not offered (406). |
| WADO-RS bulk data `/instances/{i}/bulkdata/{tag}` | ✅ Implemented | Top-level binary attributes as `multipart/related; type="application/octet-stream"`. Metadata does not advertise BulkDataURIs (Azure behaviour). |
| Rendered / thumbnail | ✅ Implemented | Instance, frame, series and study (first instance with pixel data). `image/jpeg` (default), `image/png`, `image/gif`; `quality` 1–100; optional `viewport=w,h`; thumbnail defaults to fit 200×200. No pixel data → **404**; undecodable → **406**. |
| **QIDO-RS** | ✅ Implemented | `/studies`, `/series`, `/instances`, `/studies/{s}/series`, `/studies/{s}/instances`, `/studies/{s}/series/{se}/instances` (+ `/series/{se}/instances`). Attributes: StudyInstanceUID (list, `,` or `\`), PatientName, PatientID, PatientBirthDate, AccessionNumber, ReferringPhysicianName, StudyDate, StudyDescription, ModalitiesInStudy, SeriesInstanceUID, Modality, PerformedProcedureStepStartDate, ManufacturerModelName, SOPInstanceUID, SOPClassUID + extended query tags. Exact match (case-insensitive; PN also accent-insensitive), `*`/`?` wildcards, date ranges, `fuzzymatching=true` (prefix word match on PN). `includefield` (tags, keywords, `all`; aggregates `NumberOfStudyRelatedSeries/Instances`, `NumberOfSeriesRelatedInstances`, `ModalitiesInStudy`), `limit` (1–200, default 100), `offset`. Empty result → **204** (Azure behaviour). Unknown/unsupported attribute, empty value, bad range → **400**. |
| **DELETE** study / series / instance | ✅ Implemented | **204**; blobs (all versions) and index removed; **404** when missing. |
| **Bulk update** `POST /studies/$bulkUpdate` | 🟡 Partial | Patient identification/demographic, study, series and instance attributes from the Azure list across ≤ 50 studies; runs as background operation (**202** + `{id, href}`); original files kept and retrievable via `msdicom-request-original`. **UID changes** (`StudyInstanceUID`, `SeriesInstanceUID`, `SOPInstanceUID`, `seriesInstanceUid`/`sopInstanceUid` scoping) are **not supported** (400). |
| Operations `GET /operations/{id}` | ✅ Implemented | `operationId`, `type` (`update`, `reindex`), `status` (`notStarted`, `running`, `succeeded`, `failed`), `percentComplete`, `resources`, `results`. **202** while running, **200** when done, **404** unknown. Operations resume after restart. |
| **Partitions** | ✅ Implemented | `GET /partitions`; partitions are created implicitly on first write; reads/deletes on an unknown partition → **404**. Names: letters, digits, `.`, `-`, `_`, max 64 (invalid → **400**). |
| **Change feed** | ✅ Implemented | `GET /changefeed` and `/changefeed/latest`: `create` / `update` / `delete` with `current` / `replaced` / `deleted` state, `includeMetadata`. v2: `startTime`, `endTime`, `offset` skips entries, `limit` ≤ 200 (default 100). v1: `offset` = sequence to start after (default limit 10). Empty latest → **204**. Under `/partitions/{p}` the feed is filtered to that partition. |
| **Extended query tags** | ✅ Implemented | `GET/POST /extendedquerytags`, `GET/DELETE/PATCH /extendedquerytags/{tag}`, `GET /extendedquerytags/{tag}/errors`. VRs AE, AS, CS, DA, DS, DT, FD, FL, IS, LO, PN, SH, SL, SS, TM, UI, UL, US; private tags with `privateCreator`; Study/Series/Instance level. Reindex runs as an operation from the stored metadata; failing values are recorded as errors and reported in the `erroneous-dicom-attributes` header. Disabled/adding tags cannot be queried (**400**). Max 128 tags. |
| **UPS-RS** worklist | 🟡 Partial | Create (`POST /workitems[?{uid}]`), retrieve, update (`POST /workitems/{uid}?{transaction}`), change state (`PUT .../state`), request cancellation (`POST .../cancelrequest`), search (PatientName, PatientID, `ReferencedRequestSequence.AccessionNumber/RequestedProcedureID`, `ScheduledProcedureStepStartDateTime` range, station name/class/location code sequences, ProcedureStepState, StudyInstanceUID; wildcards, fuzzy). **Subscriptions / Watch / Event SOP classes (WebSocket) are not supported** (501), like Azure. Only SCHEDULED workitems can be cancelled by request. |
| Health | ✅ Implemented | `GET /health`, `GET /health/check` (anonymous, checks database connectivity). |
| Capabilities | ✅ Implemented | `GET /` returns a small JSON capability document (not a formal DICOM conformance statement). |
| Export, bulk import, external metadata, expiry headers | ❌ Not supported | Azure-specific features outside the scope of munidicom. |

## Using it

### With `Microsoft.Health.Dicom.Client`

The client package is published on the Microsoft Health OSS feed (see `nuget.config`). Nothing about the client
changes — only the base address:

```csharp
var http = new HttpClient { BaseAddress = new Uri("http://localhost:8080") };
// API-key mode: http.DefaultRequestHeaders.Authorization = new("Bearer", "<key>");
var client = new DicomWebClient(http, "v2");

await client.StoreAsync(dicomFile, studyInstanceUid: null, partitionName: "tenant-42");
using var files = await client.RetrieveStudyAsync(studyUid, partitionName: "tenant-42");
using var meta = await client.RetrieveStudyMetadataAsync(studyUid, partitionName: "tenant-42");
using var studies = await client.QueryStudyAsync("PatientID=123&offset=0&limit=50&includefield=all", "tenant-42");
using var jpeg = await client.RetrieveRenderedInstanceAsync(studyUid, seriesUid, sopUid, 90, "image/jpeg", "tenant-42");
await client.DeleteStudyAsync(studyUid, "tenant-42");
```

> munidicom must be served at the **root** of its host: the client builds absolute paths (`/v2/...`) and ignores any
> path in `BaseAddress`.

### With curl

```bash
B=http://localhost:8080/v2/partitions/tenant-42

# STOW-RS (single part)
curl -X POST -H "Content-Type: application/dicom" --data-binary @image.dcm $B/studies

# STOW-RS (multipart)
curl -X POST -H 'Content-Type: multipart/related; type="application/dicom"; boundary=XX' \
     --data-binary @<(printf -- '--XX\r\nContent-Type: application/dicom\r\n\r\n'; cat a.dcm; printf -- '\r\n--XX--\r\n') $B/studies

# QIDO-RS
curl "$B/studies?PatientName=smith*&StudyDate=20240101-20241231&includefield=all"

# WADO-RS
curl -H 'Accept: multipart/related; type="application/dicom"; transfer-syntax=*' $B/studies/$STUDY -o study.multipart
curl $B/studies/$STUDY/metadata
curl -H "Accept: image/png" "$B/studies/$STUDY/series/$SERIES/instances/$SOP/frames/1/rendered" -o frame.png

# Delete
curl -X DELETE $B/studies/$STUDY

# Bulk update + operation status
curl -X POST -H "Content-Type: application/json" $B/studies/\$bulkUpdate \
     -d '{"studyInstanceUids":["'$STUDY'"],"changeDataset":{"00100010":{"vr":"PN","Value":[{"Alphabetic":"New^Name"}]}}}'
curl http://localhost:8080/v2/operations/<id>

# Change feed, partitions, extended query tags
curl "http://localhost:8080/v2/changefeed?offset=0&limit=100&includeMetadata=false"
curl http://localhost:8080/v2/partitions
curl -X POST -H "Content-Type: application/json" http://localhost:8080/v2/extendedquerytags \
     -d '[{"path":"PatientSpeciesDescription","level":"Study"}]'
```

## Configuration reference

Settings are standard ASP.NET Core configuration (`appsettings.json`, environment variables, command line). As
environment variables, replace `:` with `__` (e.g. `MuniDicom__Storage__Provider=S3`).

### Storage

| Key | Default | Description |
| --- | --- | --- |
| `MuniDicom:Storage:Provider` | `FileSystem` | `FileSystem`, `AzureBlob` or `S3`. |
| `MuniDicom:Storage:TempPath` | OS temp + `/munidicom` | Spool directory for uploads and non-seekable blob downloads. |
| `MuniDicom:Storage:FileSystem:RootPath` | `data/blobs` (`/data/blobs` in Docker) | Root directory; writes are atomic (temp file + rename). |
| `MuniDicom:Storage:AzureBlob:ConnectionString` | — | Storage connection string (takes precedence). |
| `MuniDicom:Storage:AzureBlob:AccountUrl` | — | e.g. `https://acct.blob.core.windows.net`, authenticated with `DefaultAzureCredential` (managed identity, workload identity, Azure CLI …). |
| `MuniDicom:Storage:AzureBlob:ContainerName` | `munidicom` | Container name. |
| `MuniDicom:Storage:AzureBlob:CreateContainerIfMissing` | `true` | Create the container at startup. |
| `MuniDicom:Storage:S3:ServiceUrl` | — | Endpoint for S3-compatible providers (MinIO, R2, Hetzner, Backblaze …). Omit for AWS. |
| `MuniDicom:Storage:S3:Region` | — | AWS region, or signing region for S3-compatible endpoints (e.g. `us-east-1`, `auto` for R2). |
| `MuniDicom:Storage:S3:AccessKey` / `SecretKey` | — | Static credentials; when omitted the AWS default credential chain is used. |
| `MuniDicom:Storage:S3:BucketName` | `munidicom` | Bucket. |
| `MuniDicom:Storage:S3:ForcePathStyle` | `false` | Path-style addressing (required by MinIO and most self-hosted providers). |
| `MuniDicom:Storage:S3:CreateBucketIfMissing` | `true` | Create the bucket at startup. |

Objects are stored as `{partition}/{studyUid}/{seriesUid}/{sopUid}/{version}.dcm`; every segment is validated
(UID / partition name rules) so keys can never escape their prefix.

### Database

| Key | Default | Description |
| --- | --- | --- |
| `MuniDicom:Database:Provider` | `Sqlite` | `Sqlite` or `Postgres`. |
| `MuniDicom:Database:ConnectionString` | — | Provider connection string. For SQLite defaults to `Data Source={SqlitePath}`. |
| `MuniDicom:Database:SqlitePath` | `data/munidicom.db` (`/data/munidicom.db` in Docker) | SQLite file (WAL mode). |
| `MuniDicom:Database:MigrateOnStartup` | `true` | Apply EF Core migrations at startup. |
| `DATABASE_URL` | — | Used for Postgres when `ConnectionString` is empty. Accepts an Npgsql connection string or `postgres://user:pass@host:port/db?sslmode=require`. |

### Authentication

| Key | Default | Description |
| --- | --- | --- |
| `MuniDicom:Auth:Mode` | `None` | `None`, `ApiKey` or `Jwt`. `/health` and `/health/check` are always anonymous. |
| `MuniDicom:Auth:ApiKeys` | `[]` | List of accepted keys (`MuniDicom__Auth__ApiKeys__0=...`). Sent as `Authorization: Bearer <key>` or `X-Api-Key: <key>`; compared in constant time. |
| `MUNIDICOM_API_KEYS` | — | Comma-separated keys, merged with the list above. |
| `MuniDicom:Auth:Jwt:Authority` | — | OIDC authority, e.g. `https://login.microsoftonline.com/<tenant>/v2.0`. |
| `MuniDicom:Auth:Jwt:Audience` | — | Expected audience (e.g. the app ID URI). |
| `MuniDicom:Auth:Jwt:ValidAudiences` / `ValidIssuers` | `[]` | Additional accepted audiences / issuers. |
| `MuniDicom:Auth:Jwt:RequireHttpsMetadata` | `true` | Require HTTPS for the metadata endpoint. |

Any authenticated principal has full access (no role-based authorization).

### DICOM, limits and server

| Key | Default | Description |
| --- | --- | --- |
| `MuniDicom:Dicom:AllowLenientUids` | `false` | Also accept Azure-style UIDs with letters and `-`. Default is strict DICOM UIDs `^[0-9]+(\.[0-9]+)*$`, ≤ 64 chars. |
| `MuniDicom:Dicom:EnableNativeCodecs` | `true` | Load fo-dicom.Codecs (JPEG, JPEG-LS, JPEG 2000, RLE). Falls back to the managed codecs when the native library cannot load. |
| `MuniDicom:Dicom:DefaultQueryLimit` / `MaxQueryLimit` | `100` / `200` | QIDO paging. |
| `MuniDicom:Dicom:MaxStudiesPerUpdate` | `50` | Studies per bulk update. |
| `MuniDicom:Limits:MaxRequestBodySize` | `2147483648` (2 GiB) | Kestrel maximum request body (bytes). |
| `MuniDicom:Server:PublicBaseUrl` | — | `scheme://host[:port]` used in `RetrieveURL`/`href`/`Location` when behind a proxy. |
| `MuniDicom:Server:UseForwardedHeaders` | `false` | Honour `X-Forwarded-For/Proto/Host` (only behind a trusted proxy). |
| `ASPNETCORE_HTTP_PORTS` | `8080` (Docker) | Listening port. |

## Design decisions

- **Azure parity first.** Where PS3.18 and Azure differ, munidicom follows Azure because its primary consumer uses the
  Azure client: empty QIDO results return **204**, metadata omits bulk data, the default retrieve transfer syntax is
  Explicit VR Little Endian, errors on DICOM routes are RFC 7807 problem details, STOW uses Azure failure/warning codes
  (v2 semantics: only required UIDs fail an instance, invalid searchable values produce `WarningReason` 1 and
  are not indexed). munidicom is **more lenient** than Azure in a few places (implicit VR transfer syntaxes and files
  without `PatientID` are accepted).
- **Index vs. blobs.** Original files go to the blob store; the database holds normalised, queryable columns plus the
  dicom+json metadata of each instance, so metadata and QIDO never touch blob storage. Study/series attributes follow
  Azure's "latest instance wins".
- **One route table.** Version and partition prefixes are moved into `PathBase` by a middleware so the same endpoints
  serve `/`, `/v1`, `/v1.0-prerelease`, `/v2` and `/partitions/{name}`.
- **Background operations** (bulk update, reindex) run in-process from a persisted queue and resume after a restart.
- **Codecs & licences.** fo-dicom and fo-dicom.Codecs are MS-PL; rendering uses SixLabors.ImageSharp 3.x under the
  Six Labors Split License (free for open-source projects such as this one); `Microsoft.Health.FellowOakDicom` (MIT)
  provides the same dicom+json serializer the Azure service uses.
- **SQLite concurrency.** Writes are serialised in-process (WAL mode); use PostgreSQL for multiple replicas.

## Limitations

- Single-node design with SQLite; with PostgreSQL several replicas can share the database, but background operations
  are executed by whichever instance picks them up first after restart (no distributed lock).
- Bulk update cannot change UIDs; export, bulk import, external metadata and expiry are not implemented.
- UPS-RS subscriptions (WebSocket) are not supported.
- Rendering uses the default window/level of fo-dicom; presentation states are not applied.
- Frame retrieval in `image/jp2`/`image/jls` media types is not offered (use `application/octet-stream` with a transfer syntax).
- No role-based authorization; any authenticated caller can read/write all partitions.
- The server must be mounted at the root of its host (see client note above).

## Development

```bash
dotnet build           # warnings are errors
dotnet test            # Azurite / MinIO / PostgreSQL tests use Testcontainers and skip without Docker
```

The test suite includes a compatibility suite that drives the real `Microsoft.Health.Dicom.Client` against an
in-memory host. See [CONTRIBUTING.md](CONTRIBUTING.md) and [AGENTS.md](AGENTS.md).

## License

[GNU GPL v3.0](LICENSE) © Muni Perez. DICOM® is the registered trademark of NEMA.
