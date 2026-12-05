# Video Service

An independent video processing service built with ASP.NET Core and FFmpeg. It accepts an uploaded video, processes it in the background, validates the resulting HLS media, and exposes playback only after the output is ready. This is a local, core-first implementation with a standalone browser test client.

## What it demonstrates

- **Durable processing:** SQLite stores video and job state. A hosted or separate Worker claims jobs, tracks attempts and leases, and recovers interrupted processing.
- **Safe publication:** FFmpeg writes HLS renditions into attempt-specific storage. The service validates playlists and segments before making an attempt visible through the media API.
- **Video lifecycle:** Create, streaming upload, status, list, retry, playback, and delete endpoints; optional `Idempotency-Key` for Create.
- **Source-aware output:** H.264/AAC HLS renditions are selected without upscaling small inputs. Original files and temporary work are kept outside playback routes.
- **Local evaluation:** A standalone test page, synthetic media fixtures, integration tests, and reproducible benchmark scripts.

## Architecture

| Project | Responsibility |
| --- | --- |
| `VideoService.Api` | HTTP controllers, request/response contracts, local test page, and published media delivery |
| `VideoService.Application` | Video and upload use cases |
| `VideoService.Core` | Domain state and processing policy |
| `VideoService.Infrastructure` | EF Core/SQLite persistence, filesystem storage, FFmpeg, validation, and job execution |
| `VideoService.Worker` | Optional independent background processing host |

The API can host processing locally or run with the separate Worker. A persistent job record determines what work is due. The database points to a published attempt only after validation and a successful state update.

**Stack:** .NET 10, C#, ASP.NET Core, EF Core, SQLite, FFmpeg/ffprobe, HLS, PowerShell, xUnit, JavaScript.

## Processing flow

1. `POST /api/v1/videos` creates a video record.
2. `PUT /api/v1/videos/{id}/content` streams the source to service-owned storage and commits a processing job.
3. The Worker probes the source, selects renditions, transcodes to HLS, and validates the outputs.
4. The service records the published attempt and changes the video state to `Ready`.
5. `GET /api/v1/videos/{id}` reports status; the playback and media endpoints serve the published HLS output.

Failed jobs can be retried when eligible. Delete uses a cleanup job and retains the record's lifecycle state. See [architecture](docs/ARCHITECTURE.md) and [API contract](docs/API_CONTRACT.md) for details; some older planning sections in those documents describe proposals rather than the latest implementation.

## Run locally

**Prerequisites:** Windows with PowerShell 7 and .NET SDK `10.0.401` (pinned in `global.json`). The service-local setup script prepares the pinned FFmpeg tools and dependencies; see [local setup](docs/LOCAL_SETUP.md) for full requirements.

```powershell
./tools/Setup-M0.ps1
. ./tools/Use-ServiceEnvironment.ps1
dotnet run --project ./src/VideoService.Api --no-restore
```

Open `http://127.0.0.1:5187/` for the standalone test page. The API binds to loopback for local evaluation. To run the separate Worker, set `VIDEO_SERVICE_WORKER_MODE=external` for the API and launch `src/VideoService.Worker` with the same service root and local database.

## Validation and current scope

```powershell
./tools/Test-M4.ps1 -Mode tests
./tools/Test-M4.ps1 -Mode recovery
./tools/Test-M4.ps1 -Mode benchmark
```

The [M4 evaluation](docs/M4_RESULTS.md) reports 78 passing xUnit tests and local synthetic-media runs covering HLS publication, recovery, and A/V sync. The [benchmark methodology and measurements](docs/VIDEO_SERVICE_BENCHMARKS.md) are machine-specific and do not establish production throughput. Browser network throttling and broader playback acceptance remain open in the [browser checklist](docs/M4_BROWSER_CHECKLIST.md).

This repository focuses on the video processing core. It does not include accounts, billing, a customer dashboard, or public deployment.

## Documentation

- [Project plan](docs/PROJECT_PLAN.md) and [architecture decisions](docs/DECISIONS.md)
- [M3 recovery and lifecycle results](docs/M3_RESULTS.md)
- [M4 evaluation and benchmark evidence](docs/M4_RESULTS.md)
- [Local setup](docs/LOCAL_SETUP.md)

## Author

Ahmed Awad - Computer Science graduate and backend software engineer. This project explores durable background jobs, database-backed state transitions, and reliable media publication.

