using VideoService.Application.Abstractions;

using VideoService.Core;
using System.Globalization;
using System.Text.Json;
using VideoService.Infrastructure.Storage;
namespace VideoService.Infrastructure.Media;

public sealed class SourceProbe(ServicePaths paths, MediaToolRunner runner) : ISourceProbe
{
    public async Task<SourceInfo> ProbeAndValidateSourceAsync(string sourceKey, CancellationToken cancellationToken)
    {
        var input = paths.ResolveRelative(sourceKey);
        
        var result = await runner.RunMediaToolAsync("ffprobe", ["-v", "error", "-protocol_whitelist", "file", "-format_whitelist", "mov", "-enable_drefs", "0", "-use_absolute_path", "0",
            "-probesize", "10000000", "-analyzeduration", "10000000", "-show_streams", "-show_format", "-of", "json", input],
            paths.Root, TimeSpan.FromSeconds(15), cancellationToken);
        
        using var json = JsonDocument.Parse(result.StandardOutput);
        
        var streams = json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        
        var videos = streams.Where(x => GetOptionalJsonString(x, "codec_type") == "video").ToArray();
        
        var audio = streams.Where(x => GetOptionalJsonString(x, "codec_type") == "audio").ToArray();
        
        if (videos.Length != 1 || audio.Length > 1)
            throw new MediaFailure("unsupported_media");
        
        var v = videos[0];
        var format = json.RootElement.GetProperty("format");
        
        // غياب الـSAR يعامل كـsquare pixels. القيمة الصريحة غير 1:1 تحتاج معالجة مختلفة للحفاظ على الشكل.
        if (GetOptionalJsonString(v, "codec_name") != "h264" || 
            GetOptionalJsonString(v, "pix_fmt") is not ("yuv420p" or "yuvj420p" or "yuv444p") ||
            GetOptionalJsonString(v, "sample_aspect_ratio") is not (null or "N/A" or "0:1" or "1:1") ||
            GetOptionalJsonString(v, "color_transfer") is "smpte2084" or "arib-std-b67" ||
            GetOptionalJsonString(v, "color_primaries") == "bt2020" ||
            (audio.Length == 1 && GetOptionalJsonString(audio[0], "codec_name") != "aac"))
                   throw new MediaFailure("unsupported_media");
        
        var rotation = ReadRotation(v);
        
        if (!double.TryParse(GetOptionalJsonString(format, "duration"),
            CultureInfo.InvariantCulture, out var duration))
                throw new MediaFailure("invalid_media");

        var width = v.GetProperty("width").GetInt32();
        var height = v.GetProperty("height").GetInt32();
    
        var source = rotation is 90 or 270
            ? new SourceInfo(duration, height, width, audio.Length == 1)
            : new SourceInfo(duration, width, height, audio.Length == 1);

        MediaPolicy.SelectRenditionsForSource(source);
        return source;
    }

    private static int ReadRotation(JsonElement video)
    {
        double value = 0;
        if (video.TryGetProperty("tags", out var tags) && tags.TryGetProperty("rotate", out var tag) &&
            !double.TryParse(tag.GetString(), CultureInfo.InvariantCulture, out value))
            throw new MediaFailure("unsupported_media");
        if (video.TryGetProperty("side_data_list", out var side))
            foreach (var item in side.EnumerateArray())
                if (item.TryGetProperty("rotation", out var rotation)) value = rotation.GetDouble();
        if (!double.IsFinite(value) || value % 90 != 0) throw new MediaFailure("unsupported_media");
        return (int)((value % 360 + 360) % 360);
    }

    private static string? GetOptionalJsonString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) ? value.GetString() : null;
}
