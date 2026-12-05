using VideoService.Application.Uploads;
using VideoService.Core;

namespace VideoService.Application.Abstractions;

// كل عملية كتابة هنا Transaction قصيرة؛ لا تبقى مفتوحة أثناء استقبال Stream.
public interface IUploadStore
{
    Task ReserveAsync(Video existing, UploadReservation reservation, CancellationToken cancellationToken);
    Task FinalizeAsync(UploadReservation reservation, ReceivedUploadSource source, CancellationToken cancellationToken);
    Task AbandonAsync(UploadReservation reservation, CancellationToken cancellationToken);
}
