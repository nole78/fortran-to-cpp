using Fortran2Cpp.Cli.Helpers;
using Shouldly;

namespace Fortran2Cpp.Tests.Cli.Helpers;

/// <summary>
/// The tool's input (<c>docs/decisions.md</c>, CLI #3 and #5): a path to a <c>.f90</c> file or to a sample folder with
/// <c>main.f90</c>. The sample name is the file name without the extension, and for <c>main.f90</c> the folder name (Verification #9).
/// </summary>
public sealed class SampleSourceTests : IDisposable
{
    // A space in the name: paths with spaces must work
    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c sample source ").FullName;

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    [Fact]
    public void Resolve_F90File_ShouldUseFileNameWithoutExtension()
    {
        // Arrange
        var path = WriteFile("hello.f90");

        // Act
        var source = SampleSource.Resolve(path, new StringWriter());

        // Assert
        source.ShouldNotBeNull();
        source.SourcePath.ShouldBe(path);
        source.SampleName.ShouldBe("hello");
    }

    [Fact]
    public void Resolve_MainF90File_ShouldUseFolderName()
    {
        // Arrange
        var path = WriteFile(Path.Combine("14_zbir", "main.f90"));

        // Act
        var source = SampleSource.Resolve(path, new StringWriter());

        // Assert
        source.ShouldNotBeNull();
        source.SourcePath.ShouldBe(path);
        source.SampleName.ShouldBe("14_zbir");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    public void Resolve_SampleFolder_ShouldPointToMainAndUseFolderName(string suffix)
    {
        // Arrange
        var main = WriteFile(Path.Combine("14_zbir", "main.f90"));
        var folder = Path.Combine(_workDir, "14_zbir") + suffix;

        // Act
        var source = SampleSource.Resolve(folder, new StringWriter());

        // Assert
        source.ShouldNotBeNull();
        source.SourcePath.ShouldBe(main);
        source.SampleName.ShouldBe("14_zbir");
    }

    [Fact]
    public void Resolve_RelativePath_ShouldReturnAbsoluteSourcePath()
    {
        // Arrange
        var path = WriteFile("relativan.f90");
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, path);

        // Act
        var source = SampleSource.Resolve(relative, new StringWriter());

        // Assert
        source.ShouldNotBeNull();
        Path.IsPathFullyQualified(source.SourcePath).ShouldBeTrue();
        source.SourcePath.ShouldBe(path);
    }

    [Theory]
    [InlineData("missing.f90")]        // the input does not exist
    [InlineData("empty_folder")]       // a folder without main.f90
    [InlineData("readme.txt")]         // not a .f90 file
    public void Resolve_InvalidInput_ShouldReturnNullAndWriteReason(string name)
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(_workDir, "empty_folder"));
        WriteFile("readme.txt");
        var stderr = new StringWriter();

        // Act
        var source = SampleSource.Resolve(Path.Combine(_workDir, name), stderr);

        // Assert
        source.ShouldBeNull();
        stderr.ToString().ShouldNotBeNullOrWhiteSpace();
    }

    private string WriteFile(string relativePath)
    {
        var path = Path.Combine(_workDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "program p\nend program p\n");
        return path;
    }
}
