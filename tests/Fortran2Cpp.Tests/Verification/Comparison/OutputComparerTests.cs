using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Comparison;
using Shouldly;

namespace Fortran2Cpp.Tests.Verification.Comparison;

public class OutputComparerTests
{
    private readonly DiagnosticBag _diagnostics = new();

    private static ProgramOutput Output(string stdOut = "", string stdErr = "", int exitCode = 0) =>
        new(stdOut, stdErr, exitCode);

    private ComparisonResult Compare(ProgramOutput fortran, ProgramOutput cpp) =>
        new OutputComparer(_diagnostics).Compare(fortran, cpp);

    // Poklapanje

    [Fact]
    public void Compare_SameOutput_ShouldMatch()
    {
        // Arrange
        var output = Output("zbir 15\n", "STOP 2\n", 2);

        // Act
        var result = Compare(output, output with { });

        // Assert
        result.IsMatch.ShouldBeTrue();
        result.TokenDifference.ShouldBeNull();
        result.ExitCodeDifference.ShouldBeNull();
        result.StopMessageDifference.ShouldBeNull();
    }

    [Fact]
    public void Compare_SameOutput_ShouldNotAddDiagnostics()
    {
        // Arrange
        var output = Output("zbir 15\n", "STOP 2\n", 2);

        // Act
        Compare(output, output with { });

        // Assert
        _diagnostics.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("1 2 3", "1    2    3")]
    [InlineData("1 2 3", "1\t2\t3")]
    [InlineData("1 2 3", "1\n2\n3")]
    [InlineData("1 2\n3\n", "1 2\r\n3\r\n")]
    [InlineData("           1           2           3\n", "1 2 3\n")] // gfortran indents numbers
    [InlineData("1 2 3", "  1 2 3  \n\n")]
    public void Compare_DifferentWhitespace_ShouldMatch(string fortran, string cpp)
    {
        // Act
        var result = Compare(Output(fortran), Output(cpp));

        // Assert
        result.IsMatch.ShouldBeTrue();
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("", "   \n\t\r\n")]
    [InlineData("\n", "")]
    public void Compare_BothOutputsWithoutTokens_ShouldMatch(string fortran, string cpp)
    {
        // Act
        var result = Compare(Output(fortran), Output(cpp));

        // Assert
        result.IsMatch.ShouldBeTrue();
    }

    // Token differences

    [Theory]
    [InlineData("1 2 3", "9 2 3", 0, "1", "9")]
    [InlineData("1 2 3", "1 9 3", 1, "2", "9")]
    [InlineData("1 2 3", "1 2 9", 2, "3", "9")]
    [InlineData("T", "t", 0, "T", "t")]
    [InlineData("1.00000000", "1.0", 0, "1.00000000", "1.0")]
    [InlineData("ab", "a b", 0, "ab", "a")]
    public void Compare_DifferentToken_ShouldReportIndexAndTokens(
        string fortran, string cpp, int index, string expected, string actual)
    {
        // Act
        var result = Compare(Output(fortran), Output(cpp));

        // Assert
        result.TokenDifference.ShouldBe(new TokenDifference(index, expected, actual));
    }

    [Fact]
    public void Compare_SeveralDifferentTokens_ShouldReportOnlyFirst()
    {
        // Act
        var result = Compare(Output("1 2 3 4"), Output("1 8 3 9"));

        // Assert
        result.TokenDifference.ShouldBe(new TokenDifference(1, "2", "8"));
        _diagnostics.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("1 2 3", "1 2", 2, "3", null)]
    [InlineData("1 2", "1 2 3", 2, null, "3")]
    [InlineData("1 2 3", "1", 1, "2", null)]
    [InlineData("1", "", 0, "1", null)]
    [InlineData("", "1", 0, null, "1")]
    [InlineData("1", " \n ", 0, "1", null)]
    public void Compare_DifferentTokenCount_ShouldReportFirstMissingToken(
        string fortran, string cpp, int index, string? expected, string? actual)
    {
        // Act
        var result = Compare(Output(fortran), Output(cpp));

        // Assert
        result.TokenDifference.ShouldBe(new TokenDifference(index, expected, actual));
    }

    [Fact]
    public void Compare_DifferentToken_ShouldNotMatch()
    {
        // Act
        var result = Compare(Output("1"), Output("2"));

        // Assert
        result.IsMatch.ShouldBeFalse();
    }

    [Fact]
    public void Compare_DifferentToken_ShouldAddOutputMismatchError()
    {
        // Act
        Compare(Output("1"), Output("2"));

        // Assert
        ShouldContainSingleError(DiagnosticCodes.OutputMismatch);
    }

