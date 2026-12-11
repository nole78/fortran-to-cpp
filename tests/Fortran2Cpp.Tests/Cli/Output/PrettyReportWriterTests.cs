using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Cli.Output;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Comparison;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
using static Fortran2Cpp.Tests.Cli.CliTestHelpers;

namespace Fortran2Cpp.Tests.Cli.Output;

/// <summary>
/// Pretty output (issue #79): a header with severity and code, a code excerpt with <c>^</c>, <c>help</c> and <c>more</c>,
/// a verification report with symbols, and a summary. The writers are <c>StringWriter</c>s, so the output has no colors
/// (Spectre adds colors only on a terminal). Snapshots confirm the layout, and Shouldly checks confirm what matters.
/// </summary>
public sealed class PrettyReportWriterTests : IDisposable
{
    private readonly StringWriter _stderr = new();
    private readonly StringWriter _report = new();
    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c pretty ").FullName;

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    private PrettyReportWriter Writer(string sourcePath = "nema.f90") =>
        new(sourcePath, _stderr, stderrIsTerminal: false, _report, reportIsTerminal: false, noColor: false);

    private string WriteSource(string fileName, string content)
    {
        var path = Path.Combine(_workDir, fileName);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n");

    private static VerifierOutput Out(
        VerificationResult result, string input = "01_tipican.txt", ComparisonResult? comparison = null) =>
        new("14_zbir", result, input, comparison);

    // Dijagnostike

    [Fact]
    public Task WriteDiagnostics_NegativeSamples_ShouldMatchSnapshot()
    {
        // Arrange: every negative sample (except the allowed type_mismatch), as convert would show it
        var text = new System.Text.StringBuilder();
        foreach (var name in NegativeSamples())
        {
            var path = Negative(name);
            var result = Fortran2Cpp.Core.Transpiler.Run(path);

            // Act
            Writer(path).WriteDiagnostics(result.Diagnostics.Ordered());
            Writer(path).WriteTranslationSummary(result.Diagnostics, cppGenerated: result.Cpp is not null);
            text.AppendLine($"=== {name}").Append(_stderr);
            _stderr.GetStringBuilder().Clear();
        }

        // Assert
        return Verify(Normalize(text.ToString()));
    }

    [Fact]
    public void WriteDiagnostics_ArraySection_ShouldShowSourceLineAndCaretsUnderRange()
    {
        // Arrange: "    print *, v(2:4)" -> the range 2:4 is from column 16 to 18
        var path = WriteSource("array_section.f90", "program p\n    integer :: v(5)\n    v(1) = 1\n    print *, v(2:4)\nend program p\n");
        var diagnostic = new Diagnostic(Severity.Unsupported, DiagnosticCodes.UnsupportedArrayShape,
            "Array ranges (a(1:3)) are not supported in phase 1", new SourceSpan("array_section.f90", 4, 16, 4, 18));

        // Act
        Writer(path).WriteDiagnostics([diagnostic]);

        // Assert
        var lines = Normalize(_stderr.ToString()).Split('\n');
        lines[0].ShouldBe("unsupported[F2C3003]: Array ranges (a(1:3)) are not supported in phase 1");
        lines.ShouldContain("  --> array_section.f90:4:16");
        var sourceLine = lines.Single(l => l.EndsWith("    print *, v(2:4)"));
        sourceLine.ShouldStartWith(" 4 | ");
        var caretLine = lines.Single(l => l.Contains('^'));
        caretLine.IndexOf('^').ShouldBe(sourceLine.IndexOf("2:4", StringComparison.Ordinal));
        caretLine.Count(c => c == '^').ShouldBe(3);
        lines.ShouldContain("   = more: fortran2cpp explain F2C3003");
    }

    [Fact]
    public void WriteDiagnostics_SpanOverSeveralLines_ShouldShowSingleCaret()
    {
        // Arrange
        var path = WriteSource("p.f90", "a = 1 + &\n    2\n");
        var diagnostic = new Diagnostic(Severity.Error, DiagnosticCodes.TypeMismatch, "message", new SourceSpan("p.f90", 1, 5, 2, 5));

        // Act
        Writer(path).WriteDiagnostics([diagnostic]);

        // Assert
        _stderr.ToString().Count(c => c == '^').ShouldBe(1);
    }

    [Fact]
    public void WriteDiagnostics_LineNumbersWithTwoDigits_ShouldAlignGutter()
    {
        // Arrange
        var content = string.Concat(Enumerable.Range(1, 11).Select(i => i == 11 ? "x = 1\n" : "\n"));
        var path = WriteSource("p.f90", content);
        var diagnostic = new Diagnostic(Severity.Error, DiagnosticCodes.TypeMismatch, "message", new SourceSpan("p.f90", 11, 1, 11, 1));

        // Act
        Writer(path).WriteDiagnostics([diagnostic]);

        // Assert
        var lines = Normalize(_stderr.ToString()).Split('\n');
        lines.ShouldContain("   --> p.f90:11:1");
        lines.ShouldContain(" 11 | x = 1");
        lines.ShouldContain("    | ^");
    }

    [Fact]
    public void WriteDiagnostics_TabBeforeColumn_ShouldKeepTabInPaddingSoCaretAligns()
    {
        // Arrange
        var path = WriteSource("p.f90", "\tx = 1\n");
        var diagnostic = new Diagnostic(Severity.Error, DiagnosticCodes.TypeMismatch, "message", new SourceSpan("p.f90", 1, 2, 1, 2));

        // Act
        Writer(path).WriteDiagnostics([diagnostic]);

        // Assert
        Normalize(_stderr.ToString()).Split('\n').ShouldContain(" 1 | \tx = 1");
        Normalize(_stderr.ToString()).Split('\n').ShouldContain("   | \t^");
    }

    [Fact]
    public Task WriteDiagnostics_NoSpan_ShouldMatchSnapshot()
    {
        // Arrange: F2C5002 and F2C9001 have no source, and F2C5002 has a multi-line compiler message
        Diagnostic[] diagnostics =
        [
            new(Severity.Error, DiagnosticCodes.CppCompileFailed, "x.cpp:1:error: expected ';'\nx.cpp:2:error: oops", SourceSpan.None),
            new(Severity.Error, DiagnosticCodes.InternalError, "Internal tool error: boom", SourceSpan.None),
        ];

        // Act
        Writer().WriteDiagnostics(diagnostics);

        // Assert
        return Verify(Normalize(_stderr.ToString()));
    }

    [Fact]
    public void WriteDiagnostics_NoSpan_ShouldHaveNoLocationAndNoSnippet()
    {
        // Arrange
        var diagnostic = new Diagnostic(Severity.Error, DiagnosticCodes.InternalError, "boom", SourceSpan.None);

        // Act
        Writer().WriteDiagnostics([diagnostic]);

        // Assert
        _stderr.ToString().ShouldNotContain("-->");
        _stderr.ToString().ShouldNotContain("^");
        _stderr.ToString().ShouldContain("more: fortran2cpp explain F2C9001");
    }

    [Fact]
    public Task WriteDiagnostics_Info_ShouldMatchSnapshot()
    {
        // Arrange
        var path = WriteSource("p.f90", "program p\n    x = 1\nend program p\n");
        var info = new Diagnostic(Severity.Info, DiagnosticCodes.ImplicitlyTyped, "'x' is implicitly typed.", new SourceSpan("p.f90", 2, 5, 2, 5));

        // Act
        Writer(path).WriteDiagnostics([info]);

        // Assert
        return Verify(Normalize(_stderr.ToString()));
    }

    [Fact]
    public void WriteDiagnostics_Info_ShouldHaveNoSnippetButHaveHelpAndMore()
    {
        // Arrange
        var path = WriteSource("p.f90", "program p\n    x = 1\nend program p\n");
        var info = new Diagnostic(Severity.Info, DiagnosticCodes.ImplicitlyTyped, "'x' is implicitly typed.", new SourceSpan("p.f90", 2, 5, 2, 5));

        // Act
        Writer(path).WriteDiagnostics([info]);

        // Assert
        var text = _stderr.ToString();
        text.ShouldStartWith("info[F2C2003]:");
        text.ShouldNotContain("^");
        text.ShouldNotContain("x = 1");
        text.ShouldContain("= help: ");
        text.ShouldContain("= more: fortran2cpp explain F2C2003");
    }

    [Fact]
    public void WriteDiagnostics_SourceFileMissing_ShouldOmitSnippetButKeepHeaderAndLocation()
    {
        // Arrange
        var diagnostic = new Diagnostic(Severity.Error, DiagnosticCodes.SyntaxError, "bad", new SourceSpan("nema.f90", 3, 2, 3, 2));

        // Act
        Writer(Path.Combine(_workDir, "nema.f90")).WriteDiagnostics([diagnostic]);

        // Assert
        var text = _stderr.ToString();
        text.ShouldStartWith("error[F2C1001]: bad");
        text.ShouldContain("--> nema.f90:3:2");
        text.ShouldNotContain("^");
    }

    [Fact]
    public void WriteDiagnostics_LineBeyondEndOfFile_ShouldOmitSnippet()
    {
        // Arrange
        var path = WriteSource("p.f90", "x = 1\n");
        var diagnostic = new Diagnostic(Severity.Error, DiagnosticCodes.SyntaxError, "bad", new SourceSpan("p.f90", 9, 1, 9, 1));

        // Act
        Writer(path).WriteDiagnostics([diagnostic]);

        // Assert
        _stderr.ToString().ShouldNotContain("^");
    }

    [Fact]
    public void WriteDiagnostics_MessageWithBrackets_ShouldPrintThemLiterally()
    {
        // Arrange: Spectre markup must not swallow or break [ ]
        var diagnostic = new Diagnostic(Severity.Error, DiagnosticCodes.SyntaxError, "Expected [x] but found [/]", SourceSpan.None);

        // Act
        Writer().WriteDiagnostics([diagnostic]);

        // Assert
        _stderr.ToString().ShouldContain("Expected [x] but found [/]");
    }

    [Fact]
    public void WriteDiagnostics_NotATerminal_ShouldNotContainEscapeCodes()
    {
        // Arrange
        var diagnostic = new Diagnostic(Severity.Error, DiagnosticCodes.SyntaxError, "bad", SourceSpan.None);

        // Act
        Writer().WriteDiagnostics([diagnostic]);

        // Assert
        _stderr.ToString().ShouldNotContain("\u001b");
    }

    [Fact]
    public void WriteDiagnostics_LongSourceLine_ShouldNotBeWrapped()
    {
        // Arrange
        var longLine = "    x = " + string.Join(" + ", Enumerable.Repeat("12345", 30));
        var path = WriteSource("p.f90", longLine + "\n");
        var diagnostic = new Diagnostic(Severity.Error, DiagnosticCodes.SyntaxError, "bad", new SourceSpan("p.f90", 1, 5, 1, 5));

        // Act
        Writer(path).WriteDiagnostics([diagnostic]);

        // Assert
        _stderr.ToString().ShouldContain(" 1 | " + longLine + "\n".TrimEnd());
    }

    // Wrapping at a given width: the continuation is indented under the start of the text

    private PrettyReportWriter NarrowWriter(int width) =>
        new("nema.f90", _stderr, stderrIsTerminal: false, _report, reportIsTerminal: false, noColor: false, width);

    [Fact]
    public Task WriteDiagnostics_NarrowConsole_ShouldMatchSnapshot()
    {
        // Arrange: a long help, a two-line message and a summary that do not fit in 60 columns
        var bag = new DiagnosticBag();
        bag.Unsupported(DiagnosticCodes.UnsupportedArrayShape,
            "Arrays whose rang is greater that 2 are not supported currently, so the declaration is skipped", SourceSpan.None);
        var writer = NarrowWriter(60);

        // Act
        writer.WriteDiagnostics(bag.Ordered());
        writer.WriteTranslationSummary(bag, cppGenerated: false);
        writer.WriteVerificationSummary(
            [Out(VerificationResult.Mismatch)], ExitCode.VerificationFailed, "build/fortran2cpp-abcdefgh/very/long/folder");

        // Assert
        return Verify(Normalize(_stderr.ToString() + _report));
    }

    [Fact]
    public void WriteDiagnostics_HelpLongerThanWidth_ShouldIndentContinuationUnderHelpText()
    {
        // Arrange
        var diagnostic = new Diagnostic(Severity.Unsupported, DiagnosticCodes.UnsupportedArrayShape, "short", SourceSpan.None);

        // Act
        NarrowWriter(60).WriteDiagnostics([diagnostic]);

        // Assert
        var lines = Normalize(_stderr.ToString()).Split('\n');
        var helpIndex = Array.FindIndex(lines, l => l.Contains("= help: "));
        var textColumn = lines[helpIndex].IndexOf("help: ", StringComparison.Ordinal) + "help: ".Length;
        lines[helpIndex].Length.ShouldBeLessThanOrEqualTo(60);
        var continuation = lines[helpIndex + 1];
        continuation.ShouldStartWith(new string(' ', textColumn));
        continuation.Trim().ShouldNotBeEmpty();
        lines.Where(l => l.Length > 0).ShouldAllBe(l => l.Length <= 60);
    }

    [Fact]
    public void WriteDiagnostics_ContinuationLineOfEveryRow_ShouldNeverStartAtColumnZero()
    {
        // Arrange
        var bag = new DiagnosticBag();
        bag.Error(DiagnosticCodes.SyntaxError, "a very long message that is going to be wrapped on a narrow console", SourceSpan.None);
        var writer = NarrowWriter(40);

        // Act
        writer.WriteDiagnostics(bag.Ordered());
        writer.WriteTranslationSummary(bag, cppGenerated: false);

        // Assert: lines that start at column 0 are only beginnings (the header and the summary)
        var starts = Normalize(_stderr.ToString()).Split('\n').Where(l => l.Length > 0 && l[0] != ' ').ToArray();
        starts.Length.ShouldBe(2);
        starts[0].ShouldStartWith("error[F2C1001]: ");
        starts[1].ShouldStartWith("Translation: ");
    }

    // Translation summary

    [Fact]
    public void WriteTranslationSummary_ErrorsAndUnsupported_ShouldCountAndSayNoCppWasGenerated()
    {
        // Arrange
        var bag = new DiagnosticBag();
        bag.Error(DiagnosticCodes.SyntaxError, "a", SourceSpan.None);
        bag.Unsupported(DiagnosticCodes.UnsupportedStatement, "b", SourceSpan.None);
        bag.Unsupported(DiagnosticCodes.UnsupportedStatement, "c", SourceSpan.None);
        bag.Warning(DiagnosticCodes.LossyConversion, "d", SourceSpan.None);

        // Act
        Writer().WriteTranslationSummary(bag, cppGenerated: false);

        // Assert
        Normalize(_stderr.ToString()).ShouldBe("Translation: 1 error, 2 unsupported, 1 warning, no C++ generated (exit code 2: translation failed)\n");
    }

    [Fact]
    public void WriteTranslationSummary_OnlyWarnings_ShouldSayCppWasGeneratedWithoutExitCode()
    {
        // Arrange
        var bag = new DiagnosticBag();
        bag.Warning(DiagnosticCodes.LossyConversion, "d", SourceSpan.None);

        // Act
        Writer().WriteTranslationSummary(bag, cppGenerated: true);

        // Assert
        Normalize(_stderr.ToString()).ShouldBe("Translation: 0 errors, 0 unsupported, 1 warning, C++ generated\n");
    }

    [Fact]
    public void WriteTranslationSummary_CleanTranslation_ShouldWriteNothing()
    {
        // Arrange
        var bag = new DiagnosticBag();
        bag.Info(DiagnosticCodes.ImplicitlyTyped, "x", SourceSpan.None);

        // Act
        Writer().WriteTranslationSummary(bag, cppGenerated: true);

        // Assert
        _stderr.ToString().ShouldBeEmpty();
    }

    // Verification report

    private static List<VerifierOutput> MixedOutputs() =>
    [
        Out(VerificationResult.Match, "01_tipican.txt"),
        Out(VerificationResult.Mismatch, "02_los_unos.txt", new ComparisonResult(
            new TokenDifference(3, "5", "6"), new ExitCodeDifference(0, 1), new StopMessageDifference("done", null))),
        Out(VerificationResult.BuildFailed, "03_build.txt"),
        Out(VerificationResult.Timeout, "04_spor.txt"),
        Out(VerificationResult.RunFailed, "05_pad.txt"),
        new("14_zbir", VerificationResult.Match, null, null),
    ];

    [Fact]
    public Task WriteVerification_AllResults_ShouldMatchSnapshot()
    {
        // Act
        Writer().WriteVerification(MixedOutputs());

        // Assert
        return Verify(Normalize(_report.ToString()));
    }

    [Fact]
    public void WriteVerification_Mismatch_ShouldIndentFirstDifferenceUnderItsInput()
    {
        // Arrange
        var outputs = new List<VerifierOutput> { MixedOutputs()[1] };

        // Act
        Writer().WriteVerification(outputs);

        // Assert
        var lines = Normalize(_report.ToString()).Split('\n');
        var inputLine = Array.FindIndex(lines, l => l.Contains("02_los_unos.txt"));
        lines[inputLine].ShouldContain("Mismatch");
        lines[inputLine + 1].ShouldBe("      stdout, token 3: expected \"5\", actual \"6\"");
        lines[inputLine + 2].ShouldBe("      exit code: expected 0, actual 1");
        lines[inputLine + 3].ShouldBe("      stop message: expected \"done\", actual (none)");
    }

    [Fact]
    public void WriteVerification_Results_ShouldUseSymbolPerResult()
    {
        // Act
        Writer().WriteVerification(MixedOutputs());

        // Assert
        var lines = Normalize(_report.ToString()).Split('\n');
        lines.Single(l => l.Contains("01_tipican.txt")).ShouldContain("✔");
        lines.Single(l => l.Contains("02_los_unos.txt")).ShouldContain("✘");
        lines.Single(l => l.Contains("03_build.txt")).ShouldContain("✘");
        lines.Single(l => l.Contains("05_pad.txt")).ShouldContain("✘");
        lines.Single(l => l.Contains("04_spor.txt")).ShouldContain("!");
    }

    [Fact]
    public void WriteVerification_ShouldNotUseThePlainReporterFormat()
    {
        // Act
        Writer().WriteVerification(MixedOutputs());

        // Assert
        _report.ToString().ShouldNotContain("[Match]");
        _report.ToString().ShouldStartWith("Verification: 14_zbir");
    }

    // Verification summary

    [Theory]
    [InlineData(ExitCode.VerificationFailed, "/tmp/fortran2cpp-abc", "Summary: 2/6 inputs match, build files kept in /tmp/fortran2cpp-abc (exit code 3: output differs from gfortran)")]
    [InlineData(ExitCode.BuildFailed, null, "Summary: 2/6 inputs match (exit code 4: build failed)")]
    [InlineData(ExitCode.Timeout, null, "Summary: 2/6 inputs match (exit code 5: timeout)")]
    public void WriteVerificationSummary_Failure_ShouldShowCountExitCodeMeaningAndKeptFolder(ExitCode exit, string? kept, string expected)
    {
        // Act
        Writer().WriteVerificationSummary(MixedOutputs().Take(6).ToList(), exit, kept);

        // Assert
        Normalize(_report.ToString()).ShouldBe(expected + "\n");
    }

    [Fact]
    public Task WriteVerificationSummary_AllMatch_ShouldMatchSnapshot()
    {
        // Arrange
        List<VerifierOutput> outputs = [Out(VerificationResult.Match, "a.txt"), Out(VerificationResult.Match, "b.txt")];

        // Act
        Writer().WriteVerificationSummary(outputs, ExitCode.Success, keptFolder: null);

        // Assert
        return Verify(Normalize(_report.ToString()));
    }
}
