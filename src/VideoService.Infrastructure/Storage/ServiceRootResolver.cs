namespace VideoService.Infrastructure.Storage;

public static class ServiceRootResolver
{
  
    public static string ResolveServiceRoot(string? configuredRoot, string applicationDirectory)
    {
        if (!string.IsNullOrWhiteSpace(configuredRoot))
        {
            var explicitRoot = Path.GetFullPath(configuredRoot);
            if (!File.Exists(Path.Combine(explicitRoot, "VideoService.slnx")))
                throw new InvalidOperationException("VIDEO_SERVICE_ROOT must point to a directory containing VideoService.slnx.");

            return explicitRoot;
        }

        for (var directory = new DirectoryInfo(Path.GetFullPath(applicationDirectory));
             directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "VideoService.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException("Cannot locate the service root. Set VIDEO_SERVICE_ROOT to the directory containing VideoService.slnx.");
    }
}
