namespace Fortran2Cpp.Ai;

/// <summary>Stanje keša: folder, broj unosa i ukupna veličina u bajtovima.</summary>
public sealed record AiCacheInfo(string Directory, int Entries, long Bytes);

/// <summary>Ishod brisanja: obrisani unosi i njihova veličina, i fajlovi koji nisu mogli da se obrišu.</summary>
public sealed record AiCacheClearResult(int Deleted, long Bytes, IReadOnlyList<string> Failed);

/// <summary>
/// Keš AI odgovora na disku (odluke.md, „AI predlozi imena” #9). Unos je jedan <c>*.json</c> fajl direktno u folderu.
/// Radi samo sa fajlovima, bez modela i bez Ollama (odluke.md, „Komanda <c>cache</c>”).
/// </summary>
public static class AiCache
{
    /// <summary>Podrazumevani folder: <c>~/.local/share/fortran2cpp/ai-cache</c> na Linux-u, <c>%LOCALAPPDATA%</c> na Windows-u.</summary>
    public static string DefaultDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "fortran2cpp", "ai-cache");

    private const string EntryPattern = "*.json";

    /// <summary>Unosi u folderu; folder koji ne postoji je prazan keš.</summary>
    public static AiCacheInfo Info(string directory)
    {
        var entries = Entries(directory);
        return new AiCacheInfo(directory, entries.Count, entries.Sum(f => f.Length));
    }

    /// <summary>
    /// Briše samo <c>*.json</c> fajlove direktno u folderu, ne podfoldere ni druge fajlove, da pogrešna putanja ne obriše
    /// nešto tuđe. Fajl koji ne može da se obriše ide u <see cref="AiCacheClearResult.Failed"/>, a ostali se brišu.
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
