using VideoService.Application.Uploads;
using VideoService.Core;

namespace VideoService.Application.Abstractions;

public interface IUploadSourceStorage
{
    UploadAttempt CreateAttempt(Guid videoId);
    Task<ReceivedUploadSource> ReceiveAsync(Stream input, long? declaredLength, UploadAttempt attempt, CancellationToken cancellationToken);
    void Promote(UploadAttempt attempt);
    void RemovePartial(UploadAttempt attempt);
}
