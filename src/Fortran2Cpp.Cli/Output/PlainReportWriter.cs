using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Report;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Cli.Output;

/// <summary>
/// Ispis za skripte, CI i agente: jedan red po dijagnostici (<c>Diagnostic.ToString()</c>) i po ulazu provere
/// (<see cref="ConsoleReporter"/>). Ovaj oblik je ugovor (odluke, CLI #2), pa se ne menja bez izmene odluke.
/// </summary>
/// <param name="stderr">dijagnostike i poruke alata</param>
/// <param name="report">izveštaj provere</param>
public sealed class PlainReportWriter(TextWriter stderr, TextWriter report) : IReportWriter
{
    public void WriteDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
            stderr.WriteLine(diagnostic);
    }

    public void WriteTranslationSummary(DiagnosticBag diagnostics, bool cppGenerated)
    {
    }

    public void WriteVerification(IReadOnlyList<VerifierOutput> outputs)
    {
        var reporter = new ConsoleReporter(report);
        foreach (var output in outputs)
            reporter.Report(output);
    }

    public void WriteVerificationSummary(IReadOnlyList<VerifierOutput> outputs, ExitCode exitCode, string? keptFolder)
    {
        if (keptFolder is not null)
            stderr.WriteLine($"Build files kept in: {keptFolder}");
    }
}
