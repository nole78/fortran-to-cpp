namespace Fortran2Cpp.Cli.Helpers;

/// <summary>
/// Fortran fajl koji se prevodi i ime uzorka po kom se zove generisani <c>.cpp</c> (odluke, CLI #3).
/// </summary>
/// <param name="SourcePath">Apsolutna putanja do <c>.f90</c> fajla.</param>
/// <param name="SampleName">Ime <c>.f90</c> fajla bez ekstenzije, a za <c>main.f90</c> ime njegovog foldera.</param>
public sealed record SampleSource(string SourcePath, string SampleName)
{
    private const string MainFile = "main.f90";

    /// <summary>
    /// Ulaz je putanja do <c>.f90</c> fajla ili do foldera uzorka koji ima <c>main.f90</c> (odluke, CLI #5).
    /// Kad ulaz ne valja, ispisuje razlog na <paramref name="stderr"/> i vraća <c>null</c>.
    /// </summary>
    public static SampleSource? Resolve(string inputPath, TextWriter stderr)
    {
        if (Directory.Exists(inputPath))
        {
            var mainPath = Path.Combine(inputPath, MainFile);
            if (!File.Exists(mainPath))
            {
                stderr.WriteLine($"Folder does not contain {MainFile}: {inputPath}");
                return null;
            }

            var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(inputPath)));
            return new SampleSource(Path.GetFullPath(mainPath), folderName);
        }

        if (File.Exists(inputPath))
        {
            if (!Path.GetExtension(inputPath).Equals(".f90", StringComparison.OrdinalIgnoreCase))
            {
                stderr.WriteLine($"Not a Fortran source file (.f90): {inputPath}");
                return null;
            }

            var fullPath = Path.GetFullPath(inputPath);
            return new SampleSource(fullPath, GetSampleName(fullPath));
        }

        stderr.WriteLine($"Input does not exist: {inputPath}");
        return null;
    }

    // Isto pravilo kao u Verifier-u (odluke, Verifikacija #9), da prevod i izvršni fajlovi imaju isto ime.
    private static string GetSampleName(string fullPath)
    {
        var fileName = Path.GetFileNameWithoutExtension(fullPath);
        return !fileName.Equals("main") ? 
            fileName : 
            Path.GetFileName(Path.GetDirectoryName(fullPath)!);
    }
}
