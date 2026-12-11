using System.Diagnostics;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification;
using Fortran2Cpp.Verification.Running;
using Shouldly;

namespace Fortran2Cpp.Tests.Verification;

/// <summary>
/// Tests for ProgramRunner. The programs that are run are built with real compilers,
/// so the tests need g++ and gfortran.
/// </summary>
[Trait("Category", "E2E")]
public sealed class ProgramRunnerTests : IDisposable
{
    private const string EchoStdin = """
        #include <iostream>
        #include <string>
        int main()
        {
            std::string line;
            while (std::getline(std::cin, line))
                std::cout << line << '\n';
            return 0;
        }
        """;

    private const string DoNothing = """
        int main() { return 0; }
        """;

    private const string LoopForever = """
        int main()
        {
            volatile bool running = true;
            while (running) {}
            return 0;
        }
        """;

    private static readonly TimeSpan EnoughTime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ShortTime = TimeSpan.FromSeconds(1);
    private static readonly string RepoRoot = FindRepoRoot();

    private readonly string _workDir =
        Directory.CreateTempSubdirectory("f2c-program-runner-").FullName;

    private readonly DiagnosticBag _diagnostics = new();

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    // Output and exit code

    [Fact]
    public async Task Run_ProgramWritesToStdout_ShouldCaptureStdout()
    {
        // Arrange
        var program = await BuildCpp("""
            #include <iostream>
            int main() { std::cout << "first\nsecond\n"; return 0; }
            """);

        // Act
        var output = await CreateRunner().Run(program, EnoughTime);

        // Assert
        Normalize(output.StdOut).ShouldBe("first\nsecond\n");
        output.StdErr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Run_ProgramWritesToStderr_ShouldCaptureStderr()
    {
        // Arrange
        var program = await BuildCpp("""
            #include <iostream>
            int main() { std::cerr << "greska\n"; return 0; }
            """);

        // Act
        var output = await CreateRunner().Run(program, EnoughTime);

        // Assert
        Normalize(output.StdErr).ShouldBe("greska\n");
        output.StdOut.ShouldBeEmpty();
    }

    [Fact]
    public async Task Run_ProgramWithoutOutput_ShouldReturnEmptyStreams()
    {
        // Arrange
        var program = await BuildCpp(DoNothing);

        // Act
        var output = await CreateRunner().Run(program, EnoughTime);

        // Assert
        output.StdOut.ShouldBeEmpty();
        output.StdErr.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(255)]
    public async Task Run_ProgramExits_ShouldReturnItsExitCodeAsCompleted(int exitCode)
    {
        // Arrange
        var program = await BuildCpp($"int main() {{ return {exitCode}; }}");

        // Act
        var output = await CreateRunner().Run(program, EnoughTime);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Completed);
        output.ExitCode.ShouldBe(exitCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Run_ProgramExits_ShouldNotAddDiagnostics(int exitCode)
    {
        // Arrange: an exit code other than 0 is expected behavior (STOP, bad input)
        var program = await BuildCpp($"int main() {{ return {exitCode}; }}");

        // Act
        await CreateRunner().Run(program, EnoughTime);

        // Assert
        _diagnostics.ShouldBeEmpty();
    }

    [Fact]
    public async Task Run_ProgramAborts_ShouldCompleteWithNonZeroExitCode()
    {
        // Arrange
        var program = await BuildCpp("""
            #include <cstdlib>
            int main() { std::abort(); }
            """);

        // Act
        var output = await CreateRunner().Run(program, EnoughTime);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Completed);
        output.ExitCode.ShouldNotBe(0);
    }

    [Fact]
    public async Task Run_LargeOutputOnBothStreams_ShouldCaptureAllWithoutDeadlock()
    {
        // Arrange: 1 MB on both outputs, alternating, more than the pipe buffer
        var program = await BuildCpp("""
            #include <cstdio>
            int main()
            {
                for (int i = 0; i < 100000; ++i)
                {
                    std::fputs("123456789 ", stdout);
                    std::fputs("123456789 ", stderr);
                }
                return 0;
            }
            """);

        // Act
        var output = await CreateRunner().Run(program, EnoughTime);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Completed);
        output.StdOut.Length.ShouldBe(1_000_000);
        output.StdErr.Length.ShouldBe(1_000_000);
    }

