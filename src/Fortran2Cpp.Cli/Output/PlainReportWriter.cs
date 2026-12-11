using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Report;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Cli.Output;

/// <summary>
/// Output for scripts, CI and agents: one line per diagnostic (<c>Diagnostic.ToString()</c>) and per verification input
/// (<see cref="ConsoleReporter"/>). This shape is a contract (decisions, CLI #2), so it does not change without changing the decision.
/// </summary>
/// <param name="stderr">diagnostics and tool messages</param>
/// <param name="report">the verification report</param>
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
