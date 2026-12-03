using Shouldly;
using static Fortran2Cpp.Tests.Cli.CliTestHelpers;

namespace Fortran2Cpp.Tests.Cli.Commands;

/// <summary>
/// Kolekcija bez paralelizma: <see cref="VerifyCommandTests"/> menja <c>PATH</c> procesa da bi proverio poruku
/// kad fale kompajleri, a to ne sme da se desi dok drugi testovi pokreću gfortran ili g++.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessPathCollection
{
    public const string Name = "Menja PATH procesa";
}

/// <summary>
/// <c>verify &lt;fajl|folder&gt; [--inputs &lt;folder&gt;]</c> (#39, <c>docs/odluke.md</c> CLI #1, #5–#7):
/// prevodi, pokreće Verifier i ispisuje izveštaj (<c>ConsoleReporter</c>). Ulazi: <c>--inputs</c>, pa
/// <c>inputs/</c> foldera uzorka, pa jedno pokretanje sa praznim stdin-om. Radi u privremenom folderu i nema <c>-o</c>.
/// Testovi sa kompajlerima su označeni kao E2E.
/// </summary>
[Collection(ProcessPathCollection.Name)]
public sealed class VerifyCommandTests : IDisposable
{
    // Format reda ConsoleReporter-a: "[Match] ime | input: ulaz.txt"
    private const string MatchMarker = "[Match]";

    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c verify ").FullName;

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    // Uspeh (kod 0)

    [Theory]
    [Trait("Category", "E2E")]
    [MemberData(nameof(SupportedSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Verify_SupportedSample_ShouldReturnSuccessAndReportMatch(string sample)
    {
        // Act
        var result = await Run("verify", Sample(sample));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.ShouldContain(MatchMarker);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_FileOutsideRepo_ShouldReturnSuccess()
    {
        // Arrange: kriterijum prihvatanja #39, proizvoljan .f90 fajl van repoa
        var path = CopySample("01_hello.f90", Path.Combine(_workDir, "van repoa"), "pozdrav.f90");

        // Act
        var result = await Run("verify", path);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.ShouldContain("pozdrav");
    }

    // Izbor ulaza (CLI #5)

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_SampleFolderWithInputs_ShouldReportEveryInput()
    {
        // Act
        var result = await Run("verify", Sample("15_pravougaonik"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.CountOf(MatchMarker).ShouldBe(2);
        result.AllOutput.ShouldContain("01_tipican.txt");
        result.AllOutput.ShouldContain("02_kraj_ulaza.txt");
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_FileWithoutInputs_ShouldRunOnce()
    {
        // Act
        var result = await Run("verify", Sample("01_hello.f90"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.CountOf(MatchMarker).ShouldBe(1);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_MainFileInsteadOfFolder_ShouldNotUseSampleInputs()
    {
        // Act: ulaz je fajl, ne folder uzorka, pa se inputs/ ne traži (jedno pokretanje, prazan stdin)
        var result = await Run("verify", Sample("15_pravougaonik/main.f90"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.CountOf(MatchMarker).ShouldBe(1);
        result.AllOutput.ShouldNotContain("01_tipican.txt");
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_InputsOptionForFile_ShouldRunOncePerTxtFile()
    {
        // Arrange: .f90 fajl bez svog inputs/, ulazi se zadaju opcijom
        var path = CopySample("15_pravougaonik/main.f90", _workDir, "pravougaonik.f90");
        var inputs = Sample("15_pravougaonik/inputs");

        // Act
        var result = await Run("verify", path, "--inputs", inputs);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.CountOf(MatchMarker).ShouldBe(2);
        result.AllOutput.ShouldContain("01_tipican.txt");
        result.AllOutput.ShouldContain("02_kraj_ulaza.txt");
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_InputsOptionForSampleFolder_ShouldTakePrecedenceOverSampleInputs()
    {
        // Arrange
        var inputs = Path.Combine(_workDir, "moji ulazi");
        Directory.CreateDirectory(inputs);
        File.WriteAllText(Path.Combine(inputs, "kvadrat.txt"), "3.0 3.0\n");

        // Act
        var result = await Run("verify", Sample("15_pravougaonik"), "--inputs", inputs);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.CountOf(MatchMarker).ShouldBe(1);
        result.AllOutput.ShouldContain("kvadrat.txt");
        result.AllOutput.ShouldNotContain("01_tipican.txt");
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_EmptyInputsFolder_ShouldRunOnceWithEmptyStdin()
    {
        // Arrange
        var inputs = Path.Combine(_workDir, "prazno");
        Directory.CreateDirectory(inputs);

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), "--inputs", inputs);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.CountOf(MatchMarker).ShouldBe(1);
    }

    // Privremeni folder (CLI #7)

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_SampleFolder_ShouldNotWriteIntoSampleFolder()
    {
        // Arrange
        var sample = CopySample("14_zbir", _workDir);
        var before = Entries(sample);

        // Act
        var result = await Run("verify", sample);

        // Assert: prevod i izvršni fajlovi idu u privremeni folder, ne pored ulaza
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        Entries(sample).ShouldBe(before);
        Directory.GetFileSystemEntries(_workDir).ShouldBe([sample]);
    }

    // Greška prevoda (kod 2)

    [Theory]
    [Trait("Category", "E2E")]
    [MemberData(nameof(NegativeSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Verify_NegativeSample_ShouldReturnTranslationFailed(string fileName)
    {
        // Act
        var result = await Run("verify", Negative(fileName));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.TranslationFailed, result.AllOutput);
        result.AllOutput.ShouldNotContain(MatchMarker);
    }

    // Loša upotreba (kod 1)

    [Fact]
    public async Task Verify_InputDoesNotExist_ShouldReturnIncorrectUse()
    {
        // Act
        var result = await Run("verify", Path.Combine(_workDir, "nema.f90"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldNotBeNullOrWhiteSpace();
        result.ShouldNotContainStackTrace();
    }

    [Fact]
    public async Task Verify_InputsFolderDoesNotExist_ShouldReturnIncorrectUse()
    {
        // Act
        var result = await Run("verify", Sample("01_hello.f90"), "--inputs", Path.Combine(_workDir, "nema"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldNotBeNullOrWhiteSpace();
        result.ShouldNotContainStackTrace();
    }

    [Fact]
    public async Task Verify_OutputOption_ShouldReturnIncorrectUse()
    {
        // Act: verify nema -o (CLI #7)
        var result = await Run("verify", Sample("01_hello.f90"), "-o", Path.Combine(_workDir, "out"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        Directory.Exists(Path.Combine(_workDir, "out")).ShouldBeFalse();
    }

    [Fact]
    public async Task Verify_MissingInputArgument_ShouldReturnIncorrectUse()
    {
        // Act
        var result = await Run("verify");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
    }

    [Fact]
    public async Task Verify_CompilersNotOnPath_ShouldReturnIncorrectUseAndNameMissingTool()
    {
        // Arrange: PATH bez gfortrana i g++ (CLI #6)
        var originalPath = Environment.GetEnvironmentVariable("PATH");
        var emptyDir = Path.Combine(_workDir, "prazan path");
        Directory.CreateDirectory(emptyDir);
        Environment.SetEnvironmentVariable("PATH", emptyDir);

        CliRunResult result;
        try
        {
            // Act
            result = await Run("verify", Sample("01_hello.f90"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldContain("gfortran");
        result.ShouldNotContainStackTrace();
    }

    private static string[] Entries(string directory) =>
        Directory.GetFileSystemEntries(directory, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .ToArray();
}
