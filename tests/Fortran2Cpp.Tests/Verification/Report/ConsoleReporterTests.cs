using Fortran2Cpp.Verification.Comparison;
using Fortran2Cpp.Verification.Report;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;

namespace Fortran2Cpp.Tests.Verification.Report;

public class ConsoleReporterTests
{
    private readonly StringWriter _writer = new();

    private static VerifierOutput Output(
        VerificationResult result = VerificationResult.Match,
        string sampleName = "14_zbir",
        string? inputFileName = "01_tipican.txt",
        ComparisonResult? comparison = null) =>
        new(sampleName, result, inputFileName, comparison);

    private static VerifierOutput Mismatch(
        TokenDifference? token = null,
        ExitCodeDifference? exitCode = null,
        StopMessageDifference? stopMessage = null) =>
        Output(VerificationResult.Mismatch, comparison: new ComparisonResult(token, exitCode, stopMessage));

    private void Report(VerifierOutput output) =>
        new ConsoleReporter(_writer).Report(output);

    private string[] WrittenLines() =>
        _writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToArray();

    private string LineContaining(string text) =>
        WrittenLines().Where(line => line.Contains(text, StringComparison.OrdinalIgnoreCase))
            .ShouldHaveSingleItem();

    /// <summary>Checks that the first value is printed with "expected", and the second with "actual".</summary>
    private static void ShouldShowExpectedAndActual(string line, string expected, string actual)
    {
        var expectedLabel = line.IndexOf("expected", StringComparison.Ordinal);
        var actualLabel = line.IndexOf("actual", StringComparison.Ordinal);

        expectedLabel.ShouldBeGreaterThanOrEqualTo(0, line);
        actualLabel.ShouldBeGreaterThan(expectedLabel, line);
        line[expectedLabel..actualLabel].ShouldContain(expected);
        line[actualLabel..].ShouldContain(actual);
    }

    // Status, sample and input

    [Theory]
    [InlineData(VerificationResult.Match, "[Match]")]
    [InlineData(VerificationResult.Mismatch, "[Mismatch]")]
    [InlineData(VerificationResult.Timeout, "[Timeout]")]
    [InlineData(VerificationResult.BuildFailed, "[BuildFailed]")]
    [InlineData(VerificationResult.RunFailed, "[RunFailed]")]
    public void Report_AnyResult_ShouldStartWithStatusLabel(VerificationResult result, string label)
    {
        // Act
        Report(Output(result));

        // Assert
        _writer.ToString().ShouldStartWith(label);
    }

    [Fact]
    public void Report_AnyResult_ShouldWriteSampleNameOnStatusLine()
    {
        // Act
        Report(Output(sampleName: "14_zbir"));

        // Assert
        LineContaining("[Match]").ShouldContain("14_zbir");
    }

    [Fact]
    public void Report_WithInputFile_ShouldWriteInputNameOnStatusLine()
    {
        // Act
        Report(Output(inputFileName: "02_los_unos.txt"));

        // Assert
        LineContaining("[Match]").ShouldContain("02_los_unos.txt");
    }

    [Fact]
    public void Report_WithoutInputFile_ShouldNotWriteInputLabel()
    {
        // Act
        Report(Output(sampleName: "01_hello", inputFileName: null));

        // Assert
        var line = LineContaining("[Match]");
        line.ShouldContain("01_hello");
        line.ShouldNotContain("input");
        line.ShouldNotContain("|");
    }

    [Theory]
    [InlineData(VerificationResult.BuildFailed)]
    [InlineData(VerificationResult.Timeout)]
    [InlineData(VerificationResult.RunFailed)]
    public void Report_WithoutComparisonResult_ShouldWriteSingleLine(VerificationResult result)
    {
        // Act
        Report(Output(result, comparison: null));

        // Assert
        WrittenLines().ShouldHaveSingleItem();
    }

