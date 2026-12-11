using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Cli.Output;

/// <summary>
/// When stderr and the report output differ (e.g. <c>verify</c> with stdout on a terminal and stderr in a file),
/// each part of the output chooses its shape based on its own output (<see cref="OutputStyle.Auto"/>).
/// </summary>
/// <param name="diagnosticsPart">writes the translation diagnostics and the translation summary</param>
/// <param name="verificationPart">writes the verification report and its summary</param>
public sealed class SplitReportWriter(IReportWriter diagnosticsPart, IReportWriter verificationPart) : IReportWriter
{
    public void WriteDiagnostics(IEnumerable<Diagnostic> diagnostics) => diagnosticsPart.WriteDiagnostics(diagnostics);

    public void WriteTranslationSummary(DiagnosticBag bag, bool cppGenerated) =>
        diagnosticsPart.WriteTranslationSummary(bag, cppGenerated);

    public void WriteVerification(IReadOnlyList<VerifierOutput> outputs) => verificationPart.WriteVerification(outputs);

    public void WriteVerificationSummary(IReadOnlyList<VerifierOutput> outputs, ExitCode exitCode, string? keptFolder) =>
        verificationPart.WriteVerificationSummary(outputs, exitCode, keptFolder);
}
