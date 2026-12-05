using System.Security.Cryptography;

namespace VideoService.Api.Configuration;

internal sealed record IntegrationAccessOptions(byte[] ManagementKey, byte[] PlaybackKey, int PlaybackLifetimeSeconds, string[] PlaybackOrigins)
{
    public const string PlaybackCorsPolicy = "VideoPlayback";

    public static IntegrationAccessOptions? Load()
    {
        var mode = Environment.GetEnvironmentVariable("VIDEO_SERVICE_MODE");
        if (string.IsNullOrEmpty(mode) || mode == "local") return null;
        if (mode != "integration") throw new InvalidOperationException("VIDEO_SERVICE_MODE must be local or integration.");

        var management = ReadKey("VIDEO_SERVICE_MANAGEMENT_KEY");
        var playback = ReadKey("VIDEO_SERVICE_PLAYBACK_KEY");
        if (CryptographicOperations.FixedTimeEquals(management, playback))
            throw new InvalidOperationException("The management and playback keys must be different.");

        var configuredLifetime = Environment.GetEnvironmentVariable("VIDEO_SERVICE_PLAYBACK_TTL_SECONDS") ?? "14400";
        if (!int.TryParse(configuredLifetime, out var lifetime) || lifetime is < 1 or > 86400)
            throw new InvalidOperationException("VIDEO_SERVICE_PLAYBACK_TTL_SECONDS must be between 1 and 86400.");

        var origins = (Environment.GetEnvironmentVariable("VIDEO_SERVICE_PLAYBACK_ORIGINS") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ParseOrigin).Distinct(StringComparer.Ordinal).ToArray();
        return new(management, playback, lifetime, origins);
    }

    private static byte[] ReadKey(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (value is not null && value.Length == 64 && value.All(Uri.IsHexDigit))
            return Convert.FromHexString(value);
        throw new InvalidOperationException(name + " must be a 32-byte hex key.");
    }

    private static string ParseOrigin(string input)
    {
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
            uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)))
            throw new InvalidOperationException("VIDEO_SERVICE_PLAYBACK_ORIGINS must contain HTTPS origins or HTTP loopback origins.");
        return uri.GetLeftPart(UriPartial.Authority);
    }
}
