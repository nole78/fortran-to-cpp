using Fortran2Cpp.Cli.Helpers;
using Shouldly;

namespace Fortran2Cpp.Tests.Cli.Helpers;

/// <summary>
/// The runtime next to the tool's executable (<c>docs/decisions.md</c>, CLI #4): the build copies <c>runtime/f2c</c> to
/// <c>f2c/</c> next to the tool, and <c>convert -o</c> copies it to <c>&lt;folder&gt;/f2c/</c>, because the generated code
/// has <c>#include "f2c/runtime.hpp"</c>.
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

        // Assert: it is looked up relative to the tool, not to the folder it was started from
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
        // Arrange: an old translation in the same folder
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
