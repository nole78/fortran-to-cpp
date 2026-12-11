using CliWrap.Buffered;
using Fortran2Cpp.Core;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using static Fortran2Cpp.Tests.Cli.CliTestHelpers;

namespace Fortran2Cpp.Tests.Cli.Commands;

/// <summary>
/// <c>convert &lt;file|folder&gt; [-o &lt;folder&gt;] [--no-verify] [--timeout] [--inputs] [--ai-names ...]</c>
/// (#39, <c>docs/decisions.md</c> CLI #1–#5, "<c>convert</c> with verification", "AI options in the CLI"):
/// without <c>-o</c> only the C++ goes to stdout, with <c>-o</c> it writes <c>&lt;sample name&gt;.cpp</c> and a copy of
/// <c>f2c/</c>; diagnostics go to stderr, sorted; when the translation fails nothing is written (contract #8).
/// After the translation verification runs by default, and the report goes to stderr.
/// Tests that check only the translation pass <c>--no-verify</c>, so they do not depend on compilers.
/// The same collection as <see cref="VerifyCommandTests"/>: verification creates temporary folders and runs compilers,
/// and some tests change the process <c>PATH</c>.
/// </summary>
[Collection(ProcessPathCollection.Name)]
public sealed class ConvertCommandTests : IDisposable
{
    private sealed class FixedNameSuggester : INameSuggester
    {
        public Task<IReadOnlyDictionary<Symbol, string>> SuggestAsync(
            SemanticModel model, UnitSymbol unit, CppNameMap names, CancellationToken ct)
        {
            IReadOnlyDictionary<Symbol, string> suggestions = new Dictionary<Symbol, string>
            {
                [unit.Lookup("n")!] = "counter",
            };
            return Task.FromResult(suggestions);
        }
    }

    /// <summary>A suggester with no suggestions: the same as Ollama suggesting nothing, without a network call.</summary>
    private sealed class EmptyNameSuggester : INameSuggester
    {
        public Task<IReadOnlyDictionary<Symbol, string>> SuggestAsync(
            SemanticModel model, UnitSymbol unit, CppNameMap names, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<Symbol, string>>(new Dictionary<Symbol, string>());
    }

    // ConsoleReporter line format: "[Match] name | input: input.txt"
    private const string MatchMarker = "[Match]";

    // A space in the name: paths with spaces must work
    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c convert ").FullName;

    private string OutputDirectory => Path.Combine(_workDir, "out");

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    // Without -o: stdout

    [Fact]
    public async Task Convert_FileWithoutOutput_ShouldWriteOnlyCppToStdout()
    {
        // Arrange
        var path = Sample("01_hello.f90");

        // Act
        var result = await Run("convert", path, "--no-verify");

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
    /// Without <c>implicit none</c> the name <c>i</c> gets an implicit type (Info F2C2003), and the translation still succeeds.
    /// </summary>
    [Fact]
    public async Task Convert_DiagnosticsWithoutOutput_ShouldGoToStderrNotStdout()
    {
        // Arrange
        var path = WriteFile("implicitno.f90", "program implicitno\n    i = 3\n    print *, i\nend program implicitno\n");

        // Act
        var result = await Run("convert", path, "--no-verify");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldBe(Fortran2Cpp.Core.Transpiler.Run(path).Cpp);
        result.Stderr.ShouldContain("F2C2003");
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Convert_WithoutOutput_ShouldNotCreateAnyFiles()
    {
        // Arrange
        var path = CopySample("01_hello.f90", _workDir);

        // Act
        await Run("convert", path);

        // Assert: neither .cpp nor f2c/ next to the input, even when the translation is verified
        Directory.GetFileSystemEntries(_workDir).ShouldBe([path]);
    }

    // With -o: a project in a folder

    [Theory]
    [InlineData("01_hello.f90", "01_hello.cpp")]
    [InlineData("14_zbir", "14_zbir.cpp")]
    [InlineData("14_zbir/main.f90", "14_zbir.cpp")]
    public async Task Convert_WithOutput_ShouldWriteCppNamedAfterSample(string input, string expectedCpp)
    {
        // Arrange
        var path = Sample(input);

        // Act
        var result = await Run("convert", path, "-o", OutputDirectory, "--no-verify");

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
        var result = await Run("convert", Sample("01_hello.f90"), option, OutputDirectory, "--no-verify");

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
        var result = await Run("convert", Sample("01_hello.f90"), "-o", OutputDirectory, "--no-verify");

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
        var result = await Run("convert", Sample("01_hello.f90"), "-o", nested, "--no-verify");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        File.Exists(Path.Combine(nested, "01_hello.cpp")).ShouldBeTrue();
    }

    [Fact]
    public async Task Convert_FileOutsideRepo_ShouldWriteProject()
    {
        // Arrange: acceptance criterion #39, any .f90 file outside the repo
        var path = CopySample("01_hello.f90", Path.Combine(_workDir, "van repoa"), "pozdrav.f90");

        // Act
        var result = await Run("convert", path, "-o", OutputDirectory, "--no-verify");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        File.Exists(Path.Combine(OutputDirectory, "pozdrav.cpp")).ShouldBeTrue();
        File.Exists(Path.Combine(OutputDirectory, "f2c", "runtime.hpp")).ShouldBeTrue();
    }

    // Translation error (code 2)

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
        // Act: contract #8, without C++ code nothing is written, not even the runtime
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

        // Assert: Diagnostic.ToString() is "file:line:column: severity code: message"
        expected.ShouldNotBeEmpty();
        Lines(result.Stderr).ShouldBe(expected);
    }

    // Bad usage (code 1)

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
        // Arrange: samples/free-form has .f90 files, but no main.f90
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
        // Arrange: there is a file where the output folder should be, so the folder cannot be created
        var blocker = WriteFile("zauzeto", "");

        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "-o", Path.Combine(blocker, "out"), "--no-verify");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldNotBeNullOrWhiteSpace();
        result.ShouldNotContainStackTrace();
    }