    [Fact]
    public void Report_Match_ShouldWriteSingleLine()
    {
        // Arrange
        var output = Output(comparison: new ComparisonResult(null, null, null));

        // Act
        Report(output);

        // Assert
        WrittenLines().ShouldHaveSingleItem();
    }

    [Fact]
    public void Report_CalledTwice_ShouldWriteEachResultOnItsOwnLine()
    {
        // Arrange
        var first = Output(inputFileName: "01_tipican.txt");
        var second = Output(VerificationResult.Timeout, inputFileName: "02_los_unos.txt");

        // Act
        Report(first);
        Report(second);

        // Assert
        var lines = WrittenLines();
        lines.Length.ShouldBe(2);
        lines[0].ShouldStartWith("[Match]");
        lines[0].ShouldContain("01_tipican.txt");
        lines[1].ShouldStartWith("[Timeout]");
        lines[1].ShouldContain("02_los_unos.txt");
    }

    // Razlika u stdout-u

    [Fact]
    public void Report_TokenDifference_ShouldWriteTokenIndex()
    {
        // Act
        Report(Mismatch(token: new TokenDifference(3, "alfa", "beta")));

        // Assert
        LineContaining("stdout").ShouldContain("token 3");
    }

    [Fact]
    public void Report_TokenDifference_ShouldWriteExpectedAndActualToken()
    {
        // Act
        Report(Mismatch(token: new TokenDifference(3, "alfa", "beta")));

        // Assert
        ShouldShowExpectedAndActual(LineContaining("stdout"), "\"alfa\"", "\"beta\"");
    }

    [Theory]
    [InlineData(null, "beta", "(none)", "\"beta\"")]
    [InlineData("alfa", null, "\"alfa\"", "(none)")]
    public void Report_MissingToken_ShouldWriteNone(
        string? expected, string? actual, string shownExpected, string shownActual)
    {
        // Act
        Report(Mismatch(token: new TokenDifference(0, expected, actual)));

        // Assert
        ShouldShowExpectedAndActual(LineContaining("stdout"), shownExpected, shownActual);
    }

    // Exit code difference

    [Fact]
    public void Report_ExitCodeDifference_ShouldWriteExpectedAndActualCode()
    {
        // Act
        Report(Mismatch(exitCode: new ExitCodeDifference(3, 139)));

        // Assert
        ShouldShowExpectedAndActual(LineContaining("exit code"), "3", "139");
    }

    // STOP message difference

    [Fact]
    public void Report_StopMessageDifference_ShouldWriteExpectedAndActualMessage()
    {
        // Act
        Report(Mismatch(stopMessage: new StopMessageDifference("STOP 2", "STOP 7")));

        // Assert
        ShouldShowExpectedAndActual(LineContaining("stop message"), "STOP 2", "STOP 7");
    }

    [Theory]
    [InlineData(null, "STOP 7", "(none)", "STOP 7")]
    [InlineData("STOP 2", null, "STOP 2", "(none)")]
    public void Report_MissingStopMessage_ShouldWriteNone(
        string? expected, string? actual, string shownExpected, string shownActual)
    {
        // Act
        Report(Mismatch(stopMessage: new StopMessageDifference(expected, actual)));

        // Assert
        ShouldShowExpectedAndActual(LineContaining("stop message"), shownExpected, shownActual);
    }

    // Several differences

    [Fact]
    public void Report_AllDifferences_ShouldWriteStatusLineAndOneLinePerDifference()
    {
        // Arrange
        var output = Mismatch(
            new TokenDifference(1, "alfa", "beta"),
            new ExitCodeDifference(0, 2),
            new StopMessageDifference("STOP 2", null));

        // Act
        Report(output);

        // Assert
        var lines = WrittenLines();
        lines.Length.ShouldBe(4);
        lines[0].ShouldStartWith("[Mismatch]");
        lines[1].ShouldContain("stdout");
        lines[2].ShouldContain("exit code");
        lines[3].ShouldContain("stop message");
    }
}
