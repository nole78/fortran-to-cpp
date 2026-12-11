using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit has its own class with the same name
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;

namespace Fortran2Cpp.Tests.Verification;

/// <summary>
/// E2E tests for the Verifier: real compilers, real programs and real comparison.
/// </summary>
[Trait("Category", "E2E")]
public sealed class VerifierTests : IDisposable
{
    // Reads an integer and prints twice its value. Without input it prints 0.
    private const string DoubleFortran = """
        program dvostruko
          implicit none
          integer :: n, status
          n = 0
          read (*, *, iostat=status) n
          print *, 2 * n
        end program dvostruko
        """;

    private const string DoubleCpp = """
        #include <iostream>
        int main()
        {
            int n = 0;
            std::cin >> n;
            std::cout << 2 * n << '\n';
            return 0;
        }
        """;

    // The same, but computes wrongly only for n = 3
    private const string WrongForThreeCpp = """
        #include <iostream>
        int main()
        {
            int n = 0;
            std::cin >> n;
            std::cout << (n == 3 ? 7 : 2 * n) << '\n';
            return 0;
        }
        """;

    // The same, but for n = 1 it never finishes
    private const string LoopsForOneCpp = """
        #include <iostream>
        int main()
        {
            int n = 0;
            std::cin >> n;
            volatile bool loop = n == 1;
            while (loop) {}
            std::cout << 2 * n << '\n';
            return 0;
        }
        """;

    private const string LoopsForeverFortran = """
        program petlja
          implicit none
          integer, volatile :: i
          i = 0
          do
            i = 0
          end do
        end program petlja
        """;

    private const string InvalidFortran = """
        program bad
          implicit none
          x = 1
        end program bad
        """;

    private const string InvalidCpp = """
        int main() { return missing; }
        """;

    private static readonly TimeSpan EnoughTime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ShortTime = TimeSpan.FromSeconds(2);
    private static readonly string RepoRoot = FindRepoRoot();

    // A space in the name: paths with spaces must work
    private readonly string _workDir =
        Directory.CreateTempSubdirectory("f2c verifier ").FullName;

    private readonly DiagnosticBag _diagnostics = new();

    private string OutputDirectory => Path.Combine(_workDir, "build");

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    // Fixtures/demo-runtime (tests from issue #13)

    [Fact]
    public async Task VerifyMigration_DemoWithCorrectCpp_ShouldMatchEveryInput()
    {
        // Arrange
        var inputs = DemoInputs();

        // Act
        var results = await CreateVerifier().VerifyMigration(DemoFile("main.f90"), DemoFile("main.cpp"), inputs);

        // Assert
        results.Select(r => r.Result).ShouldBe([VerificationResult.Match, VerificationResult.Match]);
        results.Select(r => r.InputFileName).ShouldBe(["01_tipican.txt", "02_los_n.txt"]);
        _diagnostics.ShouldBeEmpty();
    }

    [Fact]
    public async Task VerifyMigration_DemoWithBrokenCpp_ShouldReportMismatchOnlyForAffectedInput()
    {
        // Arrange: input 02 stops (stop 1) before the broken part of the program
        var broken = Path.Combine(
            RepoRoot, "tests", "Fortran2Cpp.Tests", "Verification", "Fixtures", "broken_main.cpp");

        // Act
        var results = await CreateVerifier().VerifyMigration(DemoFile("main.f90"), broken, DemoInputs());

        // Assert
        results.Select(r => r.Result).ShouldBe([VerificationResult.Mismatch, VerificationResult.Match]);
        results[0].ComparisonResult.ShouldNotBeNull().TokenDifference.ShouldNotBeNull();
        ShouldContainSingleError(DiagnosticCodes.OutputMismatch);
    }

    // One result per input

    [Fact]
    public async Task VerifyMigration_NoInputs_ShouldRunOnceWithEmptyStdin()
    {
        // Arrange: decisions.md, samples #6
        var fortran = WriteFile("dvostruko.f90", DoubleFortran);
        var cpp = WriteFile("dvostruko.cpp", DoubleCpp);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortran, cpp, []);

