namespace Fortran2Cpp.Cli.Helpers;

/// <summary>
/// Provera spoljnih alata na PATH-u pre pokretanja <c>Verifier</c>-a (odluke, CLI #6). Bez nje bi
/// <c>CompilerRunner</c> alat koji fali prijavio kao grešku kompajliranja (F2C5001/F2C5002, <c>BuildFailed</c>).
/// </summary>
public static class RequiredTools
{
    /// <summary>Kompajleri koje <c>verify</c> pokreće.</summary>
    public static readonly string[] Verify = ["gfortran", "g++"];

    /// <summary>Alati iz <paramref name="tools"/> koji nisu nađeni ni u jednom folderu sa PATH-a, istim redom.</summary>
    public static IReadOnlyList<string> FindMissing(IEnumerable<string> tools)
    {
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return tools.Where(tool => !directories.Any(directory => ExistsIn(directory, tool))).ToList();
    }

    private static bool ExistsIn(string directory, string tool)
    {
        // Na Windows-u se izvršni fajl zove npr. g++.exe
        string[] candidates = OperatingSystem.IsWindows() ? [tool + ".exe", tool] : [tool];
        return candidates.Any(name => File.Exists(Path.Combine(directory, name)));
    }
}
