using Fortran2Cpp.Cli;
using Fortran2Cpp.Cli.Helpers;
using Shouldly;

namespace Fortran2Cpp.Tests.Cli;

/// <summary>
/// Runtime pored izvršnog fajla alata (<c>docs/odluke.md</c>, CLI #4): build kopira <c>runtime/f2c</c> u
/// <c>f2c/</c> pored alata, a <c>convert -o</c> ga kopira u <c>&lt;folder&gt;/f2c/</c>, jer generisani kod
/// ima <c>#include "f2c/runtime.hpp"</c>.
/// </summary>
public sealed class RuntimeLibraryTests : IDisposable
{
    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c runtime ").FullName;

    private static string RepoRuntime => Path.Combine(CliTestHelpers.RepoRoot, "runtime", "f2c");

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    [Fact]
    public void Locate_AfterBuild_ShouldFindEveryRuntimeHeaderNextToTool()
    {
        // Act
        var path = RuntimeLibrary.Locate();

        // Assert
        path.ShouldNotBeNull();
        RelativeFiles(path).ShouldBe(RelativeFiles(RepoRuntime));
    }

    [Fact]
    public void Locate_ShouldNotDependOnCurrentDirectory()
    {
        // Act
        var path = RuntimeLibrary.Locate();

        // Assert: traži se u odnosu na alat, ne na folder iz kog je pokrenut
        path.ShouldNotBeNull();
        path.ShouldStartWith(AppContext.BaseDirectory);
    }

    [Fact]
    public void CopyTo_ShouldCopyEveryHeaderIntoF2cSubfolder()
    {
        // Act
        RuntimeLibrary.CopyTo(RepoRuntime, _workDir);

        // Assert
        var copied = Path.Combine(_workDir, "f2c");
        RelativeFiles(copied).ShouldBe(RelativeFiles(RepoRuntime));
        foreach (var file in RelativeFiles(RepoRuntime))
            File.ReadAllText(Path.Combine(copied, file)).ShouldBe(File.ReadAllText(Path.Combine(RepoRuntime, file)));
    }

    [Fact]
    public void CopyTo_ExistingRuntime_ShouldOverwriteFiles()
    {
        // Arrange: stari prevod u istom folderu
        var stale = Path.Combine(_workDir, "f2c", "runtime.hpp");
        Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
        File.WriteAllText(stale, "// stara verzija");

        // Act
        RuntimeLibrary.CopyTo(RepoRuntime, _workDir);

        // Assert
        File.ReadAllText(stale).ShouldBe(File.ReadAllText(Path.Combine(RepoRuntime, "runtime.hpp")));
    }

    private static string[] RelativeFiles(string directory) =>
        Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(directory, f))
            .Order(StringComparer.Ordinal)
            .ToArray();
}
