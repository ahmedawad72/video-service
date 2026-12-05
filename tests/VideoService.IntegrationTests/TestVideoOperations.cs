using VideoService.Application.Abstractions;
using VideoService.Application.Processing;
using VideoService.Application.Errors;
using VideoService.Application.Videos;
using VideoService.Application.Uploads;
using VideoService.Application.Playback;
using VideoService.Core;
using Microsoft.Extensions.Logging.Abstractions;
using VideoService.Infrastructure.Persistence;
using VideoService.Infrastructure.Persistence.Stores;
using VideoService.Infrastructure.Storage;
namespace VideoService.IntegrationTests;
internal sealed class TestVideoOperations(ServiceDbContext db, ServicePaths paths, MediaWorkLimits? limits = null)
{
    public Task<Video> CreateVideoAsync(string? title, CancellationToken token) => new CreateVideo(new VideoStore(db)).ExecuteAsync(title, token);
    public Task UploadVideoContentAsync(Guid id, Stream input, long? length, CancellationToken token) =>
        new UploadVideo(new VideoStore(db), new UploadStore(db), new LocalUploadSourceStorage(paths, limits),
            NullLogger<UploadVideo>.Instance, limits).ExecuteAsync(id, input, length, token);
}
