namespace Fortran2Cpp.Cli.Helpers;

/// <summary>
/// The Fortran file being translated and the sample name the generated <c>.cpp</c> is named after (decisions, CLI #3).
/// </summary>
/// <param name="SourcePath">The absolute path to the <c>.f90</c> file.</param>
/// <param name="SampleName">The name of the <c>.f90</c> file without the extension, and for <c>main.f90</c> the name of its folder.</param>
public sealed record SampleSource(string SourcePath, string SampleName)
{
    private const string MainFile = "main.f90";

    /// <summary>
    /// The input is a path to a <c>.f90</c> file or to a sample folder that has <c>main.f90</c> (decisions, CLI #5).
    /// When the input is not valid, prints the reason to <paramref name="stderr"/> and returns <c>null</c>.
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

    // The same rule as in the Verifier (decisions, Verification #9), so the translation and the executables have the same name.
    private static string GetSampleName(string fullPath)
    {
        var fileName = Path.GetFileNameWithoutExtension(fullPath);
        return !fileName.Equals("main") ? 
            fileName : 
            Path.GetFileName(Path.GetDirectoryName(fullPath)!);
    }
}
