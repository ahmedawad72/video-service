using System.Buffers;
using System.Security.Cryptography;
using VideoService.Application.Abstractions;
using VideoService.Application.Errors;
using VideoService.Application.Uploads;
using VideoService.Core;

namespace VideoService.Infrastructure.Storage;

public sealed class LocalUploadSourceStorage(ServicePaths paths, MediaWorkLimits? limits = null) : IUploadSourceStorage
{
    private const int UploadBufferSize = 64 * 1024;
    private static readonly TimeSpan UploadFinalizationMargin = TimeSpan.FromMinutes(1);
    private readonly MediaWorkLimits workLimits = limits ?? MediaWorkLimits.Default;
  
    
    
    public UploadAttempt CreateAttempt(Guid videoId)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var uploadId = Guid.NewGuid();
        var prefix = $"data/media/sources/{videoId:D}/{uploadId:D}";
        
        return new UploadAttempt
        {
            Id = uploadId,
            VideoId = videoId,
            TemporaryKey = $"{prefix}/source.part",
            FinalSourceKey = $"{prefix}/source.bin",
            State = UploadState.Receiving,
            StartedAtUnixMs = now,
            LeaseExpiresAtUnixMs = now + (long)(workLimits.UploadTimeout + UploadFinalizationMargin).TotalMilliseconds
        };
    }

    public async Task<ReceivedUploadSource> ReceiveAsync(
        Stream input, long? declaredLength, UploadAttempt attempt, CancellationToken cancellationToken)
    {
        var temporaryKey = attempt.TemporaryKey;
        var temporaryPath = paths.ResolveRelative(temporaryKey);
        Directory.CreateDirectory(paths.ResolveRelative(Path.GetDirectoryName(temporaryKey)!));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        
        // نحتفظ بدقيقة قبل انتهاء الـLease لنقل الملف وتثبيت نتيجة الرفع في الـDatabase.
        var remainingMs = attempt.LeaseExpiresAtUnixMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            - (long)UploadFinalizationMargin.TotalMilliseconds;
        timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Clamp(remainingMs, 0, workLimits.UploadTimeout.TotalMilliseconds)));
        
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        
        long received = 0;
        var buffer = ArrayPool<byte>.Shared.Rent(UploadBufferSize);
        try
        {
            await using var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, UploadBufferSize, FileOptions.Asynchronous);
          
            int count;
            while ((count = await input.ReadAsync(buffer.AsMemory(), timeout.Token)) != 0)
            {
                received += count;
              
                if (received > workLimits.MaxUploadBytes)
                    throw new VideoOperationException("upload_too_large", FailureKind.PayloadTooLarge);

                await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                hash.AppendData(buffer, 0, count);
            }

            if (received == 0)
                throw new VideoOperationException("empty_upload", FailureKind.Validation);
         
            if (declaredLength.HasValue && declaredLength.Value != received)
                throw new VideoOperationException("incomplete_upload", FailureKind.Validation);

            await output.FlushAsync(timeout.Token);
            output.Flush(flushToDisk: true);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return new ReceivedUploadSource(received, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    public void Promote(UploadAttempt attempt) 
        => File.Move(paths.ResolveRelative(attempt.TemporaryKey), paths.ResolveRelative(attempt.FinalSourceKey));

    public void RemovePartial(UploadAttempt attempt) 
        => File.Delete(paths.ResolveRelative(attempt.TemporaryKey));
}
