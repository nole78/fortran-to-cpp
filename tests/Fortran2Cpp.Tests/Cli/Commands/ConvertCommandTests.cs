using CliWrap.Buffered;
using Fortran2Cpp.Core;
using Shouldly;
using static Fortran2Cpp.Tests.Cli.CliTestHelpers;

namespace Fortran2Cpp.Tests.Cli.Commands;

/// <summary>
/// <c>convert &lt;fajl|folder&gt; [-o &lt;folder&gt;]</c> (#39, <c>docs/odluke.md</c> CLI #1–#5):
/// bez <c>-o</c> samo C++ ide na stdout, sa <c>-o</c> se piše <c>&lt;ime uzorka&gt;.cpp</c> i kopija
/// <c>f2c/</c>; dijagnostike idu na stderr, sortirane; kad prevod ne uspe ne upisuje se ništa (ugovor #8).
/// </summary>
public sealed class ConvertCommandTests : IDisposable
{
    // Razmak u imenu: putanje sa razmacima moraju da rade
    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c convert ").FullName;

    private string OutputDirectory => Path.Combine(_workDir, "out");

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    // Bez -o: stdout

    [Fact]
    public async Task Convert_FileWithoutOutput_ShouldWriteOnlyCppToStdout()
    {
        // Arrange
        var path = Sample("01_hello.f90");

        // Act
        var result = await Run("convert", path);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldBe(Fortran2Cpp.Core.Transpiler.Run(path).Cpp);
    }

    /// <summary>
    /// <code>
    /// program implicitno
    ///     i = 3
    ///     print *, i
    /// end program implicitno
    /// </code>
    /// Bez <c>implicit none</c> ime <c>i</c> dobija implicitni tip (Info F2C2003), a prevod i dalje uspeva.
    /// </summary>
    [Fact]
    public async Task Convert_DiagnosticsWithoutOutput_ShouldGoToStderrNotStdout()
    {
        // Arrange
        var path = WriteFile("implicitno.f90", "program implicitno\n    i = 3\n    print *, i\nend program implicitno\n");

        // Act
        var result = await Run("convert", path);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldBe(Fortran2Cpp.Core.Transpiler.Run(path).Cpp);
        result.Stderr.ShouldContain("F2C2003");
    }

    [Fact]
    public async Task Convert_WithoutOutput_ShouldNotCreateAnyFiles()
    {
        // Arrange
        var path = CopySample("01_hello.f90", _workDir);

        // Act
        await Run("convert", path);

        // Assert: ni .cpp ni f2c/ pored ulaza
        Directory.GetFileSystemEntries(_workDir).ShouldBe([path]);
    }

    // Sa -o: projekat u folderu

    [Theory]
    [InlineData("01_hello.f90", "01_hello.cpp")]
    [InlineData("14_zbir", "14_zbir.cpp")]
    [InlineData("14_zbir/main.f90", "14_zbir.cpp")]
    public async Task Convert_WithOutput_ShouldWriteCppNamedAfterSample(string input, string expectedCpp)
    {
        // Arrange
        var path = Sample(input);

        // Act
        var result = await Run("convert", path, "-o", OutputDirectory);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        var cpp = Path.Combine(OutputDirectory, expectedCpp);
        File.Exists(cpp).ShouldBeTrue();
        File.ReadAllText(cpp).ShouldBe(Fortran2Cpp.Core.Transpiler.Run(SampleSourcePath(path)).Cpp);
    }

    [Theory]
    [InlineData("--output")]
    [InlineData("-o")]
    public async Task Convert_WithOutput_ShouldCopyWholeRuntimeIntoF2cFolder(string option)
    {
        // Act
        var result = await Run("convert", Sample("01_hello.f90"), option, OutputDirectory);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        var repoRuntime = Path.Combine(RepoRoot, "runtime", "f2c");
        foreach (var header in Directory.GetFiles(repoRuntime))
        {
            var copied = Path.Combine(OutputDirectory, "f2c", Path.GetFileName(header));
            File.Exists(copied).ShouldBeTrue();
            File.ReadAllText(copied).ShouldBe(File.ReadAllText(header));
        }
    }

