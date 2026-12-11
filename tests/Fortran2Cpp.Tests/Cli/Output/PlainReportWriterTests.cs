using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Cli.Output;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Comparison;
using Fortran2Cpp.Verification.Report;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;

namespace Fortran2Cpp.Tests.Cli.Output;

/// <summary>
/// <c>plain</c> is the contract for scripts, CI and agents (<c>docs/decisions.md</c>, CLI #2): the same lines as before
/// issue #79, on the same outputs.
/// </summary>
public sealed class PlainReportWriterTests
{
    private readonly StringWriter _stderr = new();
    private readonly StringWriter _report = new();

    private PlainReportWriter Writer() => new(_stderr, _report);

    [Fact]
    public void WriteDiagnostics_Diagnostics_ShouldWriteOneToStringLineEachOnStderr()
    {
        // Arrange
        Diagnostic[] diagnostics =
        [
            new(Severity.Error, DiagnosticCodes.SyntaxError, "bad", new SourceSpan("a.f90", 2, 3, 2, 4)),
            new(Severity.Info, DiagnosticCodes.ImplicitlyTyped, "x", SourceSpan.None),
        ];

        // Act
        Writer().WriteDiagnostics(diagnostics);

        // Assert
        _stderr.ToString().ShouldBe(string.Concat(diagnostics.Select(d => d + Environment.NewLine)));
        _report.ToString().ShouldBeEmpty();
    }

    [Fact]
    public void WriteTranslationSummary_AnyResult_ShouldWriteNothing()
    {
        // Arrange
        var bag = new DiagnosticBag();
        bag.Error(DiagnosticCodes.SyntaxError, "bad", SourceSpan.None);

        // Act
        Writer().WriteTranslationSummary(bag, cppGenerated: false);

        // Assert
        _stderr.ToString().ShouldBeEmpty();
        _report.ToString().ShouldBeEmpty();
    }

    [Fact]
    public void WriteVerification_Outputs_ShouldWriteWhatConsoleReporterWritesOnReportWriter()
    {
        // Arrange
        List<VerifierOutput> outputs =
        [
            new("s", VerificationResult.Match, "a.txt", null),
            new("s", VerificationResult.Mismatch, "b.txt", new ComparisonResult(new TokenDifference(1, "1", "2"), null, null)),
        ];
        var expected = new StringWriter();
        var reporter = new ConsoleReporter(expected);
        foreach (var output in outputs)
            reporter.Report(output);

        // Act
        Writer().WriteVerification(outputs);

        // Assert
        _report.ToString().ShouldBe(expected.ToString());
        _stderr.ToString().ShouldBeEmpty();
    }

    [Fact]
    public void WriteVerificationSummary_KeptFolder_ShouldWriteBuildFilesKeptLineOnStderr()
    {
        // Act
        Writer().WriteVerificationSummary([], ExitCode.VerificationFailed, "/tmp/fortran2cpp-x");

        // Assert
        _stderr.ToString().ShouldBe($"Build files kept in: /tmp/fortran2cpp-x{Environment.NewLine}");
        _report.ToString().ShouldBeEmpty();
    }

    [Fact]
    public void WriteVerificationSummary_NoKeptFolder_ShouldWriteNothing()
    {
        // Act
        Writer().WriteVerificationSummary([], ExitCode.Success, keptFolder: null);

        // Assert
        _stderr.ToString().ShouldBeEmpty();
        _report.ToString().ShouldBeEmpty();
    }
}
