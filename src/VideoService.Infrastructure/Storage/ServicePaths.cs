using Microsoft.Data.Sqlite;

namespace VideoService.Infrastructure.Storage;

public sealed class ServicePaths
{
    public string Root { get; }
    public string DatabasePath 
        => ResolveRelative("data/metadata/video-service.db");
    public string MediaRoot 
        => ResolveRelative("data/media");
   
    public string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DatabasePath,
        ForeignKeys = true,
        DefaultTimeout = 5,
        Mode = SqliteOpenMode.ReadWrite
    }.ToString();

    public ServicePaths(string root)
    {
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        RejectReparsePoints(Root);
    }

    public string ResolveRelative(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) ||
            Path.IsPathRooted(relative) ||
            relative.Contains(':'))
            throw new InvalidOperationException("Storage key must be relative.");
     
        var segments = relative.Replace('\\', '/').Split('/');
        
        if (segments.Any(x => x is ".." or "." or "" || x.EndsWith(' ') || x.EndsWith('.')))
            throw new InvalidOperationException("Invalid storage key.");
        
        var resolved = Path.GetFullPath(Path.Combine(Root, relative));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        
        if (!resolved.StartsWith(Root + Path.DirectorySeparatorChar, comparison))
            throw new InvalidOperationException("Storage path is outside service root.");

        RejectReparsePoints(resolved);
        return resolved;
    }

   
    public void InitializeDirectories()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        foreach (var prefix in new[] { "sources", "work", "outputs" })
            Directory.CreateDirectory(ResolveRelative($"data/media/{prefix}"));
    }

    public void CheckMediaWritable()
    {
        var file = ResolveRelative($"data/media/.health-{Guid.NewGuid():N}");

        using var probe = 
            new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

        probe.WriteByte(1);
        probe.Flush(true);
    }

    private static void RejectReparsePoints(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Storage paths must not traverse links or junctions.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }
}
