using Shouldly;
using static Fortran2Cpp.Tests.Cli.CliTestHelpers;

namespace Fortran2Cpp.Tests.Cli.Commands;

/// <summary>
/// Kolekcija bez paralelizma: <see cref="VerifyCommandTests"/> menja <c>PATH</c> procesa da bi proverio poruku
/// kad fale kompajleri, i gleda šta se pojavilo u sistemskom privremenom folderu. Ni jedno ni drugo ne sme da
/// se desi dok drugi testovi pokreću gfortran ili g++.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessPathCollection
{
    public const string Name = "Menja PATH procesa";
}

/// <summary>
/// <c>verify &lt;fortran&gt; &lt;cpp&gt; [--inputs &lt;folder&gt;] [--timeout &lt;ms&gt;]</c>
/// (#39, <c>docs/odluke.md</c> CLI #1, #5–#9): ne prevodi, nego pokreće Verifier nad zadatim parom i ispisuje
/// izveštaj (<c>ConsoleReporter</c>). Ulazi: <c>--inputs</c>, pa <c>inputs/</c> foldera uzorka, pa jedno pokretanje
/// sa praznim stdin-om. Izvršni fajlovi idu u privremeni folder, a runtime je <c>f2c/</c> pored alata.
/// Prevod za uzorke prave testovi preko <c>Transpiler</c>-a, i upisuju ga u folder bez <c>f2c/</c>.
/// Testovi sa kompajlerima su označeni kao E2E.
/// </summary>
[Collection(ProcessPathCollection.Name)]
public sealed class VerifyCommandTests : IDisposable
{
    // Format reda ConsoleReporter-a: "[Match] ime | input: ulaz.txt"
    private const string MatchMarker = "[Match]";

    // Čita ceo broj i ispisuje ga
    private const string EchoFortran = """
        program eho
          implicit none
          integer :: n
          read *, n
          print *, n
        end program eho
        """;

    // Za ulaz 1 se vrti zauvek (Timeout), a inače ispisuje n + 1 (Mismatch)
    private const string LoopOrWrongCpp = """
        #include <iostream>
        int main()
        {
            int n = 0;
            std::cin >> n;
            volatile bool forever = true;
            if (n == 1)
                while (forever) { }
            std::cout << n + 1 << std::endl;
            return 0;
        }
        """;

    private const string EndlessCpp = """
        int main()
        {
            volatile bool forever = true;
            while (forever) { }
            return 0;
        }
        """;

    private const string EmptyCpp = "int main() { return 0; }\n";

    private const string BrokenSyntaxCpp = "int main( {\n";

    // Razmak u imenu: putanje sa razmacima moraju da rade
    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c verify ").FullName;

    // Posle neuspeha verify namerno ostavlja privremeni folder (CLI #7); test ga briše posle sebe
    private readonly HashSet<string> _tempBefore = TempDirectories();

    public void Dispose()
    {
        Directory.Delete(_workDir, recursive: true);
        foreach (var directory in TempDirectories().Except(_tempBefore))
            Directory.Delete(directory, recursive: true);
    }

    // Uspeh (kod 0)

