using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;

namespace Fortran2Cpp.Verification.Comparison;

public class OutputComparer(
    DiagnosticBag diagnostics)
{
    public ComparisonResult Compare(ProgramOutput outputFortran, ProgramOutput outputCpp)
    {
        var tokenDifference = CompareTokens(outputFortran.StdOut, outputCpp.StdOut);
        if(tokenDifference is not null)
            diagnostics.Error(DiagnosticCodes.OutputMismatch, $"{tokenDifference.TokenIdx};expected->{tokenDifference.ExpectedToken};actual->{tokenDifference.ActualToken}", SourceSpan.None);
        
        var exitCodeDifference = CompareOutputExitCodes(outputFortran.ExitCode, outputCpp.ExitCode);
        if(exitCodeDifference is not null)
            diagnostics.Error(DiagnosticCodes.ExitCodeMismatch, $"expected->{exitCodeDifference.ExpectedExitCode};actual->{exitCodeDifference.ActualExitCode}", SourceSpan.None);
        
        var stopMessageDifference = CompareOutputStopMessages(outputFortran.StdErr, outputCpp.StdErr);
        if(stopMessageDifference is not null)
            diagnostics.Error(DiagnosticCodes.OutputMismatch, $"expected->{stopMessageDifference.ExpectedMessage};actual->{stopMessageDifference.ActualMessage}", SourceSpan.None);
        
        return new ComparisonResult(tokenDifference, exitCodeDifference, stopMessageDifference);
    }

    #region Helpers
    /// <summary>
    /// Compares two outputs token by token. Tokens are separated by any whitespace,
    /// so differences in spacing and line breaks are ignored.
    /// </summary>
    /// <param name="expectedOutput">Output of the Fortran program.</param>
    /// <param name="actualOutput">Output of the C++ program.</param>
    /// <returns>
    /// <c>null</c> if all tokens match; otherwise the first difference, with its zero-based token index.
    /// When one output has fewer tokens, the missing token is <c>null</c>.
    /// </returns>
    private static TokenDifference? CompareTokens(string expectedOutput, string actualOutput)
    {
        var expectedTokens = expectedOutput.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        var actualTokens = actualOutput.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);

        var minLength  = Math.Min(expectedTokens.Length, actualTokens.Length);

        for (var i = 0; i < minLength; i++)
        {
            if(!expectedTokens[i].Equals(actualTokens[i], StringComparison.Ordinal))
                return new TokenDifference(i, expectedTokens[i], actualTokens[i]);
        }
        
        if(expectedTokens.Length < actualTokens.Length)
            return new TokenDifference(minLength, null, actualTokens[minLength]);
        return expectedTokens.Length > actualTokens.Length ? 
            new TokenDifference(minLength, expectedTokens[minLength], null) : null;
    }

    private static ExitCodeDifference? CompareOutputExitCodes(int expectedExitCode, int actualExitCode)
    {
        return expectedExitCode != actualExitCode ? 
            new ExitCodeDifference(expectedExitCode, actualExitCode) : null;
    }

    private static StopMessageDifference? CompareOutputStopMessages(string expectedStdErr, string actualStdErr)
    {
        var expectedStopMessages = GetStopMessage(expectedStdErr);
        var actualStopMessages = GetStopMessage(actualStdErr);
        
        return expectedStopMessages == actualStopMessages ? 
            null : new StopMessageDifference(expectedStopMessages, actualStopMessages);
    }

    private static string? GetStopMessage(ReadOnlySpan<char> stdErr)
    {
        foreach (var line in stdErr.EnumerateLines())
        {
            if (line.StartsWith("STOP", StringComparison.Ordinal))
            {
                return line.ToString();
            }
        }
        return null;
    }
    #endregion
}