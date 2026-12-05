namespace VideoService.Api.Routing;

internal static class VideoRoutes
{
    public const string Videos = "api/v1/videos";
    public const string Media = "media";

    public static string Status(Guid id) => $"/{Videos}/{id:D}";

    public static string MasterPlaylist(Guid id, string? token = null) => token is null
        ? $"/{Media}/{id:D}/master.m3u8"
        : $"/{Media}/{id:D}/{token}/master.m3u8";
}
