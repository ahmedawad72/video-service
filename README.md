# Video Service

**Reliable video processing, from durable jobs to validated playback.**

*Ongoing independent engineering project · ASP.NET Core · FFmpeg · SQLite · HLS*

Video Service explores a precise systems problem: **how should a background media pipeline decide that an output is safe to publish, and recover when execution is interrupted?**

The service accepts a video, persists processing work, generates HLS renditions, validates the output, and commits the attempt selected for playback. Its design connects three sources of state: the database, the filesystem, and the lifetime of the Worker executing the job.

I developed it as a standalone extension of **[ArabTube](https://github.com/ahmedawad72/ArabTube)**, my B.Sc. graduation project. ArabTube introduced me to video delivery; this project gives me a focused environment for investigating job ownership, failure recovery, media validation, and publication consistency. It uses its own database, storage, and synthetic test media.

## The central design contract

> A playback request should resolve only to validated output belonging to the attempt selected as published in the database.

That contract shapes the processing lifecycle:

```text
Persist work → Claim a job → Probe source → Transcode → Validate → Commit publication → Serve playback
```

Each execution has an isolated attempt and output location. Database updates check the current lease and ownership. Validation precedes publication, and the database records which attempt is eligible for playback.

## What is implemented

| Area | Current implementation | Engineering purpose |
| --- | --- | --- |
| Upload and lifecycle API | Create, upload, status, list, retry, delete, and published-media delivery; optional idempotency keys on create | Make the processing lifecycle explicit to clients |
| Durable processing | SQLite-backed jobs, conditional claims, renewable leases, attempt records, and bounded retries with backoff | Preserve work across Worker interruption and control retry behavior |
| Ownership checks | Lease-token and state predicates on processing updates and publication | Prevent a stale attempt from changing a newer owner's state |
| Media pipeline | FFmpeg/ffprobe, H.264 video and AAC audio when present, HLS renditions selected from source dimensions | Produce bounded outputs while avoiding intentional upscaling |
| Output validation | Playlist and segment checks, rendition alignment, segment keyframe/dimension checks, stream inspection, and decode validation | Establish concrete conditions for playback readiness |
| Publication | Transactional update of the job, video, attempt, and rendition records | Select a consistent published attempt at the database boundary |
| Recovery and cleanup | Expired-lease recovery, failed-attempt handling, and cleanup maintenance | Handle interrupted work and outputs that never became published |
| Execution modes | Processing hosted with the API or in a separate Worker process | Separate the HTTP interface from background execution when needed |
| Inspection and evaluation | Browser upload/status/HLS client, integration tests, synthetic-media scripts, and processing-stage timings | Make behavior observable and experiments repeatable locally |

## Engineering decisions worth examining

### 1. Job ownership is checked where state changes

A Worker reads a candidate and then attempts a conditional claim in a transaction. Subsequent writes include ownership predicates rather than relying on an earlier in-memory check. After a lease expires and work is reclaimed, the old attempt must no longer be able to publish or overwrite the current owner's state.

See [job claims and publication transactions](src/VideoService.Infrastructure/Persistence/Stores/JobStore.cs), [expired-lease recovery](src/VideoService.Infrastructure/Persistence/Recovery/JobRecovery.cs), and [recovery and stale-owner tests](tests/VideoService.IntegrationTests/M3Tests.cs).

### 2. Publication has an explicit database boundary

FFmpeg runs outside long-lived database transactions. The pipeline writes attempt-specific output, validates it, moves the validated files, and then commits the database publication record. The filesystem and SQLite do not share a transaction: if the database commit fails, files can remain on disk while playback stays blocked. Recovery and cleanup handle that unpublished output.

This failure window is exercised by a [publication rollback test](tests/VideoService.IntegrationTests/M3PublicationTests.cs) that injects a database failure and checks the publication pointer, rendition records, playback rejection, and later cleanup.

### 3. Validation is part of the processing budget

The validator checks the generated media before the attempt becomes published. Segment probes use bounded concurrency, and processing has an overall timeout budget. The pipeline records probing, transcoding, validation, and publication timings, making validation overhead a measurable design choice.

See the [pipeline coordinator](src/VideoService.Application/Processing/ProcessVideoJob.cs), [HLS validator](src/VideoService.Infrastructure/Media/HlsOutputValidator.cs), and [rendition policy](src/VideoService.Core/Policies/MediaPolicy.cs).

## Architecture

| Project | Responsibility |
| --- | --- |
| `VideoService.Api` | HTTP contracts, request handling, browser test client, and media delivery |
| `VideoService.Application` | Use cases and pipeline orchestration behind interfaces |
| `VideoService.Core` | Lifecycle states, entities, rendition policy, and processing limits |
| `VideoService.Infrastructure` | EF Core/SQLite persistence, FFmpeg integration, local storage, recovery, and hosting |
| `VideoService.Worker` | Independent background-processing entry point |

**Stack:** .NET 10, C#, ASP.NET Core, EF Core, SQLite, FFmpeg/ffprobe, HLS, xUnit, and JavaScript.

## Run locally

Requirements: **Windows, PowerShell 7, and .NET SDK `10.0.401`**, as pinned in [`global.json`](global.json). Run from the repository root:

```powershell
./tools/Setup-M0.ps1
. ./tools/Use-ServiceEnvironment.ps1
dotnet run --project ./src/VideoService.Api --no-restore
```

The setup script prepares service-local dependencies and FFmpeg, applies SQLite migrations, and generates synthetic fixtures. Open **`http://127.0.0.1:5187/`** for the browser test client.

The API hosts processing by default. For a separate Worker, set `VIDEO_SERVICE_WORKER_MODE=external` for the API and run `src/VideoService.Worker` with the same service root and database.

## Connect a private backend

Set `VIDEO_SERVICE_MODE=integration` to require a management key for the video API and signed links for HLS playback. The application backend keeps the management key and decides which users may watch each video. Generate independent 32-byte keys and store them in the service and backend secret stores as appropriate. The playback key stays with Video Service.

| Setting | Purpose |
| --- | --- |
| `VIDEO_SERVICE_MANAGEMENT_KEY` | 64 hexadecimal characters; shared with the trusted backend |
| `VIDEO_SERVICE_PLAYBACK_KEY` | Independent 64-character signing key held by Video Service |
| `VIDEO_SERVICE_PLAYBACK_ORIGINS` | Comma-separated browser origins allowed to fetch signed media |
| `VIDEO_SERVICE_MAX_UPLOAD_MIB` | Maximum upload size, 512 by default |
| `VIDEO_SERVICE_UPLOAD_TIMEOUT_SECONDS` | Upload request timeout, 540 by default |
| `VIDEO_SERVICE_PROCESSING_TIMEOUT_SECONDS` | End-to-end processing attempt timeout, 1200 by default |

Run migrations before starting the API. For a separate Worker, set `VIDEO_SERVICE_WORKER_MODE=external` on the API and run `VideoService.Worker` against the same service root. Keep the service database and media directories on persistent storage.

The trusted backend calls `POST /api/v1/videos` with a stable `Idempotency-Key`, stores the returned video ID with its own content record, streams the file to `PUT /api/v1/videos/{id}/content`, and polls `GET /api/v1/videos/{id}` until `Ready` or `Failed`. After authorizing a viewer, it requests `GET /api/v1/videos/{id}/playback` and returns the signed media URL to the browser. Management requests use `Authorization: Bearer <management-key>`. The browser loads the signed master playlist and its variant playlists and segments. Obtain a new playback URL through the backend after expiry.

When serving browsers on a different origin, expose the media path over HTTPS through a reverse proxy that preserves the full path and query string. Match its upload size and timeout settings to the service. Check `/health/ready` and `/api/v1/operations`, and use `./tools/Test-M4.ps1 -Mode release` to verify the local integration, recovery, and snapshot restore flows. Test upload and playback from the actual application origin before enabling it for viewers.

## Evaluate behavior

The repository includes tests and local evaluation tooling for lifecycle behavior, interruption/recovery, publication, and synthetic media:

```powershell
./tools/Test-M4.ps1 -Mode tests
./tools/Test-M4.ps1 -Mode recovery
./tools/Test-M4.ps1 -Mode benchmark
```

The [evaluation harness](tools/M4Harness/EvaluationTests.cs) writes a test report with passed, failed, and skipped cases. Its in-process runner excludes the separate TCP process tests; inspect the report's `requiresTcp` entries when assessing coverage. The scripts also support integration and release evaluation modes; see [`Test-M4.ps1`](tools/Test-M4.ps1).

For performance experiments, report source dimensions and duration, rendition selection, hardware, concurrency, repeated-run distributions, and per-stage timings. Raw local evaluation artifacts, databases, generated media, and environment details are excluded from this repository. The current public repository provides the implementation and evaluation tooling; it does not include a complete archived benchmark dataset or establish production throughput.

## Current status and roadmap

**The local processing core is implemented; development and validation are ongoing.** The current scope uses SQLite and service-owned local storage. A separate Worker process is available, while distributed deployment and multi-Worker scaling remain areas for evaluation. The service has no public production deployment.

### Next validation milestones

- [ ] Complete browser playback acceptance under network throttling and broaden browser/playback coverage.
- [ ] Publish a compact, reproducible evaluation report with environment details, test outcomes, and representative synthetic-media results.
- [ ] Expand failure-injection experiments around Worker termination, lease expiry, publication failure, and cleanup; document observed recovery behavior.
- [ ] Evaluate multiple Workers sharing the supported storage/database setup, measuring contention, claim behavior, queueing, and recovery before making scaling claims.

### Planned experimental directions

- [ ] Compare validation depth and concurrency against time-to-ready, resource use, and the failures each configuration detects.
- [ ] Study how segment duration, segment format, and codec choices affect processing cost and playback behavior.
- [ ] Use those measurements to guide future storage, scheduling, and deployment decisions.

These are future milestones and proposed experiments. Their results will be documented as the work progresses.

## Author

**Ahmed Awad** — Computer Science graduate and backend software engineer.

This project brings together my interests in dependable software, database consistency, asynchronous processing, and experimental evaluation. My goal is to make the reliability decisions in a media pipeline explicit, inspectable, and testable.
