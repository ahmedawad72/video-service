# Video failure contract

The consumer stores `videoId` and checks `GET /api/v1/videos/{videoId}` after upload. An accepted `PUT` returns `202 Queued`; media inspection and encoding happen later. A terminal `Failed` status includes `error.code`, `error.message`, and `error.retryable`. Only a `Ready` status is playable. In integration mode, management requests require the backend-only bearer key.

```json
{
  "videoId": "7bfc33c1-c1f5-4f98-b953-15838342692b",
  "state": "Failed",
  "error": {
    "code": "non_square_pixels",
    "message": "The video uses non-square pixels. Please export it with square pixels (1:1).",
    "retryable": false
  }
}
```

| Code | Meaning | Suggested user action |
| --- | --- | --- |
| `video_stream_unsupported`, `audio_stream_unsupported` | Wrong number of video/audio tracks | Export one video track and at most one audio track |
| `video_codec_unsupported`, `audio_codec_unsupported` | Codec outside the current input policy | Export H.264 video with AAC audio |
| `pixel_format_unsupported`, `hdr_unsupported` | Unsupported pixel format or HDR | Export standard SDR H.264 |
| `non_square_pixels` | Sample aspect ratio is not 1:1 | Export with square pixels |
| `rotation_unsupported` | Rotation metadata is invalid or not a multiple of 90 degrees | Re-export the video |
| `duration_missing`, `invalid_duration`, `duration_too_long` | Missing, invalid, or longer than three hours | Re-export or shorten the video |
| `dimensions_unsupported` | Input dimensions exceed the policy or are too small | Resize the video |
| `invalid_media`, `unsupported_media` | Input cannot be probed or its format is unsupported | Re-export a compatible MP4 |
| `encoder_failed`, `processing_failed`, `processing_timeout`, `worker_interrupted` | Processing did not complete | Retry if `retryable` is true; shorten the video for a timeout |
| `output_validation_failed` | Generated HLS did not pass playback checks | Report the code; output is not published |

For synchronous request failures, the response is `application/problem+json` with a stable `code`, a safe human-readable `title`, and a `traceId`. Examples include `upload_too_large` (413), `empty_upload` (400), `incomplete_upload` (400), `upload_in_progress` (409), and `storage_unavailable` (503). A disconnected client may receive **no HTTP response**; retry the upload using the same `videoId` after checking its status. `traceId` is useful for operator diagnostics, but internal paths and raw FFmpeg output are never returned to users.

Use `code` as the localization key for the AlDar interface; `message` is a safe English fallback. Do not infer a media defect from `processing_failed`, `encoder_failed`, `output_validation_failed`, or `internal_error`: those codes may need operator investigation. The service cannot promise the precise internal cause of every unexpected exception without exposing sensitive diagnostics. During automatic retries, status is `Queued` and `error` is null; display a final failure only when state becomes `Failed`. The service has no webhook, so the consumer polls status.
