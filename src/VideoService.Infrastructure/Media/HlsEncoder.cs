using VideoService.Application.Abstractions;

using VideoService.Core;
using System.Globalization;
using VideoService.Infrastructure.Storage;
namespace VideoService.Infrastructure.Media;
public sealed class HlsEncoder(ServicePaths paths, MediaToolRunner runner, MediaWorkLimits? limits = null) : IHlsEncoder
{
    private static string FormatInvariantDecimal(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
    public async Task EncodeHlsRenditionsAsync(string sourceKey, string workKey, SourceInfo source,
        IReadOnlyList<RenditionSpec> renditions, CancellationToken cancellationToken)
    {
        var input = paths.ResolveRelative(sourceKey);
        var workDirectory = paths.ResolveRelative(workKey);
        Directory.CreateDirectory(workDirectory);
        var count = renditions.Count;
        
        var graph = $"[0:v:0]fps=30,setpts=PTS-STARTPTS,split={count}" +
            string.Concat(Enumerable.Range(0, count).Select(i => $"[s{i}]")) + ";" +
            string.Join(';', renditions.Select((r, i) => $"[s{i}]scale={r.Width}:{r.Height}:flags=lanczos,setsar=1[v{i}]"));
        var args = new List<string> { "-hide_banner", "-v", "error", "-nostdin", "-n", "-xerror", "-protocol_whitelist", "file",
            "-threads", "2", "-f", "mov", "-enable_drefs", "0", "-use_absolute_path", "0", "-i", input, "-filter_complex_threads", "2", "-filter_complex", graph };
        for (var i = 0; i < count; i++)
        {
            var r = renditions[i];
            Directory.CreateDirectory(Path.Combine(workDirectory, r.Name));
            AddRenditionArguments(args, i, r, source);
        }
        await runner.RunMediaToolAsync("ffmpeg", args, workDirectory, (limits ?? MediaWorkLimits.Default).ProcessingTimeout, cancellationToken);
    }

    private static void AddRenditionArguments(List<string> args, int i, RenditionSpec r, SourceInfo source)
    {
       args.AddRange(["-map", $"[v{i}]", "-map_metadata", "-1", "-map_chapters", "-1", "-c:v", "libx264",
            "-threads:v", "2", "-preset", "veryfast", "-crf", "23", "-maxrate", r.MaxVideoBitrate.ToString(CultureInfo.InvariantCulture),
            "-bufsize", (r.MaxVideoBitrate * 2).ToString(CultureInfo.InvariantCulture), "-pix_fmt", "yuv420p", "-profile:v", "high",
            "-g", "60", "-keyint_min", "60", "-sc_threshold", "0", "-flags", "+cgop", "-x264-params", "open-gop=0",
            "-force_key_frames", "expr:gte(t,n_forced*2)", "-fps_mode", "cfr"]);
     
        if (source.HasAudio) args.AddRange(["-map", "0:a:0", "-c:a", "aac", "-profile:a", "aac_low", "-ac", "2", "-ar", "48000", "-b:a", "96k",
            "-af", "asetpts=PTS-STARTPTS"]);
        else args.Add("-an");

        args.AddRange(["-t", FormatInvariantDecimal(source.DurationSeconds), "-f", "hls", "-hls_time", "4", "-hls_playlist_type", "vod",
            "-hls_list_size", "0", "-hls_segment_type", "mpegts", "-hls_flags", "independent_segments+temp_file",
            "-hls_segment_filename", $"{r.Name}/segment_%05d.ts", $"{r.Name}/index.m3u8"]);
    }
}
