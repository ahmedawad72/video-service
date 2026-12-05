namespace VideoService.Application.Uploads;

public sealed record ReceivedUploadSource(long ByteCount, string Sha256);
