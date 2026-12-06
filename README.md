# Video Service

**From a graduation project to a focused study of reliable video processing.**

Video Service is a standalone ASP.NET Core and FFmpeg system that accepts a video, processes it in the background, validates the resulting HLS output, and exposes playback only after the output is ready. It grew out of **[ArabTube](https://github.com/ahmedawad72/ArabTube)**, my B.Sc. graduation project: a video platform with content moderation. Building ArabTube made the media pipeline's failure cases and publication timing especially interesting to me. I developed this separate service to examine those engineering problems in depth, using its own database, storage, and synthetic test videos.

## The engineering questions

| Question | Approach in this project |
| --- | --- |
| What does *ready to play* actually mean? | Transcoding writes to an attempt-specific area. The service checks playlists and segments, then commits the published attempt to the database. A partially generated master playlist is never enough to mark a video `Ready`. |
| What happens if processing stops mid-job? | SQLite-backed jobs, leases, attempt records, recovery, and bounded retries preserve work across Worker restarts. |
| How much does validation cost? | The evaluation scripts measure upload, queueing, probing, transcoding, validation, and publication separately so the correctness cost can be studied. |

The central invariant is simple: **a playback URL must resolve only to an output that has passed validation and has been selected as the published attempt.**

## System at a glance

```mermaid
flowchart TD
    A["API: create and stream upload"] --> D[("SQLite: videos and jobs")]
    D --> W["Background Worker"]
    W --> F["FFmpeg: probe and transcode"]
    F --> V["Validate HLS output"]
    V --> P["Publish attempt for playback"]
```

- **API:** Controllers for create, upload, status, list, retry, delete, and published media delivery. Create optionally accepts `Idempotency-Key`.
- **Processing:** A hosted Worker or an independent Worker process claims persistent jobs and writes H.264/AAC HLS renditions. The rendition policy avoids upscaling small sources.
- **Storage:** EF Core with a dedicated SQLite database, plus service-owned local directories for sources, work, and published outputs. Client filenames never determine storage paths.
- **Test client:** A standalone browser page for upload, status, and HLS playback; it is separate from ArabTube.

The solution separates `VideoService.Api`, `VideoService.Application`, `VideoService.Core`, `VideoService.Infrastructure`, and `VideoService.Worker`. Its main stack is **.NET 10, C#, ASP.NET Core, EF Core, SQLite, FFmpeg/ffprobe, HLS, xUnit, and JavaScript**.

## Reproduce locally

Requirements: Windows, PowerShell 7, and .NET SDK `10.0.401` (pinned in `global.json`). Run from the repository root. The setup script prepares service-local dependencies and FFmpeg, applies SQLite migrations, and generates synthetic fixtures.

```powershell
./tools/Setup-M0.ps1
. ./tools/Use-ServiceEnvironment.ps1
dotnet run --project ./src/VideoService.Api --no-restore
```

Open `http://127.0.0.1:5187/` for the test page. The default API hosts processing locally. To use the separate Worker, configure `VIDEO_SERVICE_WORKER_MODE=external` for the API and start `src/VideoService.Worker` with the same service root and database.

## Evaluation

```powershell
./tools/Test-M4.ps1 -Mode tests
./tools/Test-M4.ps1 -Mode recovery
./tools/Test-M4.ps1 -Mode benchmark
```

The local M4 evaluation recorded **78 passing xUnit tests**, including lifecycle, recovery, and publication behavior. Synthetic-media runs checked HLS output and A/V sync. In one local 1080p, 30-second scenario (three runs), the reported median time from upload completion to `Ready` was **11.31 s**; validation took **3.78 s**. These are observations from one machine and configuration, not production throughput claims. The scripts can produce new measurements; raw local artifacts, environment details, databases, and generated videos are excluded from this repository.

## Scope and next questions

This is a local core implementation, not a publicly deployed service. Browser network-throttling acceptance and broader playback checks remain open. I am also interested in measuring how validation depth, parallel Workers, segment format, and codec choices affect reliability and processing time.

## Author

**Ahmed Awad** - Computer Science graduate and backend software engineer. ArabTube introduced me to video systems; this project is my deeper exploration of durable jobs, state transitions, and safe media publication.

