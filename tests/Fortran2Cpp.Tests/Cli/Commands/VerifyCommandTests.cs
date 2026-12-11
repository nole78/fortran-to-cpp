using Shouldly;
using static Fortran2Cpp.Tests.Cli.CliTestHelpers;

namespace Fortran2Cpp.Tests.Cli.Commands;

/// <summary>
/// A collection without parallelism: <see cref="VerifyCommandTests"/> changes the process <c>PATH</c> to check the message
/// when compilers are missing, and looks at what appeared in the system temporary folder. Neither may
/// happen while other tests run gfortran or g++.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessPathCollection
{
    public const string Name = "Menja PATH procesa";
}

/// <summary>
/// <c>verify &lt;fortran&gt; &lt;cpp&gt; [--inputs &lt;folder&gt;] [--timeout &lt;ms&gt;]</c>
/// (#39, <c>docs/decisions.md</c> CLI #1, #5–#9): does not translate, but runs the Verifier on the given pair and prints
/// the report (<c>ConsoleReporter</c>). Inputs: <c>--inputs</c>, then the sample's <c>inputs/</c> folder, then one run
/// with an empty stdin. Executables go to a temporary folder, and the runtime is <c>f2c/</c> next to the tool.
/// The tests produce the translation for samples through the <c>Transpiler</c>, and write it to a folder without <c>f2c/</c>.
/// Tests with compilers are marked as E2E.
/// </summary>
[Collection(ProcessPathCollection.Name)]
public sealed class VerifyCommandTests : IDisposable
{
    // ConsoleReporter line format: "[Match] name | input: input.txt"
    private const string MatchMarker = "[Match]";

    // Reads an integer and prints it
    private const string EchoFortran = """
        program eho
          implicit none
          integer :: n
          read *, n
          print *, n
        end program eho
        """;

    // For input 1 it runs forever (Timeout), otherwise it prints n + 1 (Mismatch)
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

    // A space in the name: paths with spaces must work
    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c verify ").FullName;

    // After a failure verify deliberately leaves the temporary folder (CLI #7); the test deletes it afterwards
    private readonly HashSet<string> _tempBefore = TempDirectories();

    public void Dispose()
    {
        Directory.Delete(_workDir, recursive: true);
        foreach (var directory in TempDirectories().Except(_tempBefore))
            Directory.Delete(directory, recursive: true);
    }

    // Success (code 0)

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

    // #52: a project from convert -o is checked with the verify command, for the whole corpus

    [Theory]
    [Trait("Category", "E2E")]
    [MemberData(nameof(FreeFormSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Verify_ConvertOutputForFreeFormSample_ShouldReturnSuccessForEveryInput(string sample)
    {
        // Arrange: acceptance criterion #52, a translation from convert -o, samples with inputs/ with all inputs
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
        // Arrange: acceptance criterion #52, any .f90 file (or sample folder) outside the repo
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
        // Arrange: acceptance criterion #39, any .f90 file outside the repo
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
        // Arrange: CLI #7, the translation has #include "f2c/runtime.hpp", and there is no f2c/ next to it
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
        // Arrange: CLI #9, verify does not translate; goto.f90 cannot be translated (convert returns 2), but it can be verified.
        // The program only assigns a value and jumps, so it has no output and returns 0, just like an empty main().
        var cpp = WriteFile("goto.cpp", EmptyCpp);

        // Act
        var result = await Run("verify", Negative("goto.f90"), cpp);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.AllOutput.ShouldNotContain("F2C3001");
    }

    // Choosing inputs (CLI #5)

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
        // Arrange: the input is a file, not a sample folder, so inputs/ is not looked up (one run, empty stdin)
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
        // Arrange: a .f90 file without its own inputs/, the inputs are given with the option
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

    // Verification failure (codes 3, 4, 5)

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_BrokenCpp_ShouldReturnVerificationFailed()
    {
        // Arrange: Fixtures/demo-runtime is a sample folder (main.f90 + inputs/); the broken translation gives Mismatch for
        // input 01, and input 02 stops (stop 1) before the broken part (VerifierTests)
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
        // Arrange: CLI #1, input "1" gives Timeout (5), and input "2" gives Mismatch (3)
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
        var sample = CopySample("14_zbir", Path.Combine(_workDir, "sample"));
        var cpp = Translate("14_zbir");
        var sampleBefore = Entries(sample);
        var cppFolderBefore = Entries(Path.GetDirectoryName(cpp)!);

        // Act
        var result = await Run("verify", sample, cpp);

        // Assert: executables go to a temporary folder, not next to the Fortran or the C++ file
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        Entries(sample).ShouldBe(sampleBefore);
        Entries(Path.GetDirectoryName(cpp)!).ShouldBe(cppFolderBefore);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_Success_ShouldDeleteTemporaryFolder()
    {
        // Arrange: a collection without parallelism, so only verify can create a new folder in the system temp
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

    // Bad usage (code 1)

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
        // Arrange: CLI #9, the C++ file must have the extension .cpp, .cc or .cxx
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
        // Act: CLI #9, both arguments are required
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
        // Arrange: verify has no -o (CLI #7)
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
        // Arrange: verify never goes through the model (AI name suggestions #7), and --no-verify exists only in convert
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
        // Arrange: PATH without gfortran and g++ (CLI #6)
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

    // A translation of the sample as convert would produce it, into a folder without f2c/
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
