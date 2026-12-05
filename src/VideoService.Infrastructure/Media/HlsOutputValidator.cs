using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using VideoService.Application.Abstractions;
using VideoService.Application.Processing;
using VideoService.Core;
using VideoService.Infrastructure.Storage;

namespace VideoService.Infrastructure.Media;
public sealed class HlsOutputValidator(ServicePaths paths, MediaToolRunner runner, ILogger<HlsOutputValidator>? logger = null,
    MediaWorkLimits? limits = null) : IHlsOutputValidator
{
    private const int MaxConcurrentSegmentProbes = 4;

    public async Task<IReadOnlyList<EncodedRendition>> ValidateHlsOutputsAndWriteMasterPlaylistAsync(string workKey, string outputPrefix,
        SourceInfo source, IReadOnlyList<RenditionSpec> specs, CancellationToken cancellationToken)
    {
        var workDirectory = paths.ResolveRelative(workKey);
        if (specs.Count == 0) throw new MediaFailure("output_validation_failed");
        var master = new List<string> { "#EXTM3U", "#EXT-X-VERSION:6", "#EXT-X-INDEPENDENT-SEGMENTS" };

        var result = new List<EncodedRendition>();

        HlsVariantPlaylist? previous = null;

        foreach (var spec in specs)
        {
            var variantKey = $"{spec.Name}/index.m3u8";
            var playlistPath = Path.Combine(workDirectory, variantKey);
            var playlist = await HlsVariantPlaylist.ReadAsync(playlistPath, source.DurationSeconds, cancellationToken);
            if (previous is not null && !playlist.AlignsWith(previous))
                throw new MediaFailure("output_validation_failed");
            previous = playlist;

            var probeWatch = Stopwatch.StartNew();
            var (bytes, peak) = await ValidateSegmentsAsync(workDirectory, spec, playlist, cancellationToken);
            var segmentProbeMs = probeWatch.ElapsedMilliseconds;
            probeWatch.Restart();
            await ValidateStreamsAsync(workDirectory, playlistPath, source, cancellationToken);
            logger?.LogInformation("Validated {Rendition}: {SegmentCount} segments; segment probes {SegmentProbeMs} ms; stream check and decode {StreamValidationMs} ms",
                spec.Name, playlist.Segments.Length, segmentProbeMs, probeWatch.ElapsedMilliseconds);

            var averageBandwidth = (long)Math.Ceiling(bytes * 8 / playlist.DurationSeconds);
            master.Add($"#EXT-X-STREAM-INF:BANDWIDTH={(long)Math.Ceiling(peak)},AVERAGE-BANDWIDTH={averageBandwidth},RESOLUTION={spec.Width}x{spec.Height},FRAME-RATE=30.000");
            master.Add(variantKey);
            result.Add(new(spec, $"{outputPrefix}/{variantKey}", bytes));
        }

        await File.WriteAllLinesAsync(Path.Combine(workDirectory, "master.m3u8"), master, cancellationToken);
        return result;
    }

    private async Task<(long Bytes, double Peak)> ValidateSegmentsAsync(string workDirectory, RenditionSpec spec,
        HlsVariantPlaylist playlist, CancellationToken cancellationToken)
    {
        long bytes = 0;
        double peak = 0;
        var segments = playlist.Segments;
        var segmentPaths = new string[segments.Length];

        for (var i = 0; i < segments.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!System.Text.RegularExpressions.Regex.IsMatch(segments[i], "^segment_[0-9]{5}\\.ts$"))
                throw new MediaFailure("output_validation_failed");

            var segment = Path.Combine(workDirectory, spec.Name, segments[i]);
            var info = new FileInfo(segment);
            if (!info.Exists || info.Length == 0)
                throw new MediaFailure("output_validation_failed");

            var size = info.Length;
            bytes += size;
            peak = Math.Max(peak, size * 8d / playlist.Durations[i]);
            segmentPaths[i] = segment;
        }

        // كل Segment تتفحص منفصلة. الحد الثابت يمنع إنشاء Process لكل الـSegments في نفس اللحظة.
        await Parallel.ForEachAsync(segmentPaths, new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Min(MaxConcurrentSegmentProbes, Environment.ProcessorCount),
            CancellationToken = cancellationToken
        }, (segment, token) => ValidateSegmentFramesAsync(workDirectory, spec, segment, token));

        return (bytes, peak);
    }

    private async ValueTask ValidateSegmentFramesAsync(string workDirectory, RenditionSpec spec, string segment, CancellationToken cancellationToken)
    {
        var probe = await runner.RunMediaToolAsync("ffprobe", ["-v", "error", "-protocol_whitelist", "file", "-select_streams", "v:0",
            "-read_intervals", "%+#32", "-show_frames", "-show_entries", "frame=key_frame,width,height", "-of", "json", segment],
            workDirectory, TimeSpan.FromSeconds(15), cancellationToken);

        using var doc = JsonDocument.Parse(probe.StandardOutput);
        var frames = doc.RootElement.GetProperty("frames");
        if (frames.GetArrayLength() == 0 ||
            frames[0].GetProperty("key_frame").GetInt32() != 1 ||
            frames[0].GetProperty("width").GetInt32() != spec.Width ||
            frames[0].GetProperty("height").GetInt32() != spec.Height)
            throw new MediaFailure("output_validation_failed");
    }
    
    private async Task ValidateStreamsAsync(string workDirectory, string playlist, SourceInfo source, CancellationToken cancellationToken)
    {
        var streamProbe = await runner.RunMediaToolAsync("ffprobe", ["-v", "error", "-protocol_whitelist", "file", "-show_streams", "-of", "json", playlist],
            workDirectory, TimeSpan.FromSeconds(15), cancellationToken);

        using (var metadata = JsonDocument.Parse(streamProbe.StandardOutput))
        {
            var streams = metadata.RootElement.GetProperty("streams").EnumerateArray().ToArray();

            var video = streams.Where(x => GetOptionalJsonString(x, "codec_type") == "video").ToArray();

            var audio = streams.Where(x => GetOptionalJsonString(x, "codec_type") == "audio").ToArray();

            if (video.Length != 1 ||
                GetOptionalJsonString(video[0], "codec_name") != "h264" ||
                GetOptionalJsonString(video[0], "pix_fmt") != "yuv420p" ||
                audio.Length != (source.HasAudio ? 1 : 0) ||
                (source.HasAudio && (GetOptionalJsonString(audio[0], "codec_name") != "aac" || audio[0].GetProperty("channels").GetInt32() != 2)))
                throw new MediaFailure("output_validation_failed");
        }

        await runner.RunMediaToolAsync("ffmpeg", ["-hide_banner", "-v", "error", "-xerror", "-nostdin", "-protocol_whitelist", "file",
            "-i", playlist, "-map", "0:v:0", "-map", "0:a:0?", "-f", "null", "-"], workDirectory,
            (limits ?? MediaWorkLimits.Default).ProcessingTimeout, cancellationToken);

    }
    
    private static string? GetOptionalJsonString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) ? value.GetString() : null;
}
