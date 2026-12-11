namespace Fortran2Cpp.Ai;

/// <summary>Cache state: folder, number of entries and total size in bytes.</summary>
public sealed record AiCacheInfo(string Directory, int Entries, long Bytes);

/// <summary>The outcome of clearing: deleted entries and their size, and the files that could not be deleted.</summary>
public sealed record AiCacheClearResult(int Deleted, long Bytes, IReadOnlyList<string> Failed);

/// <summary>
/// The on-disk AI response cache (decisions.md, "AI name suggestions" #9). An entry is one <c>*.json</c> file directly in the folder.
/// Works with files only, without a model and without Ollama (decisions.md, "The <c>cache</c> command").
/// </summary>
public static class AiCache
{
    /// <summary>The default folder: <c>~/.local/share/fortran2cpp/ai-cache</c> on Linux, <c>%LOCALAPPDATA%</c> on Windows.</summary>
    public static string DefaultDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "fortran2cpp", "ai-cache");

    private const string EntryPattern = "*.json";

    /// <summary>Entries in the folder; a folder that does not exist is an empty cache.</summary>
    public static AiCacheInfo Info(string directory)
    {
        var entries = Entries(directory);
        return new AiCacheInfo(directory, entries.Count, entries.Sum(f => f.Length));
    }

    /// <summary>
    /// Deletes only <c>*.json</c> files directly in the folder, not subfolders or other files, so a wrong path does not delete
    /// someone else's files. A file that cannot be deleted goes into <see cref="AiCacheClearResult.Failed"/>, and the others are deleted.
    /// </summary>
    public static AiCacheClearResult Clear(string directory)
    {
        var deleted = 0;
        long bytes = 0;
        var failed = new List<string>();

        foreach (var file in Entries(directory))
        {
            try
            {
                var length = file.Length;
                file.Delete();
                deleted++;
                bytes += length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(file.FullName);
            }
        }

        return new AiCacheClearResult(deleted, bytes, failed);
    }

    private static List<FileInfo> Entries(string directory) =>
        Directory.Exists(directory)
            ? new DirectoryInfo(directory).EnumerateFiles(EntryPattern, SearchOption.TopDirectoryOnly).ToList()
            : [];
}