    // E2E: the generated project compiles on its own, with only the copy of the runtime

    [Theory]
    [Trait("Category", "E2E")]
    [MemberData(nameof(FreeFormSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Convert_FreeFormSample_GeneratedProjectShouldCompileWithCopiedRuntime(string sample)
    {
        // Arrange
        var cppName = Path.GetFileNameWithoutExtension(sample) + ".cpp";

        // Act
        var result = await Run("convert", Sample(sample), "-o", OutputDirectory, "--no-verify");

        // Assert: -I points only to the output folder, not to runtime/ in the repo
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        var build = await CliWrap.Cli.Wrap("g++")
            .WithArguments(["-std=c++20", "-I", OutputDirectory, Path.Combine(OutputDirectory, cppName), "-o", Path.Combine(OutputDirectory, "program")])
            .WithValidation(CliWrap.CommandResultValidation.None)
            .ExecuteBufferedAsync();
        build.ExitCode.ShouldBe(0, build.StandardError);
    }

    // Verification after the translation (default)

    [Theory]
    [Trait("Category", "E2E")]
    [MemberData(nameof(FreeFormSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Convert_FreeFormSampleWithoutOutput_ShouldVerifyAndKeepStdoutCleanCpp(string sample)
    {
        // Arrange
        var path = Sample(sample);

        // Act
        var result = await Run("convert", path);

        // Assert: the report goes to stderr, stdout is only C++
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.Stdout.ShouldBe(Fortran2Cpp.Core.Transpiler.Run(SampleSourcePath(path)).Cpp);
        result.Stderr.ShouldContain(MatchMarker);
        result.Stdout.ShouldNotContain(MatchMarker);
    }

    [Theory]
    [Trait("Category", "E2E")]
    [MemberData(nameof(FreeFormSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Convert_FreeFormSampleWithOutput_ShouldReturnSuccessForEveryInput(string sample)
    {
        // Act: acceptance criterion #52, convert -o with default verification over all the sample's inputs
        var result = await Run("convert", Sample(sample), "-o", OutputDirectory);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        File.Exists(Path.Combine(OutputDirectory, Path.GetFileNameWithoutExtension(sample) + ".cpp")).ShouldBeTrue();
        result.Stderr.CountOf(MatchMarker).ShouldBe(ExpectedRunCount(sample));
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Convert_WithOutput_ShouldWriteProjectAndReportMatchOnStderr()
    {
        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "-o", OutputDirectory);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        File.Exists(Path.Combine(OutputDirectory, "01_hello.cpp")).ShouldBeTrue();
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldContain(MatchMarker);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Convert_SampleFolderWithInputs_ShouldVerifyEveryInput()
    {
        // Arrange: CLI #5, the sample's inputs/ folder
        var inputCount = Directory.GetFiles(Path.Combine(Sample("14_zbir"), "inputs"), "*.txt").Length;

        // Act
        var result = await Run("convert", Sample("14_zbir"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.Stderr.CountOf(MatchMarker).ShouldBe(inputCount);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Convert_InputsOption_ShouldRunOncePerTxtFile()
    {
        // Arrange: two inputs for a program that does not read stdin
        var inputs = Path.Combine(_workDir, "extra_inputs");
        Directory.CreateDirectory(inputs);
        File.WriteAllText(Path.Combine(inputs, "a.txt"), "");
        File.WriteAllText(Path.Combine(inputs, "b.txt"), "");

        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "--inputs", inputs);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.Stderr.CountOf(MatchMarker).ShouldBe(2);
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Convert_SuccessfulVerification_ShouldDeleteTemporaryFolder()
    {
        // Arrange: a collection without parallelism, so only convert can create a new folder in the system temp
        var before = TempDirectories();

        // Act
        var result = await Run("convert", Sample("01_hello.f90"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        TempDirectories().Except(before).ShouldBeEmpty();
    }

    [Fact]
    public async Task Convert_InputsFolderDoesNotExist_ShouldReturnIncorrectUseAndWriteNothing()
    {
        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "-o", OutputDirectory, "--inputs", Path.Combine(_workDir, "nema"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.ShouldNotContainStackTrace();
        Directory.Exists(OutputDirectory).ShouldBeFalse();
    }

    [Theory]
    [InlineData("999")]
    [InlineData("0")]
    public async Task Convert_TimeoutBelowOneSecond_ShouldReturnIncorrectUse(string milliseconds)
    {
        // Act: CLI #8, najmanje 1 000 ms
        var result = await Run("convert", Sample("01_hello.f90"), "--timeout", milliseconds);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        // Parse error: System.CommandLine prints help to stdout, but there is no translation
        result.Stdout.ShouldNotContain("#include");
    }

    [Theory]
    [InlineData("--timeout", "2000")]
    [InlineData("--inputs", ".")]
    public async Task Convert_VerificationOptionWithNoVerify_ShouldReturnIncorrectUse(string option, string value)
    {
        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "--no-verify", option, value);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        // Parse error: System.CommandLine prints help to stdout, but there is no translation
        result.Stdout.ShouldNotContain("#include");
    }

    [Fact]
    public async Task Convert_CompilersNotOnPath_ShouldReturnIncorrectUseAndWriteNothing()
    {
        // Act: CLI #6, a missing tool is reported before anything is written
        var result = await RunWithEmptyPath("convert", Sample("01_hello.f90"), "-o", OutputDirectory);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldContain("gfortran");
        result.ShouldNotContainStackTrace();
        Directory.Exists(OutputDirectory).ShouldBeFalse();
    }

    [Fact]
    public async Task Convert_CompilersNotOnPathWithoutOutput_ShouldNotWriteCppToStdout()
    {
        // Act
        var result = await RunWithEmptyPath("convert", Sample("01_hello.f90"));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stdout.ShouldBeEmpty();
    }

    [Fact]
    public async Task Convert_NoVerifyWithoutCompilers_ShouldReturnSuccess()
    {
        // Act
        var result = await RunWithEmptyPath("convert", Sample("01_hello.f90"), "--no-verify");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.Stdout.ShouldBe(Fortran2Cpp.Core.Transpiler.Run(Sample("01_hello.f90")).Cpp);
    }

    [Theory]
    [MemberData(nameof(NegativeSamples), MemberType = typeof(CliTestHelpers))]
    public async Task Convert_NegativeSampleWithoutCompilers_ShouldReturnTranslationFailed(string fileName)
    {
        // Act: a translation error is reported before verification, so compilers are not needed
        var result = await RunWithEmptyPath("convert", Negative(fileName));

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.TranslationFailed);
    }

    [Fact]
    public async Task Convert_AiNamesWithInjectedSuggester_ShouldApplyAndReportChange()
    {
        // Arrange
        var path = WriteFile("ai_names.f90", "program p\nimplicit none\ninteger :: n\nn = 1\nprint *, n\nend program p\n");

        // Act
        var result = await RunWithAiNameSuggester(
            settings =>
            {
                settings.NamesEnabled.ShouldBeTrue();
                return new FixedNameSuggester();
            },
            "convert", path, "--no-verify", "--ai-names");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.Stdout.ShouldContain("counter");
        result.Stderr.ShouldContain("AI name: n -> counter");
        result.ShouldNotContainStackTrace();
    }

    // AI options must not change the translation or the exit code when the model suggests nothing.
    // The suggester is fake, so the test does not depend on whether Ollama runs on the machine.

    [Theory]
    [InlineData("--ai-names")]
    [InlineData("--ai-names", "--ai-model", "llama3.2:3b")]
    [InlineData("--ai-names", "--ai-endpoint", "http://127.0.0.1:11434")]
    [InlineData("--ai-names", "--ai-timeout", "180")]
    public async Task Convert_AiOptions_ShouldNotChangeCppOrExitCode(params string[] aiOptions)
    {
        // Arrange
        var path = Sample("01_hello.f90");

        // Act
        var result = await RunWithAiNameSuggester(_ => new EmptyNameSuggester(), ["convert", path, "--no-verify", .. aiOptions]);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.Stdout.ShouldBe(Fortran2Cpp.Core.Transpiler.Run(path).Cpp);
    }

    [Theory]
    [InlineData("--ai-model", "llama3.2:3b")]
    [InlineData("--ai-endpoint", "http://localhost:11434")]
    [InlineData("--ai-timeout", "180")]
    public async Task Convert_AiModelOrEndpointWithoutAiNames_ShouldReturnIncorrectUse(string option, string value)
    {
        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "--no-verify", option, value);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        // Parse error: System.CommandLine prints help to stdout, but there is no translation
        result.Stdout.ShouldNotContain("#include");
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("ftp://localhost:11434")]
    public async Task Convert_AiEndpointNotHttpAddress_ShouldReturnIncorrectUse(string endpoint)
    {
        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "--no-verify", "--ai-names", "--ai-endpoint", endpoint);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        // Parse error: System.CommandLine prints help to stdout, but there is no translation
        result.Stdout.ShouldNotContain("#include");
    }

    // Model timeout per unit: 60 s by default, and --ai-timeout is given in seconds

    [Theory]
    [InlineData(new string[0], 60)]
    [InlineData(new[] { "--ai-timeout", "180" }, 180)]
    [InlineData(new[] { "--ai-timeout", "1" }, 1)]
    public async Task Convert_AiTimeout_ShouldPassSecondsToSuggester(string[] timeoutOption, int expectedSeconds)
    {
        // Arrange
        TimeSpan? received = null;

        // Act
        var result = await RunWithAiNameSuggester(
            settings =>
            {
                received = settings.Timeout;
                return new EmptyNameSuggester();
            },
            ["convert", Sample("01_hello.f90"), "--no-verify", "--ai-names", .. timeoutOption]);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        received.ShouldBe(TimeSpan.FromSeconds(expectedSeconds));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("abc")]
    public async Task Convert_AiTimeoutNotPositiveNumber_ShouldReturnIncorrectUse(string timeout)
    {
        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "--no-verify", "--ai-names", "--ai-timeout", timeout);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        // Parse error: System.CommandLine prints help to stdout, but there is no translation
        result.Stdout.ShouldNotContain("#include");
    }

    private string WriteFile(string name, string content)
    {
        var path = Path.Combine(_workDir, name);
        File.WriteAllText(path, content);
        return path;
    }

    // PATH without gfortran and g++ (CLI #6); a collection without parallelism, so nobody else runs the compilers
    private async Task<CliRunResult> RunWithEmptyPath(params string[] args)
    {
        var originalPath = Environment.GetEnvironmentVariable("PATH");
        var emptyDir = Path.Combine(_workDir, "prazan path");
        Directory.CreateDirectory(emptyDir);
        Environment.SetEnvironmentVariable("PATH", emptyDir);
        try
        {
            return await Run(args);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }

    // Folders that verification creates in the system temporary folder
    private static string[] TempDirectories() =>
        Directory.GetDirectories(Path.GetTempPath(), "fortran2cpp-*");

    // A sample folder is translated through its main.f90
    private static string SampleSourcePath(string path) =>
        Directory.Exists(path) ? Path.Combine(path, "main.f90") : path;

    private static string[] Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
}