    [Fact]
    public async Task Convert_WithOutput_ShouldNotWriteCppToStdout()
    {
        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "-o", OutputDirectory);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldBeEmpty();
    }

    [Fact]
    public async Task Convert_OutputFolderDoesNotExist_ShouldCreateIt()
    {
        // Arrange
        var nested = Path.Combine(_workDir, "a", "b", "c");

        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "-o", nested);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        File.Exists(Path.Combine(nested, "01_hello.cpp")).ShouldBeTrue();
    }

    [Fact]
    public async Task Convert_FileOutsideRepo_ShouldWriteProject()
    {
        // Arrange: kriterijum prihvatanja #39, proizvoljan .f90 fajl van repoa
        var path = CopySample("01_hello.f90", Path.Combine(_workDir, "van repoa"), "pozdrav.f90");

        // Act
        var result = await Run("convert", path, "-o", OutputDirectory);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        File.Exists(Path.Combine(OutputDirectory, "pozdrav.cpp")).ShouldBeTrue();
        File.Exists(Path.Combine(OutputDirectory, "f2c", "runtime.hpp")).ShouldBeTrue();
    }

    // Greška prevoda (kod 2)

    [Theory]
    [MemberData(nameof(NegativeSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Convert_NegativeSample_ShouldReturnTranslationFailed(string fileName)
    {
        // Act
        var result = await Run("convert", Negative(fileName), "-o", OutputDirectory);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.TranslationFailed);
        result.Stdout.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(NegativeSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Convert_NegativeSample_ShouldNotCreateOutputFolder(string fileName)
    {
        // Act: ugovor #8, bez C++ koda se ne upisuje ništa, ni runtime
        await Run("convert", Negative(fileName), "-o", OutputDirectory);

        // Assert
        Directory.Exists(OutputDirectory).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(NegativeSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Convert_NegativeSample_ShouldWriteSortedDiagnosticsWithCodeFileAndLine(string fileName)
    {
        // Arrange
        var path = Negative(fileName);
        var expected = Fortran2Cpp.Core.Transpiler.Run(path).Diagnostics.Ordered().Select(d => d.ToString()).ToArray();

        // Act
        var result = await Run("convert", path);

        // Assert: Diagnostic.ToString() je "fajl:linija:kolona: severity šifra: poruka"
        expected.ShouldNotBeEmpty();
        Lines(result.Stderr).ShouldBe(expected);
    }

    // Loša upotreba (kod 1)

    [Fact]
    public async Task Convert_InputDoesNotExist_ShouldReturnIncorrectUse()
    {
        // Act
        var result = await Run("convert", Path.Combine(_workDir, "nema.f90"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldNotBeNullOrWhiteSpace();
        result.ShouldNotContainStackTrace();
    }

    [Fact]
    public async Task Convert_InputDoesNotExist_ShouldNameThePathInMessage()
    {
        // Arrange
        var path = Path.Combine(_workDir, "nema.f90");

        // Act
        var result = await Run("convert", path);

        // Assert
        result.Stderr.ShouldContain(path);
    }

    [Fact]
    public async Task Convert_FolderWithoutMain_ShouldReturnIncorrectUse()
    {
        // Arrange: samples/free-form ima .f90 fajlove, ali nema main.f90
        var folder = Path.Combine(RepoRoot, "samples", "free-form");

        // Act
        var result = await Run("convert", folder, "-o", OutputDirectory);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.ShouldNotContainStackTrace();
        Directory.Exists(OutputDirectory).ShouldBeFalse();
    }

    [Fact]
    public async Task Convert_NonFortranFile_ShouldReturnIncorrectUse()
    {
        // Arrange
        var path = WriteFile("program.txt", "program p\nend program p\n");

        // Act
        var result = await Run("convert", path);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.ShouldNotContainStackTrace();
    }

    [Fact]
    public async Task Convert_MissingInputArgument_ShouldReturnIncorrectUse()
    {
        // Act
        var result = await Run("convert");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
    }

    [Fact]
    public async Task Convert_OutputOptionWithoutValue_ShouldReturnIncorrectUse()
    {
        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "-o");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
    }

    [Fact]
    public async Task Convert_OutputCannotBeWritten_ShouldReturnIncorrectUseWithoutStackTrace()
    {
        // Arrange: na mestu izlaznog foldera je fajl, pa folder ne može da se napravi
        var blocker = WriteFile("zauzeto", "");

        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "-o", Path.Combine(blocker, "out"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldNotBeNullOrWhiteSpace();
        result.ShouldNotContainStackTrace();
    }

    // E2E: generisani projekat se kompajlira sam, samo sa kopijom runtime-a

    [Theory]
    [Trait("Category", "E2E")]
    [MemberData(nameof(SupportedSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Convert_SupportedSample_GeneratedProjectShouldCompileWithCopiedRuntime(string sample)
    {
        // Arrange
        var cppName = Path.GetFileNameWithoutExtension(sample) + ".cpp";

        // Act
        var result = await Run("convert", Sample(sample), "-o", OutputDirectory);

        // Assert: -I pokazuje samo na izlazni folder, ne na runtime/ u repou
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        var build = await CliWrap.Cli.Wrap("g++")
            .WithArguments(["-std=c++20", "-I", OutputDirectory, Path.Combine(OutputDirectory, cppName), "-o", Path.Combine(OutputDirectory, "program")])
            .WithValidation(CliWrap.CommandResultValidation.None)
            .ExecuteBufferedAsync();
        build.ExitCode.ShouldBe(0, build.StandardError);
    }

    private string WriteFile(string name, string content)
    {
        var path = Path.Combine(_workDir, name);
        File.WriteAllText(path, content);
        return path;
    }

    // Folder uzorka se prevodi preko svog main.f90
    private static string SampleSourcePath(string path) =>
        Directory.Exists(path) ? Path.Combine(path, "main.f90") : path;

    private static string[] Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
}
