namespace Fortran2Cpp.Cli.Helpers;

/// <summary>
/// C++ runtime (<c>f2c/</c>) koji build kopira pored izvršnog fajla alata (odluke, CLI #4).
/// Traži se u odnosu na alat, a ne na trenutni folder, da bi alat radio i van korena repoa.
/// </summary>
public static class RuntimeLibrary
{
    /// <summary>Ime foldera i u izlazu build-a i u generisanom projektu; generisani kod ima <c>#include "f2c/runtime.hpp"</c>.</summary>
    public const string FolderName = "f2c";

    private const string MainHeader = "runtime.hpp";

    /// <summary>Putanja do <c>f2c/</c> pored alata, ili <c>null</c> ako je nema.</summary>
    public static string? Locate()
    {
        var path = Path.Combine(AppContext.BaseDirectory, FolderName);
        return Directory.Exists(path) ? path : null;
    }

    /// <summary>
    /// Folder koji SADRŽI <c>f2c/</c> (folder alata), za g++ <c>-I</c>: generisani kod ima
    /// <c>#include "f2c/runtime.hpp"</c>, pa <c>-I</c> ne sme da pokazuje na sam <c>f2c/</c>.
    /// <c>null</c> ako pored alata nema <c>f2c/runtime.hpp</c>.
    /// </summary>
    public static string? LocateIncludeDirectory()
    {
        var includeDirectory = AppContext.BaseDirectory;
        return File.Exists(Path.Combine(includeDirectory, FolderName, MainHeader)) ? includeDirectory : null;
    }

    /// <summary>Kopira ceo <c>f2c/</c> u <c>&lt;destinationDirectory&gt;/f2c/</c>, preko postojećih fajlova.</summary>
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
