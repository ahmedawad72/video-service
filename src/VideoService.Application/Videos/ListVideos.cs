using System.Text;
using System.Globalization;
using VideoService.Application.Abstractions;
using VideoService.Application.Errors;
using VideoService.Core;
namespace VideoService.Application.Videos;

// Cursor يثبت موضع آخر عنصر؛ لا نستخدم offset يتغير بإضافة عناصر جديدة.
public sealed class ListVideos(IVideoListReader reader)
{
    public async Task<VideoPage> ExecuteAsync(string? state, int limit, string? cursor, CancellationToken token)
    {
        if (limit < 1) throw new VideoOperationException("invalid_limit", FailureKind.Validation);
        limit = Math.Min(limit, 100);
        VideoState? filter = null;
        if (state is not null)
        {
            if (!Enum.TryParse<VideoState>(state, false, out var parsed) || !Enum.IsDefined(parsed))
                throw new VideoOperationException("invalid_state", FailureKind.Validation);
            filter = parsed;
        }
        long? time = null;
        Guid? id = null;
        if (cursor is not null)
        {
            try
            {
                if (cursor.Length > 256) throw new FormatException();
                var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split('|');
                if (parts.Length != 4 || parts[0] != "v1" || parts[3] != (state ?? "")) throw new FormatException();
                time = long.Parse(parts[1], CultureInfo.InvariantCulture);
                id = Guid.ParseExact(parts[2], "D");
            }
            catch (Exception error) when (error is FormatException or OverflowException)
            { throw new VideoOperationException("invalid_cursor", FailureKind.Validation); }
        }
        var rows = await reader.ReadAsync(filter, limit + 1, time, id, token);
        var items = rows.Take(limit).ToArray();
        var next = rows.Count > limit ? Convert.ToBase64String(Encoding.UTF8.GetBytes(
            $"v1|{items[^1].CreatedAtUnixMs.ToString(CultureInfo.InvariantCulture)}|{items[^1].VideoId:D}|{state ?? ""}")) : null;
        return new VideoPage(items, next);
    }
}
