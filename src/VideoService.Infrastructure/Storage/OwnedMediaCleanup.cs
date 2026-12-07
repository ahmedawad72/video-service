namespace VideoService.Infrastructure.Storage;

public sealed class OwnedMediaCleanup(ServicePaths paths)
{
    public bool SourceExists(string key) => File.Exists(paths.ResolveRelative(key));

    public void DeleteVideo(Guid id)
    {
        foreach (var area in new[] { "sources", "work", "outputs" }) DeleteDirectory($"data/media/{area}/{id:D}");
    }

    public void DeleteUpload(Guid video, Guid upload)
        => DeleteDirectory($"data/media/sources/{video:D}/{upload:D}");

    public void DeleteSources(Guid video)
        => DeleteDirectory($"data/media/sources/{video:D}");
    
    public void DeleteAttempt(Guid video, Guid attempt)
    {
        foreach (var area in new[] { "work", "outputs" }) DeleteDirectory($"data/media/{area}/{video:D}/{attempt:D}");
    }
    
    private void DeleteDirectory(string key)
    {
        var target = paths.ResolveRelative(key);
        var root = Path.TrimEndingDirectorySeparator(paths.MediaRoot) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
     
        if (!target.StartsWith(root, comparison))
            throw new InvalidOperationException("Unowned cleanup target");
        
        if (!Directory.Exists(target))
            return;
        
        VerifyTree(target);
        Directory.Delete(paths.ResolveRelative(key), recursive: true);
    }
   
    private static void VerifyTree(string directory)
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked cleanup path");

        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            var attrs = File.GetAttributes(entry);
           
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked cleanup entry");
           
            if ((attrs & FileAttributes.Directory) != 0) 
                VerifyTree(entry);
        }
    }
}
