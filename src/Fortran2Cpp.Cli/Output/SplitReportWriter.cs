using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Cli.Output;

/// <summary>
/// Kad su stderr i izlaz izveštaja različiti (npr. <c>verify</c> sa stdout-om u terminalu a stderr-om u fajlu),
/// svaki deo ispisa bira oblik prema svom izlazu (<see cref="OutputStyle.Auto"/>).
/// </summary>
/// <param name="diagnosticsPart">piše dijagnostike prevoda i sažetak prevoda</param>
/// <param name="verificationPart">piše izveštaj provere i njen sažetak</param>
public sealed class SplitReportWriter(IReportWriter diagnosticsPart, IReportWriter verificationPart) : IReportWriter
{
    public void WriteDiagnostics(IEnumerable<Diagnostic> diagnostics) => diagnosticsPart.WriteDiagnostics(diagnostics);

    public void WriteTranslationSummary(DiagnosticBag bag, bool cppGenerated) =>
        diagnosticsPart.WriteTranslationSummary(bag, cppGenerated);

    public void WriteVerification(IReadOnlyList<VerifierOutput> outputs) => verificationPart.WriteVerification(outputs);

    public void WriteVerificationSummary(IReadOnlyList<VerifierOutput> outputs, ExitCode exitCode, string? keptFolder) =>
        verificationPart.WriteVerificationSummary(outputs, exitCode, keptFolder);
}
