using Fortran2Cpp.Cli.Output;
using Fortran2Cpp.Tests.Cli.Commands;
using Shouldly;
using static Fortran2Cpp.Tests.Cli.CliTestHelpers;

namespace Fortran2Cpp.Tests.Cli.Output;

/// <summary>
/// <c>--style auto|pretty|plain</c> for <c>convert</c> and <c>verify</c> (issue #79, <c>docs/decisions.md</c>,
/// "Readable output and <c>explain</c>"): <c>plain</c> is the current output, <c>pretty</c> adds a code excerpt and a summary,
/// <c>auto</c> picks based on whether the output is a terminal. Exit codes do not depend on the style.
/// </summary>
[Collection(ProcessPathCollection.Name)]
public sealed class OutputStyleTests
{
    private const string PlainLine = "array_section.f90:5:16: unsupported F2C3003: Array ranges (a(1:3)) are not supported in phase 1";

    private static string ArraySection => Negative("array_section.f90");

    private static readonly TerminalInfo BothTerminals = new(StdoutIsTerminal: true, StderrIsTerminal: true);

    [Fact]
    public async Task Convert_NoStyleOption_ShouldWritePlainDiagnostics()
    {
        // Act
        var result = await Run("convert", ArraySection);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.TranslationFailed);
        result.Stderr.ShouldBe(PlainLine + Environment.NewLine);
    }

    [Fact]
    public async Task Convert_StylePlain_ShouldWriteSameAsDefault()
    {
        // Arrange
        var byDefault = await Run("convert", ArraySection);

        // Act
        var plain = await Run("convert", ArraySection, "--style", "plain");

        // Assert
        plain.ExitCode.ShouldBe(byDefault.ExitCode);
        plain.Stderr.ShouldBe(byDefault.Stderr);
        plain.Stdout.ShouldBe(byDefault.Stdout);
    }

    [Fact]
    public async Task Convert_StylePretty_ShouldWriteSnippetHintAndSummary()
    {
        // Act
        var result = await Run("convert", ArraySection, "--style", "pretty");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.TranslationFailed);
        result.Stderr.ShouldContain("unsupported[F2C3003]: Array ranges (a(1:3)) are not supported in phase 1");
        result.Stderr.ShouldContain("--> array_section.f90:5:16");
        result.Stderr.ShouldContain("print *, v(2:4)");
        result.Stderr.ShouldContain("fortran2cpp explain F2C3003");
        result.Stderr.ShouldContain("Translation: 0 errors, 1 unsupported, 0 warnings, no C++ generated (exit code 2");
        result.Stderr.ShouldNotContain(PlainLine);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldNotContain("\u001b");
    }

    [Theory]
    [InlineData("PRETTY")]
    [InlineData("Plain")]
    [InlineData("auto")]
    public async Task Convert_StyleInAnyCase_ShouldBeAccepted(string style)
    {
        // Act
        var result = await Run("convert", ArraySection, "--style", style);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.TranslationFailed);
    }

    [Theory]
    [InlineData("convert", "fancy")]
    [InlineData("convert", "1")]
    [InlineData("verify", "fancy")]
    public async Task StyleOption_UnknownValue_ShouldReturnIncorrectUse(string command, string style)
    {
        // Arrange
        string[] args = command == "convert"
            ? ["convert", ArraySection, "--style", style]
            : ["verify", ArraySection, "x.cpp", "--style", style];

        // Act
        var result = await Run(args);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldContain(style);
        result.ShouldNotContainStackTrace();
    }

    [Fact]
    public async Task Convert_AutoOnTerminal_ShouldBePretty()
    {
        // Act
        var result = await RunOn(BothTerminals, "convert", ArraySection);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.TranslationFailed);
        result.Stderr.ShouldContain("--> array_section.f90:5:16");
    }

    [Fact]
    public async Task Convert_AutoWhenStderrIsRedirected_ShouldStayPlainEvenIfStdoutIsTerminal()
    {
        // Act
        var result = await RunOn(new TerminalInfo(StdoutIsTerminal: true, StderrIsTerminal: false), "convert", ArraySection);

        // Assert
        result.Stderr.ShouldBe(PlainLine + Environment.NewLine);
    }

    [Fact]
    public async Task Convert_StylePlainOnTerminal_ShouldStayPlain()
    {
        // Act
        var result = await RunOn(BothTerminals, "convert", ArraySection, "--style", "plain");

        // Assert
        result.Stderr.ShouldBe(PlainLine + Environment.NewLine);
    }

    [Fact]
    public async Task Convert_NoColorOnTerminal_ShouldBePrettyWithoutEscapeCodes()
    {
        // Act
        var result = await RunOn(BothTerminals with { NoColor = true }, "convert", ArraySection);

        // Assert
        result.Stderr.ShouldContain("--> array_section.f90:5:16");
        result.Stderr.ShouldNotContain("\u001b");
    }

    [Theory]
    [MemberData(nameof(NegativeSamplesData))]
    public async Task Convert_NegativeSample_ShouldReturnSameExitCodeInEveryStyle(string sample)
    {
        // Act
        var plain = await Run("convert", Negative(sample), "--style", "plain");
        var pretty = await Run("convert", Negative(sample), "--style", "pretty");

        // Assert
        pretty.ExitCode.ShouldBe(plain.ExitCode);
        pretty.Stdout.ShouldBe(plain.Stdout);
    }

    public static TheoryData<string> NegativeSamplesData() => NegativeSamples();

    [Fact]
    public async Task Convert_NoVerifyStyleDoesNotChangeStdout_ShouldWriteCppOnlyOnStdout()
    {
        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "--no-verify", "--style", "pretty");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldContain("main");
        result.Stderr.ShouldBeEmpty();
    }

    // E2E: verification report

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Convert_StylePrettyWithVerification_ShouldWriteReportAndSummaryOnStderrAndCppOnStdout()
    {
        // Act
        var result = await Run("convert", Sample("01_hello.f90"), "--style", "pretty");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success, result.AllOutput);
        result.Stdout.ShouldContain("main");
        result.Stdout.ShouldNotContain("Verification:");
        result.Stderr.ShouldContain("Verification: 01_hello");
        result.Stderr.ShouldContain("Summary: 1/1 inputs match (exit code 0: success)");
        result.Stderr.ShouldNotContain("[Match]");
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_StylePrettyWithBrokenCpp_ShouldWriteReportOnStdoutAndReturnVerificationFailed()
    {
        // Arrange
        var broken = Path.Combine(RepoRoot, "tests", "Fortran2Cpp.Tests", "Verification", "Fixtures", "broken_main.cpp");

        // Act
        var result = await Run("verify", Path.Combine(RepoRoot, "tests", "Fortran2Cpp.Tests", "Verification", "Fixtures", "demo-runtime"), broken, "--style", "pretty");

        // Assert
        try
        {
            result.ExitCode.ShouldBe(ExpectedExitCode.VerificationFailed, result.AllOutput);
            result.Stdout.ShouldContain("Verification: demo-runtime");
            result.Stdout.ShouldContain("Mismatch");
            result.Stdout.ShouldContain("expected");
            result.Stdout.ShouldContain("(exit code 3: output differs from gfortran)");
            result.Stdout.ShouldNotContain("[Mismatch]");
        }
        finally
        {
            DeleteKeptFolder(result.Stdout);
        }
    }

    [Fact]
    [Trait("Category", "E2E")]
    public async Task Verify_StylePlainWithBrokenCpp_ShouldKeepTodaysFormatAndSameExitCode()
    {
        // Arrange
        var broken = Path.Combine(RepoRoot, "tests", "Fortran2Cpp.Tests", "Verification", "Fixtures", "broken_main.cpp");

        // Act
        var result = await Run("verify", Path.Combine(RepoRoot, "tests", "Fortran2Cpp.Tests", "Verification", "Fixtures", "demo-runtime"), broken, "--style", "plain");

        // Assert
        try
        {
            result.ExitCode.ShouldBe(ExpectedExitCode.VerificationFailed, result.AllOutput);
            result.Stdout.ShouldContain("[Mismatch]");
            result.Stderr.ShouldContain("Build files kept in: ");
            result.Stdout.ShouldNotContain("Summary:");
        }
        finally
        {
            foreach (var line in result.Stderr.Split('\n').Where(l => l.StartsWith("Build files kept in: ", StringComparison.Ordinal)))
                TryDelete(line["Build files kept in: ".Length..].Trim());
        }
    }

    private static void DeleteKeptFolder(string stdout)
    {
        const string marker = "build files kept in ";
        foreach (var line in stdout.Split('\n').Where(l => l.Contains(marker, StringComparison.Ordinal)))
        {
            var start = line.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
            var end = line.IndexOf(" (exit code", StringComparison.Ordinal);
            TryDelete(line[start..end]);
        }
    }

    private static void TryDelete(string folder)
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }
}
