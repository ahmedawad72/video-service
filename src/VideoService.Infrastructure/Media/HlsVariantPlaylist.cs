using System.Globalization;
using VideoService.Core;

namespace VideoService.Infrastructure.Media;

// يقرأ Playlist المُولّدة ويجمع الحدود الزمنية اللازمة لمقارنة الجودات.
internal sealed record HlsVariantPlaylist(string[] Segments, double[] Durations, double DurationSeconds)
{
    private const string DurationTag = "#EXTINF:";
    private const double SourceDurationToleranceSeconds = 0.25;
    private const double SegmentAlignmentToleranceSeconds = 0.04;

    public static async Task<HlsVariantPlaylist> ReadAsync(string path, double sourceDuration, CancellationToken cancellationToken)
    {
        var lines = await File.ReadAllLinesAsync(path, cancellationToken);
        if (!lines.Contains("#EXT-X-ENDLIST") || !lines.Contains("#EXT-X-PLAYLIST-TYPE:VOD"))
            throw new MediaFailure("output_validation_failed");

        var durations = lines.Where(line => line.StartsWith(DurationTag, StringComparison.Ordinal))
            .Select(ParseDuration).ToArray();
        var segments = lines.Where(line => line.Length > 0 && !line.StartsWith('#')).ToArray();
        var totalDuration = durations.Sum();

        if (segments.Length == 0 || durations.Length != segments.Length ||
            durations.Any(duration => !double.IsFinite(duration) || duration <= 0) ||
            Math.Abs(totalDuration - sourceDuration) > SourceDurationToleranceSeconds)
            throw new MediaFailure("output_validation_failed");

        return new(segments, durations, totalDuration);
    }

    public bool AlignsWith(HlsVariantPlaylist reference)
    {
        if (Durations.Length != reference.Durations.Length) return false;
        for (var i = 0; i < Durations.Length; i++)
        {
            if (Math.Abs(Durations[i] - reference.Durations[i]) > SegmentAlignmentToleranceSeconds)
                return false;
        }
        return true;
    }

    private static double ParseDuration(string line)
    {
        if (!double.TryParse(line[DurationTag.Length..].TrimEnd(','), CultureInfo.InvariantCulture, out var duration))
            throw new MediaFailure("output_validation_failed");
        return duration;
    }
}
