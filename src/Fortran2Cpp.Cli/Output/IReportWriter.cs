using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Cli.Output;

/// <summary>
/// Ispis dijagnostika i izveštaja provere. Dijagnostike i poruke alata idu na stderr, a izveštaj provere na
/// pisač izveštaja (stdout kod <c>verify</c>, stderr kod <c>convert</c>; odluke, CLI #2 i „<c>convert</c> sa proverom” #5).
/// Kanali se ne menjaju, menja se samo oblik ispisa (<see cref="OutputStyle"/>).
/// </summary>
public interface IReportWriter
{
    /// <summary>Dijagnostike prevoda ili provere, redom kojim su date.</summary>
    void WriteDiagnostics(IEnumerable<Diagnostic> diagnostics);

    /// <summary>Sažetak prevoda; <c>plain</c> ne piše ništa.</summary>
    /// <param name="diagnostics">sve dijagnostike prevoda</param>
    /// <param name="cppGenerated"><c>false</c> kad prevod nije dao C++ (izlazni kod 2)</param>
    void WriteTranslationSummary(DiagnosticBag diagnostics, bool cppGenerated);

    /// <summary>Izveštaj provere: rezultat svakog ulaza i prva razlika.</summary>
    void WriteVerification(IReadOnlyList<VerifierOutput> outputs);

    /// <summary>Kraj provere: sažetak (<c>pretty</c>) ili samo putanja zadržanog foldera (<c>plain</c>).</summary>
    /// <param name="outputs">rezultati svih ulaza</param>
    /// <param name="exitCode">izlazni kod provere (CLI #1)</param>
    /// <param name="keptFolder">privremeni folder koji je ostao za pregled, ili <c>null</c> ako je obrisan</param>
    void WriteVerificationSummary(IReadOnlyList<VerifierOutput> outputs, ExitCode exitCode, string? keptFolder);
}