        // Assert
        var result = results.ShouldHaveSingleItem();
        result.Result.ShouldBe(VerificationResult.Match);
        result.InputFileName.ShouldBeNull();
    }

    [Fact]
    public async Task VerifyMigration_OneInputDiffers_ShouldContinueAndKeepInputOrder()
    {
        // Arrange
        var fortran = WriteFile("dvostruko.f90", DoubleFortran);
        var cpp = WriteFile("dvostruko.cpp", WrongForThreeCpp);
        List<string> inputs = [Input("01.txt", "2"), Input("02.txt", "3"), Input("03.txt", "4")];

        // Act
        var results = await CreateVerifier().VerifyMigration(fortran, cpp, inputs);

        // Assert
        results.Select(r => (r.InputFileName, r.Result)).ShouldBe(
        [
            ("01.txt", VerificationResult.Match),
            ("02.txt", VerificationResult.Mismatch),
            ("03.txt", VerificationResult.Match),
        ]);
    }

    // Mismatch

    [Fact]
    public async Task VerifyMigration_DifferentOutput_ShouldReportFirstDifference()
    {
        // Arrange
        var fortran = WriteFile("dvostruko.f90", DoubleFortran);
        var cpp = WriteFile("dvostruko.cpp", WrongForThreeCpp);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortran, cpp, [Input("tri.txt", "3")]);

        // Assert: the expected output is what Fortran prints
        var difference = results.ShouldHaveSingleItem().ComparisonResult.ShouldNotBeNull().TokenDifference
            .ShouldNotBeNull();
        difference.TokenIdx.ShouldBe(0);
        difference.ExpectedToken.ShouldBe("6");
        difference.ActualToken.ShouldBe("7");
    }

    [Fact]
    public async Task VerifyMigration_DifferentExitCode_ShouldReportMismatch()
    {
        // Arrange
        var fortran = WriteFile("kod.f90", "program kod\n  stop 3\nend program kod\n");
        var cpp = WriteFile("kod.cpp", """
            #include <iostream>
            int main() { std::cerr << "STOP 3\n"; return 4; }
            """);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortran, cpp, []);

        // Assert
        var result = results.ShouldHaveSingleItem();
        result.Result.ShouldBe(VerificationResult.Mismatch);
        result.ComparisonResult.ShouldNotBeNull().ExitCodeDifference.ShouldNotBeNull();
        ShouldContainSingleError(DiagnosticCodes.ExitCodeMismatch);
    }

    [Fact]
    public async Task VerifyMigration_DifferentStopMessage_ShouldReportMismatch()
    {
        // Arrange
        var fortran = WriteFile("poruka.f90", "program poruka\n  stop 'kraj'\nend program poruka\n");
        var cpp = WriteFile("poruka.cpp", """
            #include "f2c/runtime.hpp"
            int main() { f2c::stop("greska"); }
            """);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortran, cpp, []);

        // Assert
        var result = results.ShouldHaveSingleItem();
        result.Result.ShouldBe(VerificationResult.Mismatch);
        result.ComparisonResult.ShouldNotBeNull().StopMessageDifference.ShouldNotBeNull();
    }

    // BuildFailed

    [Theory]
    [InlineData(InvalidFortran, DoubleCpp, DiagnosticCodes.FortranCompileFailed)]
    [InlineData(DoubleFortran, InvalidCpp, DiagnosticCodes.CppCompileFailed)]
    public async Task VerifyMigration_OneSideDoesNotCompile_ShouldReportBuildFailedForEveryInput(
        string fortranCode, string cppCode, string diagnosticCode)
    {
        // Arrange
        var fortran = WriteFile("program.f90", fortranCode);
        var cpp = WriteFile("program.cpp", cppCode);
        List<string> inputs = [Input("01.txt", "1"), Input("02.txt", "2")];

        // Act
        var results = await CreateVerifier().VerifyMigration(fortran, cpp, inputs);

        // Assert
        results.Select(r => (r.InputFileName, r.Result)).ShouldBe(
        [
            ("01.txt", VerificationResult.BuildFailed),
            ("02.txt", VerificationResult.BuildFailed),
        ]);
        results.ShouldAllBe(r => r.ComparisonResult == null);
        ShouldContainSingleError(diagnosticCode);
    }

    [Fact]
    public async Task VerifyMigration_BuildFailsWithoutInputs_ShouldReportSingleBuildFailed()
    {
        // Arrange
        var fortran = WriteFile("program.f90", DoubleFortran);
        var cpp = WriteFile("program.cpp", InvalidCpp);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortran, cpp, []);

        // Assert
        var result = results.ShouldHaveSingleItem();
        result.Result.ShouldBe(VerificationResult.BuildFailed);
        result.InputFileName.ShouldBeNull();
    }

    [Fact]
    public async Task VerifyMigration_NeitherSideCompiles_ShouldAddBothCompileErrors()
    {
        // Arrange
        var fortran = WriteFile("program.f90", InvalidFortran);
        var cpp = WriteFile("program.cpp", InvalidCpp);

        // Act
        await CreateVerifier().VerifyMigration(fortran, cpp, []);

        // Assert
        _diagnostics.Select(d => d.Code).ShouldBe(
            [DiagnosticCodes.FortranCompileFailed, DiagnosticCodes.CppCompileFailed]);
    }

    [Fact]
    public async Task VerifyMigration_OutputDirectoryCannotBeCreated_ShouldReportBuildFailed()
    {
        // Arrange: a file already exists where the output folder should be
        var fortran = WriteFile("program.f90", DoubleFortran);
        var cpp = WriteFile("program.cpp", DoubleCpp);
        WriteFile("build", "");

        // Act
        var results = await CreateVerifier().VerifyMigration(fortran, cpp, []);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.BuildFailed);
        _diagnostics.ShouldContain(d => d.Code == DiagnosticCodes.OutputDirectoryFailed);
    }

    // Timeout

    [Fact]
    public async Task VerifyMigration_CppTimesOutForOneInput_ShouldReportTimeoutAndContinue()
    {
        // Arrange
        var fortran = WriteFile("dvostruko.f90", DoubleFortran);
        var cpp = WriteFile("dvostruko.cpp", LoopsForOneCpp);
        List<string> inputs = [Input("01.txt", "1"), Input("02.txt", "2")];

        // Act
        var results = await CreateVerifier(ShortTime).VerifyMigration(fortran, cpp, inputs);

        // Assert
        results.Select(r => r.Result).ShouldBe([VerificationResult.Timeout, VerificationResult.Match]);
        results[0].ComparisonResult.ShouldBeNull();
        ShouldContainSingleError(DiagnosticCodes.Timeout);
    }

    [Fact]
    public async Task VerifyMigration_FortranTimesOut_ShouldReportTimeout()
    {
        // Arrange
        var fortran = WriteFile("petlja.f90", LoopsForeverFortran);
        var cpp = WriteFile("petlja.cpp", "int main() { return 0; }\n");

        // Act
        var results = await CreateVerifier(ShortTime).VerifyMigration(fortran, cpp, []);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Timeout);
    }

    // The program cannot be started

    [Fact]
    public async Task VerifyMigration_MissingInputFile_ShouldReportRunFailedAndContinue()
    {
        // Arrange
        var fortran = WriteFile("dvostruko.f90", DoubleFortran);
        var cpp = WriteFile("dvostruko.cpp", DoubleCpp);
        List<string> inputs = [Path.Combine(_workDir, "nema_me.txt"), Input("02.txt", "2")];

        // Act
        var results = await CreateVerifier().VerifyMigration(fortran, cpp, inputs);

        // Assert
        results.Select(r => (r.InputFileName, r.Result)).ShouldBe(
        [
            ("nema_me.txt", VerificationResult.RunFailed),
            ("02.txt", VerificationResult.Match),
        ]);
        _diagnostics.ShouldContain(d => d.Code == DiagnosticCodes.InputFileFailed);
    }

    // Output folders

    [Theory]
    [InlineData("01_hello.f90", "01_hello")]
    [InlineData("14_zbir/main.f90", "14_zbir")]
    public async Task VerifyMigration_Sample_ShouldBuildIntoFolderNamedAfterSample(
        string relativeSamplePath, string sampleName)
    {
        // Arrange
        var fortran = WriteFile(relativeSamplePath, DoubleFortran);
        var cpp = WriteFile("dvostruko.cpp", DoubleCpp);

        // Act
        await CreateVerifier().VerifyMigration(fortran, cpp, []);

        // Assert
        File.Exists(ExecutablePath(sampleName, "fortran")).ShouldBeTrue();
        File.Exists(ExecutablePath(sampleName, "cpp")).ShouldBeTrue();
    }

    [Theory]
    [InlineData("01_hello.f90", "01_hello", true)]
    [InlineData("14_zbir/main.f90", "14_zbir", true)]
    [InlineData("01_hello.f90", "01_hello", false)]
    [InlineData("14_zbir/main.f90", "14_zbir", false)]
    public async Task VerifyMigration_Sample_ShouldReportSampleNameInEveryResult(
        string relativeSamplePath, string sampleName, bool buildSucceeds)
    {
        // Arrange
        var fortran = WriteFile(relativeSamplePath, DoubleFortran);
        var cpp = WriteFile("dvostruko.cpp", buildSucceeds ? DoubleCpp : InvalidCpp);
        List<string> inputs = [Input("01.txt", "1"), Input("02.txt", "2")];

        // Act
        var results = await CreateVerifier().VerifyMigration(fortran, cpp, inputs);

        // Assert
        results.Select(r => r.SampleName).ShouldBe([sampleName, sampleName]);
    }

    [Fact]
    public async Task VerifyMigration_TwoSamplesNamedMain_ShouldKeepSeparateExecutables()
    {
        // Arrange
        var first = WriteFile("first/main.f90", DoubleFortran);
        var second = WriteFile("second/main.f90", DoubleFortran);
        var cpp = WriteFile("double.cpp", DoubleCpp);
        var verifier = CreateVerifier();

        // Act
        await verifier.VerifyMigration(first, cpp, []);
        await verifier.VerifyMigration(second, cpp, []);

        // Assert
        File.Exists(ExecutablePath("first", "fortran")).ShouldBeTrue();
        File.Exists(ExecutablePath("second", "fortran")).ShouldBeTrue();
    }

    private Verifier CreateVerifier(TimeSpan? timeout = null) =>
        new(_diagnostics, timeout ?? EnoughTime, Path.Combine(RepoRoot, "runtime"), OutputDirectory);

    private string WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(_workDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string Input(string name, string content) => WriteFile(Path.Combine("inputs", name), content + "\n");

    private string ExecutablePath(string sampleName, string program) =>
        Path.Combine(OutputDirectory, sampleName, OperatingSystem.IsWindows() ? program + ".exe" : program);

    private void ShouldContainSingleError(string code)
    {
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(code);
        diagnostic.Severity.ShouldBe(Severity.Error);
    }

    private static string DemoFile(string name) => Path.Combine(RepoRoot, "tests", "Fortran2Cpp.Tests", "Verification", "Fixtures", "demo-runtime", name);

    private static List<string> DemoInputs() =>
        Directory.GetFiles(Path.Combine(RepoRoot, "tests", "Fortran2Cpp.Tests", "Verification", "Fixtures", "demo-runtime", "inputs"), "*.txt")
            .Order(StringComparer.Ordinal)
            .ToList();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "runtime", "f2c", "runtime.hpp")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("runtime/f2c not found");
    }
}
