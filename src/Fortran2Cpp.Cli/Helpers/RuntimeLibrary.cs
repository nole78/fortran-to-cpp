namespace Fortran2Cpp.Cli.Helpers;

/// <summary>
/// The C++ runtime (<c>f2c/</c>) that the build copies next to the tool's executable (decisions, CLI #4).
/// It is looked up relative to the tool, not the current folder, so the tool also works outside the repo root.
/// </summary>
public static class RuntimeLibrary
{
    /// <summary>The folder name both in the build output and in the generated project; generated code has <c>#include "f2c/runtime.hpp"</c>.</summary>
    public const string FolderName = "f2c";

    private const string MainHeader = "runtime.hpp";

    /// <summary>The path to <c>f2c/</c> next to the tool, or <c>null</c> if there is none.</summary>
    public static string? Locate()
    {
        var path = Path.Combine(AppContext.BaseDirectory, FolderName);
        return Directory.Exists(path) ? path : null;
    }

    /// <summary>
    /// The folder that CONTAINS <c>f2c/</c> (the tool's folder), for g++ <c>-I</c>: generated code has
    /// <c>#include "f2c/runtime.hpp"</c>, so <c>-I</c> must not point to <c>f2c/</c> itself.
    /// <c>null</c> if there is no <c>f2c/runtime.hpp</c> next to the tool.
    /// </summary>
    public static string? LocateIncludeDirectory()
    {
        var includeDirectory = AppContext.BaseDirectory;
        return File.Exists(Path.Combine(includeDirectory, FolderName, MainHeader)) ? includeDirectory : null;
    }

    /// <summary>Copies the whole <c>f2c/</c> to <c>&lt;destinationDirectory&gt;/f2c/</c>, overwriting existing files.</summary>
    public static void CopyTo(string runtimePath, string destinationDirectory)
    {
        var target = Path.Combine(destinationDirectory, FolderName);
        foreach (var file in Directory.EnumerateFiles(runtimePath, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(runtimePath, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }
    }
}
