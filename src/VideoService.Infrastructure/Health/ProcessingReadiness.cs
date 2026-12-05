using VideoService.Application.Abstractions;

using VideoService.Core;
using Microsoft.EntityFrameworkCore;
using VideoService.Infrastructure.Persistence;
using VideoService.Infrastructure.Media;
using VideoService.Infrastructure.Storage;
namespace VideoService.Infrastructure.Health;
public sealed class ProcessingReadiness(ServiceDbContext db, MediaToolPreflight preflight) : IProcessingReadiness
{
    public async Task<bool> IsReadyAsync(CancellationToken token)
    {
        if (!await db.Database.CanConnectAsync(token) || 
            (await db.Database.GetPendingMigrationsAsync(token)).Any()) 
                return false;

        return await preflight.CheckAsync(token);
    }
}
