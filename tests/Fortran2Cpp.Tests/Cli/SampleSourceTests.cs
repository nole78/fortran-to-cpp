using Fortran2Cpp.Cli;
using Fortran2Cpp.Cli.Helpers;
using Shouldly;

namespace Fortran2Cpp.Tests.Cli;

/// <summary>
/// Ulaz alata (<c>docs/odluke.md</c>, CLI #3 i #5): putanja do <c>.f90</c> fajla ili do foldera uzorka sa
/// <c>main.f90</c>. Ime uzorka je ime fajla bez ekstenzije, a za <c>main.f90</c> ime foldera (Verifikacija #9).
/// </summary>
public sealed class SampleSourceTests : IDisposable
{
    // Razmak u imenu: putanje sa razmacima moraju da rade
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
    [InlineData("nema.f90")]           // ulaz ne postoji
    [InlineData("prazan_folder")]      // folder bez main.f90
    [InlineData("readme.txt")]         // nije .f90 fajl
    public void Resolve_InvalidInput_ShouldReturnNullAndWriteReason(string name)
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(_workDir, "prazan_folder"));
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
