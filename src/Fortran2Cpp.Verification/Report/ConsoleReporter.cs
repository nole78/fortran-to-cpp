using Fortran2Cpp.Verification.Comparison;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Verification.Report;

public class ConsoleReporter(
    TextWriter textWriter)
{
    /// <summary>
    /// Ispisuje jedan red <c>[Rezultat] ime uzorka | input: ulaz.txt</c>, a za razliku i redove sa prvom
    /// razlikom u stdout-u, izlaznom kodu i <c>STOP</c> poruci.
    /// </summary>
    /// <remarks>
    /// Sam ne baca izuzetke za ispravan <paramref name="verifierOutput"/>; <c>null</c> daje <c>NullReferenceException</c>.
    /// Izuzetak može da dođe samo iz writer-a iz konstruktora (<c>IOException</c> ako izlaz ne može da se upiše,
    /// <c>ObjectDisposedException</c> ako je writer zatvoren).
    /// Ne boji ispis: boje daje samo lep ispis u CLI-u (odluke, „Čitljiv ispis i <c>explain</c> (#79)”), nad istim writer-om.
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