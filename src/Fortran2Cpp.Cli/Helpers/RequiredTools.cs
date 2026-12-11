namespace Fortran2Cpp.Cli.Helpers;

/// <summary>
/// Checks for external tools on PATH before running the <c>Verifier</c> (decisions, CLI #6). Without it,
/// <c>CompilerRunner</c> would report a missing tool as a compile error (F2C5001/F2C5002, <c>BuildFailed</c>).
/// </summary>
public static class RequiredTools
{
    /// <summary>The compilers <c>verify</c> runs.</summary>
    public static readonly string[] Verify = ["gfortran", "g++"];

    /// <summary>The tools from <paramref name="tools"/> that were not found in any PATH folder, in the same order.</summary>
    public static IReadOnlyList<string> FindMissing(IEnumerable<string> tools)
    {
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return tools.Where(tool => !directories.Any(directory => ExistsIn(directory, tool))).ToList();
    }

    private static bool ExistsIn(string directory, string tool)
    {
        // On Windows the executable is called e.g. g++.exe
        string[] candidates = OperatingSystem.IsWindows() ? [tool + ".exe", tool] : [tool];
        return candidates.Any(name => File.Exists(Path.Combine(directory, name)));
    }
}