    // Exit code

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 0)]
    [InlineData(2, 134)]
    public void Compare_DifferentExitCode_ShouldReportBothCodes(int fortran, int cpp)
    {
        // Act
        var result = Compare(Output(exitCode: fortran), Output(exitCode: cpp));

        // Assert
        result.ExitCodeDifference.ShouldBe(new ExitCodeDifference(fortran, cpp));
        result.IsMatch.ShouldBeFalse();
    }

    [Fact]
    public void Compare_DifferentExitCode_ShouldAddExitCodeMismatchError()
    {
        // Act
        Compare(Output(exitCode: 0), Output(exitCode: 1));

        // Assert
        ShouldContainSingleError(DiagnosticCodes.ExitCodeMismatch);
    }

    [Fact]
    public void Compare_SameNonZeroExitCode_ShouldMatch()
    {
        // Act
        var result = Compare(Output(exitCode: 2), Output(exitCode: 2));

        // Assert
        result.IsMatch.ShouldBeTrue();
    }

    // STOP message on stderr

    [Theory]
    [InlineData("STOP 2\n", "STOP 3\n", "STOP 2", "STOP 3")]
    [InlineData("STOP kraj\n", "STOP greska\n", "STOP kraj", "STOP greska")]
    [InlineData("STOP kraj\n", "STOP Kraj\n", "STOP kraj", "STOP Kraj")]
    [InlineData("STOP 2\n", "", "STOP 2", null)]
    [InlineData("", "STOP 2\n", null, "STOP 2")]
    public void Compare_DifferentStopMessage_ShouldReportBothMessages(
        string fortran, string cpp, string? expected, string? actual)
    {
        // Act
        var result = Compare(Output(stdErr: fortran), Output(stdErr: cpp));

        // Assert
        result.StopMessageDifference.ShouldBe(new StopMessageDifference(expected, actual));
        result.IsMatch.ShouldBeFalse();
    }

    [Fact]
    public void Compare_DifferentStopMessage_ShouldAddOutputMismatchError()
    {
        // Act
        Compare(Output(stdErr: "STOP 2\n"), Output(stdErr: "STOP 3\n"));

        // Assert
        ShouldContainSingleError(DiagnosticCodes.OutputMismatch);
    }

    [Theory]
    [InlineData("STOP 2\n", "STOP 2")]
    [InlineData("STOP 2\r\n", "STOP 2\n")]
    [InlineData("Note: floating-point exception\nSTOP 2\n", "STOP 2\n")]
    [InlineData("STOP 2\n", "upozorenje\nSTOP 2\n")]
    public void Compare_SameStopMessageAmongOtherStderrLines_ShouldMatch(string fortran, string cpp)
    {
        // Act
        var result = Compare(Output(stdErr: fortran), Output(stdErr: cpp));

        // Assert
        result.IsMatch.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Fortran runtime error: End of file\n", "f2c: end of input\n")]
    [InlineData("Note: floating-point exception\n", "")]
    [InlineData("", "upozorenje\n")]
    public void Compare_DifferentStderrWithoutStopMessage_ShouldMatch(string fortran, string cpp)
    {
        // Act
        var result = Compare(Output(stdErr: fortran), Output(stdErr: cpp));

        // Assert
        result.IsMatch.ShouldBeTrue();
    }

    // Several differences at once

    [Fact]
    public void Compare_AllThreeDiffer_ShouldReportEveryDifference()
    {
        // Act
        var result = Compare(Output("1", "STOP 2\n", 2), Output("9", "STOP 3\n", 3));

        // Assert
        result.TokenDifference.ShouldNotBeNull();
        result.ExitCodeDifference.ShouldNotBeNull();
        result.StopMessageDifference.ShouldNotBeNull();
    }

    [Fact]
    public void Compare_AllThreeDiffer_ShouldAddDiagnosticForEachDifference()
    {
        // Act
        Compare(Output("1", "STOP 2\n", 2), Output("9", "STOP 3\n", 3));

        // Assert
        _diagnostics.Select(d => d.Code).ShouldBe(
            [
                DiagnosticCodes.OutputMismatch,
                DiagnosticCodes.ExitCodeMismatch,
                DiagnosticCodes.OutputMismatch,
            ],
            ignoreOrder: true);
        _diagnostics.ShouldAllBe(d => d.Severity == Severity.Error);
    }

    private void ShouldContainSingleError(string code)
    {
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(code);
        diagnostic.Severity.ShouldBe(Severity.Error);
    }
}
