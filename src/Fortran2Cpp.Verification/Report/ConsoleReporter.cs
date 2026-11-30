using Fortran2Cpp.Verification.Comparison;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Verification.Report;

public class ConsoleReporter(
    TextWriter textWriter)
{
    private const ConsoleColor MatchColor = ConsoleColor.Green;
    private const ConsoleColor TimeoutColor = ConsoleColor.Yellow;
    private const ConsoleColor ErrorColor = ConsoleColor.Red;

    public void Report(VerifierOutput verifierOutput)
    {
        var message = $"{verifierOutput.SampleName} ";
        if (verifierOutput.InputFileName is not null)
            message += $"| input: {verifierOutput.InputFileName}";
        if(verifierOutput.ComparisonResult is not null)
            message += GetFormatedComparisonResult(verifierOutput.ComparisonResult);
        
        switch (verifierOutput.Result)
        {
            case VerificationResult.Match:
                WriteReport(verifierOutput.Result, message, MatchColor);
                break;
            case VerificationResult.Timeout:
                WriteReport(verifierOutput.Result, message, TimeoutColor);
                break;
            default:
                WriteReport(verifierOutput.Result, message, ErrorColor);
                break;
        }
    }

    private void WriteReport(VerificationResult result, string message, ConsoleColor color)
    {
        Console.ForegroundColor = color;
        textWriter.Write($"[{result}] ");
        Console.ResetColor();
        textWriter.WriteLine(message);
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
                              (tokenDiff.ActualToken is null ? "(none)" : $"\"{tokenDiff.ActualToken}\", ");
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
                                  : $"\"{stopMessageDiff.ExpectedMessage}\", ") +
                              ", actual: " + (stopMessageDiff.ActualMessage is null
                                  ? "(none)"
                                  : $"\"{stopMessageDiff.ActualMessage}\", ");
        }

        return formatedResult;
    }
}