    [Theory]
    [Trait("Category", "E2E")]
    [MemberData(nameof(FreeFormSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Verify_FreeFormSampleWithItsTranslation_ShouldReturnSuccessAndReportMatch(string sample)
    {
        // Arrange
        var cpp = Translate(sample);

        // Act
        var result = await Run("verify", Sample(sample), cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.ShouldContain(MatchMarker);
    }

    // #52: projekat iz convert -o se proverava komandom verify, za ceo korpus

    [Theory]
    [Trait("Category", "E2E")]
    [MemberData(nameof(FreeFormSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Verify_ConvertOutputForFreeFormSample_ShouldReturnSuccessForEveryInput(string sample)
    {
        // Arrange: kriterijum prihvatanja #52, prevod iz convert -o, uzorci sa inputs/ sa svim ulazima
        var project = Path.Combine(_workDir, "projekat");
        var convert = await Run("convert", Sample(sample), "-o", project, "--no-verify");
        convert.ExitCode.ShouldBe(ExpectedExitCode.Success, convert.AllOutput);
        var cpp = Path.Combine(project, Path.GetFileNameWithoutExtension(sample) + ".cpp");

        // Act
        var result = await Run("verify", Sample(sample), cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.CountOf(MatchMarker).ShouldBe(ExpectedRunCount(sample));
    }

    [Theory]
    [Trait("Category", "E2E")]
    [InlineData("01_hello.f90", "pozdrav.f90")]
    [InlineData("14_zbir", "zbir van repoa")]
    public async Task Verify_ConvertOutputForSampleOutsideRepo_ShouldReturnSuccessForEveryInput(string sample, string newName)
    {
        // Arrange: kriterijum prihvatanja #52, proizvoljan .f90 fajl (ili folder uzorka) van repoa
        var fortran = CopySample(sample, Path.Combine(_workDir, "van repoa"), newName);
        var project = Path.Combine(_workDir, "projekat");
        var convert = await Run("convert", fortran, "-o", project, "--no-verify");
        convert.ExitCode.ShouldBe(ExpectedExitCode.Success, convert.AllOutput);
        var cpp = Path.Combine(project, Path.GetFileNameWithoutExtension(newName) + ".cpp");

        // Act
        var result = await Run("verify", fortran, cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.CountOf(MatchMarker).ShouldBe(ExpectedRunCount(sample));
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_FilesOutsideRepo_ShouldReturnSuccessAndUseSampleName()
    {
        // Arrange: kriterijum prihvatanja #39, proizvoljan .f90 fajl van repoa
        var fortran = CopySample("01_hello.f90", Path.Combine(_workDir, "van repoa"), "pozdrav.f90");
        var cpp = Translate("01_hello.f90");

        // Act
        var result = await Run("verify", fortran, cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.ShouldContain("pozdrav");
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_CppWithoutRuntimeNextToIt_ShouldCompileWithRuntimeFromTool()
    {
        // Arrange: CLI #7, prevod ima #include "f2c/runtime.hpp", a pored njega nema f2c/
        var cpp = Translate("02_aritmetika.f90");
        File.Exists(Path.Combine(Path.GetDirectoryName(cpp)!, "f2c", "runtime.hpp")).ShouldBeFalse();

        // Act
        var result = await Run("verify", Sample("02_aritmetika.f90"), cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_UnsupportedFortranWithHandWrittenCpp_ShouldCompareWithoutTranslating()
    {
        // Arrange: CLI #9, verify ne prevodi; goto.f90 se ne može prevesti (convert vraća 2), ali se može proveriti.
        // Program samo dodeljuje vrednost i skače, pa nema izlaz i vraća 0, kao i prazan main().
        var cpp = WriteFile("goto.cpp", EmptyCpp);

        // Act
        var result = await Run("verify", Negative("goto.f90"), cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.ShouldNotContain("F2C3001");
    }

    // Izbor ulaza (CLI #5)

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_SampleFolderWithInputs_ShouldReportEveryInput()
    {
        // Arrange
        var cpp = Translate("15_pravougaonik");

        // Act
        var result = await Run("verify", Sample("15_pravougaonik"), cpp);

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
        // Arrange
        var cpp = Translate("01_hello.f90");

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.CountOf(MatchMarker).ShouldBe(1);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_MainFileInsteadOfFolder_ShouldNotUseSampleInputs()
    {
        // Arrange: ulaz je fajl, ne folder uzorka, pa se inputs/ ne traži (jedno pokretanje, prazan stdin)
        var cpp = Translate("15_pravougaonik");

        // Act
        var result = await Run("verify", Sample("15_pravougaonik/main.f90"), cpp);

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
        var fortran = CopySample("15_pravougaonik/main.f90", _workDir, "pravougaonik.f90");
        var cpp = Translate("15_pravougaonik");

        // Act
        var result = await Run("verify", fortran, cpp, "--inputs", Sample("15_pravougaonik/inputs"));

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
        var cpp = Translate("15_pravougaonik");
        var inputs = Path.Combine(_workDir, "moji ulazi");
        Directory.CreateDirectory(inputs);
        File.WriteAllText(Path.Combine(inputs, "kvadrat.txt"), "3.0 3.0\n");

        // Act
        var result = await Run("verify", Sample("15_pravougaonik"), cpp, "--inputs", inputs);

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
        var cpp = Translate("01_hello.f90");
        var inputs = Path.Combine(_workDir, "prazno");
        Directory.CreateDirectory(inputs);

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp, "--inputs", inputs);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.CountOf(MatchMarker).ShouldBe(1);
    }

    // Neuspeh verifikacije (kodovi 3, 4, 5)

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_BrokenCpp_ShouldReturnVerificationFailed()
    {
        // Arrange: Fixtures/demo-runtime je folder uzorka (main.f90 + inputs/); pokvaren prevod daje Mismatch za
        // ulaz 01, a ulaz 02 staje (stop 1) pre pokvarenog dela (VerifierTests)
        var broken = Path.Combine(RepoRoot, "tests", "Fortran2Cpp.Tests", "Verification", "Fixtures", "broken_main.cpp");

        // Act
        var result = await Run("verify", Path.Combine(RepoRoot, "tests", "Fortran2Cpp.Tests", "Verification", "Fixtures", "demo-runtime"), broken);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.VerificationFailed, result.AllOutput);
        result.AllOutput.ShouldContain("[Mismatch]");
        result.AllOutput.ShouldContain(MatchMarker);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_CppThatDoesNotCompile_ShouldReturnBuildFailed()
    {
        // Arrange
        var cpp = WriteFile("pokvaren.cpp", BrokenSyntaxCpp);

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.BuildFailed, result.AllOutput);
        result.AllOutput.ShouldContain("[BuildFailed]");
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_CppThatNeverEnds_ShouldReturnTimeout()
    {
        // Arrange
        var cpp = WriteFile("beskonacno.cpp", EndlessCpp);

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp, "--timeout", "1000");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Timeout, result.AllOutput);
        result.AllOutput.ShouldContain("[Timeout]");
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_DifferentResultsPerInput_ShouldReturnHighestCode()
    {
        // Arrange: CLI #1, ulaz "1" daje Timeout (5), a ulaz "2" Mismatch (3)
        var fortran = WriteFile("eho.f90", EchoFortran);
        var cpp = WriteFile("eho.cpp", LoopOrWrongCpp);
        var inputs = Path.Combine(_workDir, "ulazi");
        Directory.CreateDirectory(inputs);
        File.WriteAllText(Path.Combine(inputs, "a_petlja.txt"), "1\n");
        File.WriteAllText(Path.Combine(inputs, "b_pogresno.txt"), "2\n");

        // Act
        var result = await Run("verify", fortran, cpp, "--inputs", inputs, "--timeout", "1000");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Timeout, result.AllOutput);
        result.AllOutput.ShouldContain("[Timeout]");
        result.AllOutput.ShouldContain("[Mismatch]");
    }

    // Privremeni folder (CLI #7)

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_Success_ShouldNotWriteNextToInputs()
    {
        // Arrange
        var sample = CopySample("14_zbir", Path.Combine(_workDir, "uzorak"));
        var cpp = Translate("14_zbir");
        var sampleBefore = Entries(sample);
        var cppFolderBefore = Entries(Path.GetDirectoryName(cpp)!);

        // Act
        var result = await Run("verify", sample, cpp);

        // Assert: izvršni fajlovi idu u privremeni folder, ne pored Fortran ni pored C++ fajla
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        Entries(sample).ShouldBe(sampleBefore);
        Entries(Path.GetDirectoryName(cpp)!).ShouldBe(cppFolderBefore);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_Success_ShouldDeleteTemporaryFolder()
    {
        // Arrange: kolekcija bez paralelizma, pa novi folder u sistemskom temp-u može da napravi samo verify
        var cpp = Translate("01_hello.f90");
        var before = TempDirectories();

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        TempDirectories().Except(before).ShouldBeEmpty();
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_Failure_ShouldKeepTemporaryFolderAndPrintItsPath()
    {
        // Arrange
        var cpp = WriteFile("pokvaren.cpp", BrokenSyntaxCpp);
        var before = TempDirectories();

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp);

        // Assert
        var created = TempDirectories().Except(before).ToArray();
        try
        {
            result.ExitCode.ShouldBe(ExpectedExitCode.BuildFailed, result.AllOutput);
            var kept = created.ShouldHaveSingleItem();
            result.Stderr.ShouldContain(kept);
        }
        finally
        {
            foreach (var directory in created)
                Directory.Delete(directory, recursive: true);
        }
    }

    // Loša upotreba (kod 1)

    [Fact]
    public async Task Verify_FortranDoesNotExist_ShouldReturnIncorrectUse()
    {
        // Arrange
        var cpp = WriteFile("prazan.cpp", EmptyCpp);

        // Act
        var result = await Run("verify", Path.Combine(_workDir, "nema.f90"), cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldNotBeNullOrWhiteSpace();
        result.ShouldNotContainStackTrace();
    }

    [Fact]
    public async Task Verify_CppDoesNotExist_ShouldReturnIncorrectUseAndNameThePath()
    {
        // Arrange
        var cpp = Path.Combine(_workDir, "nema.cpp");

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldContain(cpp);
        result.ShouldNotContainStackTrace();
    }

    [Theory]
    [InlineData("prevod.txt")]
    [InlineData("prevod.hpp")]
    [InlineData("prevod")]
    public async Task Verify_CppWithUnsupportedExtension_ShouldReturnIncorrectUse(string fileName)
    {
        // Arrange: CLI #9, C++ fajl mora da ima ekstenziju .cpp, .cc ili .cxx
        var cpp = WriteFile(fileName, EmptyCpp);

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldNotBeNullOrWhiteSpace();
        result.AllOutput.ShouldNotContain(MatchMarker);
        result.ShouldNotContainStackTrace();
    }

    [Fact]
    public async Task Verify_CppArgumentMissing_ShouldReturnIncorrectUse()
    {
        // Act: CLI #9, oba argumenta su obavezna
        var result = await Run("verify", Sample("01_hello.f90"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
    }

    [Fact]
    public async Task Verify_NoArguments_ShouldReturnIncorrectUse()
    {
        // Act
        var result = await Run("verify");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
    }

    [Fact]
    public async Task Verify_InputsFolderDoesNotExist_ShouldReturnIncorrectUse()
    {
        // Arrange
        var cpp = WriteFile("prazan.cpp", EmptyCpp);

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp, "--inputs", Path.Combine(_workDir, "nema"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldNotBeNullOrWhiteSpace();
        result.ShouldNotContainStackTrace();
    }

    [Theory]
    [InlineData("999")]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task Verify_TimeoutBelowOneSecond_ShouldReturnIncorrectUse(string milliseconds)
    {
        // Arrange: CLI #8, najmanje 1 000 ms
        var cpp = WriteFile("prazan.cpp", EmptyCpp);

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp, "--timeout", milliseconds);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.AllOutput.ShouldNotContain(MatchMarker);
    }

    [Fact]
    public async Task Verify_OutputOption_ShouldReturnIncorrectUse()
    {
        // Arrange: verify nema -o (CLI #7)
        var cpp = WriteFile("prazan.cpp", EmptyCpp);
        var output = Path.Combine(_workDir, "out");

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp, "-o", output);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        Directory.Exists(output).ShouldBeFalse();
    }

    [Theory]
    [InlineData("--ai-names")]
    [InlineData("--no-verify")]
    public async Task Verify_ConvertOnlyOption_ShouldReturnIncorrectUse(string option)
    {
        // Arrange: verify nikad ne ide kroz model (AI predlozi imena #7), a --no-verify postoji samo u convert-u
        var cpp = WriteFile("prazan.cpp", EmptyCpp);

        // Act
        var result = await Run("verify", Sample("01_hello.f90"), cpp, option);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.AllOutput.ShouldNotContain(MatchMarker);
    }

    [Fact]
    public async Task Verify_CompilersNotOnPath_ShouldReturnIncorrectUseAndNameMissingTool()
    {
        // Arrange: PATH bez gfortrana i g++ (CLI #6)
        var cpp = WriteFile("prazan.cpp", EmptyCpp);
        var originalPath = Environment.GetEnvironmentVariable("PATH");
        var emptyDir = Path.Combine(_workDir, "prazan path");
        Directory.CreateDirectory(emptyDir);
        Environment.SetEnvironmentVariable("PATH", emptyDir);

        CliRunResult result;
        try
        {
            // Act
            result = await Run("verify", Sample("01_hello.f90"), cpp);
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

    // Prevod uzorka onako kako bi ga dao convert, u folder bez f2c/
    private string Translate(string sample)
    {
        var path = Sample(sample);
        var source = Directory.Exists(path) ? Path.Combine(path, "main.f90") : path;
        var cpp = Fortran2Cpp.Core.Transpiler.Run(source).Cpp.ShouldNotBeNull();
        return WriteFile(Path.Combine("prevod", Path.GetFileNameWithoutExtension(sample) + ".cpp"), cpp);
    }

    private string WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(_workDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static string[] Entries(string directory) =>
        Directory.GetFileSystemEntries(directory, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static HashSet<string> TempDirectories() =>
        Directory.GetDirectories(Path.GetTempPath()).Select(Path.TrimEndingDirectorySeparator).ToHashSet();
}
