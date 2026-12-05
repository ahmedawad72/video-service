using VideoService.Infrastructure.Storage;
using System.Diagnostics;
using System.Text;
using VideoService.Core;
using Microsoft.Extensions.Logging;

namespace VideoService.Infrastructure.Media;

public sealed class MediaToolRunner(ServicePaths paths, ILogger<MediaToolRunner>? logger = null)
{
    public bool Available =>
        File.Exists(ResolveMediaToolExecutablePath("ffmpeg")) &&
        File.Exists(ResolveMediaToolExecutablePath("ffprobe"));

    private string ResolveMediaToolExecutablePath(string tool) =>
        paths.ResolveRelative($"tools/ffmpeg/ffmpeg-9.1-essentials_build/bin/{tool}.exe");

    public async Task<ToolResult> RunMediaToolAsync(string tool, IEnumerable<string> arguments, string workingDirectory,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (tool is not ("ffmpeg" or "ffprobe"))
            throw new ArgumentOutOfRangeException(nameof(tool));
        
        var start = new ProcessStartInfo(ResolveMediaToolExecutablePath(tool))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        
        using var lifetime = new MediaProcessLifetime();
        using var process = new Process { StartInfo = start };
        
        process.Start();
        lifetime.Attach(process);
        logger?.LogInformation("Media process attached: {ProcessId}", process.Id);

        var stdout = DrainOutputWithRetentionLimitAsync(process.StandardOutput, 256 * 1024);
        var stderr = DrainOutputWithRetentionLimitAsync(process.StandardError, 16 * 1024);
       
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(timeout);
        
        try
        {
            await process.WaitForExitAsync(budget.Token);
        }
        catch (OperationCanceledException)
        {
            try 
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true); 
            }
            catch (InvalidOperationException) 
            {
            }
            
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdout, stderr);

            if (cancellationToken.IsCancellationRequested)
                throw;
            
            throw new MediaFailure("processing_timeout");
        }
      
        var result = new ToolResult(await stdout, await stderr);
        
        if (process.ExitCode != 0) 
            throw new MediaFailure(tool == "ffprobe" ? "invalid_media" : "encoder_failed")
        {
            Data = { ["stderr"] = result.StandardError }
        };

        return result;
    }

    private static async Task<string> DrainOutputWithRetentionLimitAsync(StreamReader reader, int limit)
    {
        var buffer = new char[4096];
        var text = new StringBuilder();
        int count;
     
        while ((count = await reader.ReadAsync(buffer)) != 0)
        {
            var remaining = limit - text.Length;
          
            if (remaining > 0) 
                text.Append(buffer, 0, Math.Min(remaining, count));
        }

        return text.ToString();
    }
}

