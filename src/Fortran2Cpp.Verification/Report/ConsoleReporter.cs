using Fortran2Cpp.Verification.Comparison;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Verification.Report;

public class ConsoleReporter(
    TextWriter textWriter)
{
    /// <summary>
    /// Prints one line <c>[Result] sample name | input: input.txt</c>, and for a mismatch also lines with the first
    /// difference in stdout, the exit code and the <c>STOP</c> message.
    /// </summary>
    /// <remarks>
    /// Does not throw for a valid <paramref name="verifierOutput"/>; <c>null</c> gives a <c>NullReferenceException</c>.
    /// An exception can come only from the writer passed to the constructor (<c>IOException</c> if the output cannot be written,
    /// <c>ObjectDisposedException</c> if the writer is closed).
    /// Does not color the output: colors come only from the pretty CLI output (decisions, "Readable output and <c>explain</c> (#79)"), over the same writer.
    /// </remarks>
    public void Report(VerifierOutput verifierOutput)
    {
        var message = $"{verifierOutput.SampleName} ";
        if (verifierOutput.InputFileName is not null)
            message += $"| input: {verifierOutput.InputFileName}";
        if(verifierOutput.ComparisonResult is not null)
            message += GetFormatedComparisonResult(verifierOutput.ComparisonResult);
        
        textWriter.WriteLine($"[{verifierOutput.Result}] {message}");
    }

    private static string GetFormatedComparisonResult(ComparisonResult comparisonResult)
    {
        var formatedResult = "";
        if (comparisonResult.TokenDifference is not null)
        {
            var tokenDiff= comparisonResult.TokenDifference;
            formatedResult += $"\n\tstdout, token {tokenDiff.TokenIdx}: " +
                              "expected: " + (tokenDiff.ExpectedToken is null
                                  ? "(none)"
                                  : $"\"{tokenDiff.ExpectedToken}\"") +
                              ", actual: " +
                              (tokenDiff.ActualToken is null ? "(none)" : $"\"{tokenDiff.ActualToken}\"");
        }

        if (comparisonResult.ExitCodeDifference is not null)
        {
            var exitCodeDiff = comparisonResult.ExitCodeDifference;
            formatedResult += $"\n\texit code: " +
                              $"expected: \"{exitCodeDiff.ExpectedExitCode}\"" +
                              $", actual: \"{exitCodeDiff.ActualExitCode}\"";
        }

        if (comparisonResult.StopMessageDifference is not null)
        {
            var stopMessageDiff = comparisonResult.StopMessageDifference;
            formatedResult += $"\n\tstop message: " +
                              "expected: " + (stopMessageDiff.ExpectedMessage is null
                                  ? "(none)"
                                  : $"\"{stopMessageDiff.ExpectedMessage}\"") +
                              ", actual: " + (stopMessageDiff.ActualMessage is null
                                  ? "(none)"
                                  : $"\"{stopMessageDiff.ActualMessage}\"");
        }

        return formatedResult;
    }
}