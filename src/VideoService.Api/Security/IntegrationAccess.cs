using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using VideoService.Api.Configuration;
using VideoService.Api.Routing;

namespace VideoService.Api.Security;

public sealed class IntegrationAccess
{
    private readonly IntegrationAccessOptions? options;
    private readonly TimeProvider clock;

    internal IntegrationAccess(IntegrationAccessOptions? options, TimeProvider clock)
    {
        this.options = options;
        this.clock = clock;
    }

    public bool Enabled => options is not null;

    public bool HasManagementAccess(string header)
    {
        if (options is null) return true;
        const string prefix = "Bearer ";
        if (header.Length != prefix.Length + 64 || !header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;
        Span<byte> supplied = stackalloc byte[32];
        return Convert.FromHexString(header.AsSpan(prefix.Length), supplied, out _, out var written) ==
            System.Buffers.OperationStatus.Done && written == supplied.Length &&
            CryptographicOperations.FixedTimeEquals(supplied, options.ManagementKey);
    }

    public (string Url, DateTimeOffset? ExpiresAtUtc) CreatePlaybackUrl(Guid videoId)
    {
        if (options is null) return (VideoRoutes.MasterPlaylist(videoId), null);
        var expires = clock.GetUtcNow().AddSeconds(options.PlaybackLifetimeSeconds).ToUnixTimeSeconds();
        var expiry = expires.ToString(CultureInfo.InvariantCulture);
        // الـToken موجود في مسار الـMaster، فالروابط النسبية تحمل نفس الصلاحية للـVariants والـSegments.
        return (VideoRoutes.MasterPlaylist(videoId, $"{expiry}.{Sign(videoId, expiry)}"),
            DateTimeOffset.FromUnixTimeSeconds(expires));
    }

    public bool TryGetPlaybackAsset(Guid videoId, string? requested, out string? asset)
    {
        asset = requested;
        if (options is null) return true;
        asset = null;
        if (requested is null) return false;
        var slash = requested.IndexOf('/');
        if (slash is < 45 or > 56) return false;
        var token = requested.AsSpan(0, slash);
        var dot = token.IndexOf('.');
        if (dot < 1 || token.Length - dot - 1 != 43 ||
            !long.TryParse(token[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out var expires) ||
            expires <= clock.GetUtcNow().ToUnixTimeSeconds())
            return false;

        var expected = Sign(videoId, token[..dot].ToString());
        Span<byte> provided = stackalloc byte[43 * 3];
        var count = Encoding.UTF8.GetBytes(token[(dot + 1)..], provided);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), provided[..count])) return false;
        asset = requested[(slash + 1)..];
        return true;
    }

    private string Sign(Guid videoId, string expiry) => WebEncoders.Base64UrlEncode(
        HMACSHA256.HashData(options!.PlaybackKey, Encoding.ASCII.GetBytes($"playback-v1:{videoId:N}:{expiry}")));
}
