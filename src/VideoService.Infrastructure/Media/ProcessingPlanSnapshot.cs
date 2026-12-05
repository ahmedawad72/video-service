using VideoService.Core;

namespace VideoService.Infrastructure.Media;

internal static class ProcessingPlanSnapshot
{
    public static string Serialize(SourceInfo source, IReadOnlyList<RenditionSpec> renditions, MediaWorkLimits limits)
    {
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            pipelineVersion = MediaPolicy.Version,
            ffmpegBuild = "9.1-essentials_build",
            source,
            renditions,
            encoder = "libx264",
            preset = "veryfast",
            crf = 23,
            pixelFormat = "yuv420p",
            profile = "high",
            fps = 30,
            segmentSeconds = 4,
            gopFrames = 60,
            sceneCut = false,
            openGop = false,
            bufferMultiplier = 2,
            threadsPerEncoder = 2,
            filterThreads = 2,
            audioCodec = "aac_low",
            audioBitrate = 96000,
            audioChannels = 2,
            audioSampleRate = 48000,
            protocolWhitelist = "file",
            totalAttemptTimeoutSeconds = (int)limits.ProcessingTimeout.TotalSeconds
        });
    }
}
