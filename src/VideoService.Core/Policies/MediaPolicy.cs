namespace VideoService.Core;

public static class MediaPolicy
{
    public const string Version = "m2-x264-rotation-v2";
    public const long MaxUploadBytes = 512L * 1024 * 1024;
    public const int OutputFps = 30;
    public const int SegmentSeconds = 4;
    public const int ProcessingTimeoutSeconds = 1200;
    public const int MaxSourceDurationSeconds = 3 * 60 * 60;
    public static IReadOnlyList<RenditionSpec> SelectRenditionsForSource(SourceInfo source)
    {
        var shortEdge = Math.Min(source.Width, source.Height);
        var longEdge = Math.Max(source.Width, source.Height);
       
        // Bound duration, both image edges and total pixel count before selecting encoding work.
        if (!double.IsFinite(source.DurationSeconds) || source.DurationSeconds <= 0)
            throw new MediaFailure("invalid_duration");
        if (source.DurationSeconds > MaxSourceDurationSeconds)
            throw new MediaFailure("duration_too_long");
        if (shortEdge < 2 || shortEdge > 2160 || longEdge > 3840 ||
            (long)source.Width * source.Height > 3840L * 2160)
            throw new MediaFailure("dimensions_unsupported");

        var result = new List<RenditionSpec>();
        foreach (var (edge, cap) in new[] { (360, 800_000), (480, 1_400_000), (720, 2_800_000) })
        {
            // Skip any target above the source's short edge to avoid intentional upscaling.
            if (edge > shortEdge) continue;
            var factor = (double)edge / shortEdge;
          
            // Round down to even dimensions required by the selected 4:2:0 output format.
            // This can slightly alter the aspect ratio compared with the source.
            var width = Math.Max(2, (int)(source.Width * factor) / 2 * 2);
            var height = Math.Max(2, (int)(source.Height * factor) / 2 * 2);
            
            // Unusual aspect ratios must also respect the output long-edge bound.
            if (Math.Max(width, height) > 1280) continue;
            result.Add(new($"r{edge}", width, height, cap));
        }
        
        // Small or unusually shaped sources still get a single bounded fallback.
        // The scale factor never exceeds one; even rounding may reduce dimensions further.
        if (result.Count == 0)
        {
            var factor = Math.Min(1d, 1280d / longEdge);
            result.Add(new("native", Math.Max(2, (int)(source.Width * factor) / 2 * 2),
                Math.Max(2, (int)(source.Height * factor) / 2 * 2), 800_000));
        }
        return result;
    }
}

