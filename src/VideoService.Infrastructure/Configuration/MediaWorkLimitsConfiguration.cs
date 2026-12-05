using System.Globalization;
using VideoService.Core;

namespace VideoService.Infrastructure.Configuration;

internal static class MediaWorkLimitsConfiguration
{
    private const long BytesPerMiB = 1024L * 1024;
    private const int MaxTimeoutSeconds = 14400;

    public static MediaWorkLimits ReadFromEnvironment()
    {
        var defaults = MediaWorkLimits.Default;
        var uploadMiB = ReadPositiveInt("VIDEO_SERVICE_MAX_UPLOAD_MIB", (int)(defaults.MaxUploadBytes / BytesPerMiB), 8192);
        var uploadSeconds = ReadPositiveInt("VIDEO_SERVICE_UPLOAD_TIMEOUT_SECONDS", (int)defaults.UploadTimeout.TotalSeconds, MaxTimeoutSeconds);
        var processingSeconds = ReadPositiveInt("VIDEO_SERVICE_PROCESSING_TIMEOUT_SECONDS", (int)defaults.ProcessingTimeout.TotalSeconds, MaxTimeoutSeconds);
        return new(uploadMiB * BytesPerMiB, TimeSpan.FromSeconds(uploadSeconds), TimeSpan.FromSeconds(processingSeconds));
    }

    private static int ReadPositiveInt(string name, int fallback, int max)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (value is null) return fallback;
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= max)
            return number;

        throw new InvalidOperationException($"{name} must be between 1 and {max}.");
    }
}
