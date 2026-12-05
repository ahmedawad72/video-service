using VideoService.Core;

namespace VideoService.Application.Uploads;

public sealed record UploadReservation(UploadAttempt Attempt, long Revision);