    [Fact]
    public async Task Run_FortranProgramWithStop_ShouldCaptureOutputExitCodeAndStopMessage()
    {
        // Arrange: samples/free-form/11_stop.f90 (stop 2)
        var program = await BuildFortran(Path.Combine(RepoRoot, "samples", "free-form", "11_stop.f90"));

        // Act
        var output = await CreateRunner().Run(program, EnoughTime);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Completed);
        output.ExitCode.ShouldBe(2);
        output.StdOut.ShouldContain("negativno, prekid");
        output.StdErr.ShouldContain("STOP 2");
    }

    // Input

    [Fact]
    public async Task Run_InputFileGiven_ShouldPassItsContentToStdin()
    {
        // Arrange
        var program = await BuildCpp(EchoStdin);
        var input = WriteFile("input.txt", "5\n1 2 3 4 5\n");

        // Act
        var output = await CreateRunner().Run(program, EnoughTime, input);

        // Assert
        Normalize(output.StdOut).ShouldBe("5\n1 2 3 4 5\n");
    }

    [Fact]
    public async Task Run_EmptyInputFile_ShouldCompleteWithEmptyOutput()
    {
        // Arrange
        var program = await BuildCpp(EchoStdin);
        var input = WriteFile("prazan.txt", "");

        // Act
        var output = await CreateRunner().Run(program, EnoughTime, input);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Completed);
        output.StdOut.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Run_NoInputFile_ShouldGiveProgramEndOfInput(string? inputFilePath)
    {
        // Arrange: the program reads until the end of input, so it must not be left waiting
        var program = await BuildCpp(EchoStdin);

        // Act
        var output = await CreateRunner().Run(program, EnoughTime, inputFilePath);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Completed);
        output.StdOut.ShouldBeEmpty();
    }

    [Fact]
    public async Task Run_ProgramIgnoresLargeInput_ShouldComplete()
    {
        // Arrange: the program exits before it reads the input
        var program = await BuildCpp(DoNothing);
        var input = WriteFile("veliki.txt", new string('1', 1_000_000));

        // Act
        var output = await CreateRunner().Run(program, EnoughTime, input);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Completed);
        _diagnostics.ShouldBeEmpty();
    }

    [Fact]
    public async Task Run_PathsWithSpaces_ShouldPassInputToProgram()
    {
        // Arrange
        var program = await BuildCpp(EchoStdin, Path.Combine("folder with space", "my program"));
        var input = WriteFile(Path.Combine("input folder", "my input.txt"), "42\n");

        // Act
        var output = await CreateRunner().Run(program, EnoughTime, input);

        // Assert
        Normalize(output.StdOut).ShouldBe("42\n");
    }

    // Timeout

    [Fact]
    public async Task Run_InfiniteLoop_ShouldReturnTimeoutStatus()
    {
        // Arrange
        var program = await BuildCpp(LoopForever);

        // Act
        var output = await CreateRunner().Run(program, ShortTime);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Timeout);
    }

    [Fact]
    public async Task Run_InfiniteLoop_ShouldAddTimeoutError()
    {
        // Arrange
        var program = await BuildCpp(LoopForever);

        // Act
        await CreateRunner().Run(program, ShortTime);

        // Assert
        ShouldContainSingleError(DiagnosticCodes.Timeout);
    }

    [Fact]
    public async Task Run_InfiniteLoop_ShouldStopShortlyAfterTimeout()
    {
        // Arrange
        var program = await BuildCpp(LoopForever);
        var stopwatch = Stopwatch.StartNew();

        // Act
        await CreateRunner().Run(program, ShortTime);

        // Assert
        stopwatch.Elapsed.ShouldBeLessThan(EnoughTime);
    }

    [Fact]
    public async Task Run_ProgramWaitsLongerThanTimeout_ShouldReturnTimeoutStatus()
    {
        // Arrange: the program does not use the CPU, it only sleeps
        var program = await BuildCpp("""
            #include <chrono>
            #include <thread>
            int main() { std::this_thread::sleep_for(std::chrono::seconds(30)); return 0; }
            """);

        // Act
        var output = await CreateRunner().Run(program, ShortTime);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Timeout);
    }

    // The program cannot be started

    [Fact]
    public async Task Run_MissingExecutable_ShouldFailWithProgramStartFailedError()
    {
        // Arrange
        var program = ExecutablePath("nema_me");

        // Act
        var output = await CreateRunner().Run(program, EnoughTime);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Failed);
        ShouldContainSingleError(DiagnosticCodes.ProgramStartFailed);
    }

    [Fact]
    public async Task Run_FileIsNotExecutable_ShouldFailWithProgramStartFailedError()
    {
        // Arrange
        var program = WriteFile("text.txt", "this is not a program");

        // Act
        var output = await CreateRunner().Run(program, EnoughTime);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Failed);
        ShouldContainSingleError(DiagnosticCodes.ProgramStartFailed);
    }

    // The input file cannot be read

    [Theory]
    [InlineData("nema_me.txt")]
    [InlineData("missing_folder/input.txt")]
    [InlineData(".")] // a folder instead of a file
    public async Task Run_UnreadableInput_ShouldFailWithInputFileFailedError(string relativeInputPath)
    {
        // Arrange
        var program = await BuildCpp(EchoStdin);
        var input = Path.Combine(_workDir, relativeInputPath);

        // Act
        var output = await CreateRunner().Run(program, EnoughTime, input);

        // Assert
        output.Status.ShouldBe(ProgramStatus.Failed);
        ShouldContainSingleError(DiagnosticCodes.InputFileFailed);
    }

    private ProgramRunner CreateRunner() => new(_diagnostics);

    private async Task<string> BuildCpp(string code, string name = "program")
    {
        var source = WriteFile("program.cpp", code);
        var executable = ExecutablePath(name);
        var buildDiagnostics = new DiagnosticBag();

        var success = await new CompilerRunner(buildDiagnostics, Path.Combine(RepoRoot, "runtime"))
            .RunCppCompiler(source, executable);

        success.ShouldBeTrue(string.Join(Environment.NewLine, buildDiagnostics));
        return executable;
    }

    private async Task<string> BuildFortran(string source)
    {
        var executable = ExecutablePath("fortran");
        var buildDiagnostics = new DiagnosticBag();

        var success = await new CompilerRunner(buildDiagnostics, Path.Combine(RepoRoot, "runtime"))
            .RunFortranCompiler(source, executable);

        success.ShouldBeTrue(string.Join(Environment.NewLine, buildDiagnostics));
        return executable;
    }

    private string WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(_workDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string ExecutablePath(string relativePath) =>
        Path.Combine(_workDir, OperatingSystem.IsWindows() ? relativePath + ".exe" : relativePath);

    private void ShouldContainSingleError(string code)
    {
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(code);
        diagnostic.Severity.ShouldBe(Severity.Error);
    }

    private static string Normalize(string text) => text.ReplaceLineEndings("\n");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "runtime", "f2c", "runtime.hpp")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("runtime/f2c not found");
    }
}
