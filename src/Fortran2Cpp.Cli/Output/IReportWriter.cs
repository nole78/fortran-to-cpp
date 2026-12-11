using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Cli.Output;

/// <summary>
/// Output of diagnostics and the verification report. Diagnostics and tool messages go to stderr, and the verification report to
/// the report writer (stdout for <c>verify</c>, stderr for <c>convert</c>; decisions, CLI #2 and "<c>convert</c> with verification" #5).
/// The channels do not change; only the shape of the output does (<see cref="OutputStyle"/>).
/// </summary>
public interface IReportWriter
{
    /// <summary>Translation or verification diagnostics, in the order given.</summary>
    void WriteDiagnostics(IEnumerable<Diagnostic> diagnostics);

    /// <summary>The translation summary; <c>plain</c> writes nothing.</summary>
    /// <param name="diagnostics">all translation diagnostics</param>
    /// <param name="cppGenerated"><c>false</c> when the translation produced no C++ (exit code 2)</param>
    void WriteTranslationSummary(DiagnosticBag diagnostics, bool cppGenerated);

    /// <summary>The verification report: the result of every input and the first difference.</summary>
    void WriteVerification(IReadOnlyList<VerifierOutput> outputs);

    /// <summary>The end of verification: a summary (<c>pretty</c>) or just the path of the kept folder (<c>plain</c>).</summary>
    /// <param name="outputs">the results of all inputs</param>
    /// <param name="exitCode">the verification exit code (CLI #1)</param>
    /// <param name="keptFolder">the temp folder kept for inspection, or <c>null</c> if it was deleted</param>
    void WriteVerificationSummary(IReadOnlyList<VerifierOutput> outputs, ExitCode exitCode, string? keptFolder);
}
