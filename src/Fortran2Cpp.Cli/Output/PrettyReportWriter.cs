using System.Text;
using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Comparison;
using Fortran2Cpp.Verification.Verifying;
using Spectre.Console;

namespace Fortran2Cpp.Cli.Output;

/// <summary>
/// Output for a person at a terminal: a code snippet with <c>^</c>, a hint (<c>help</c>), a pointer to <c>explain</c>,
/// the verification report with symbols, and a summary. Everything is deterministic and model-free (decisions, "Readable output and <c>explain</c> (#79)").
/// Colors come from Spectre.Console over the writers passed in, not over the real console.
/// </summary>
public sealed class PrettyReportWriter : IReportWriter
{
    // The width for an output that is not a terminal (tests, redirected output with --style pretty): no wrapping of the code snippet
    private const int NonTerminalWidth = 10_000;

    private readonly IAnsiConsole _stderr;
    private readonly IAnsiConsole _report;
    private readonly string _sourcePath;
    private readonly Dictionary<string, string[]?> _sourceLines = new(StringComparer.Ordinal);

    /// <param name="sourcePath">the path to the Fortran file; <c>SourceSpan.File</c> is only the file name, so the source for the snippet is read from here</param>
    /// <param name="stderr">diagnostics and tool messages</param>
    /// <param name="stderrIsTerminal">colors and wrapping to the terminal width only when <c>true</c></param>
    /// <param name="report">the verification report</param>
    /// <param name="reportIsTerminal">the same for the report</param>
    /// <param name="noColor"><c>NO_COLOR</c>: no colors, even on a terminal</param>
    /// <param name="width">a fixed console width (wrapping tests); without it the terminal width is used</param>
    public PrettyReportWriter(string sourcePath, TextWriter stderr, bool stderrIsTerminal, TextWriter report, bool reportIsTerminal, bool noColor, int? width = null)
    {
        _sourcePath = sourcePath;
        _stderr = CreateConsole(stderr, stderrIsTerminal && !noColor, stderrIsTerminal, width);
        _report = ReferenceEquals(stderr, report)
            ? _stderr
            : CreateConsole(report, reportIsTerminal && !noColor, reportIsTerminal, width);
    }

    private static IAnsiConsole CreateConsole(TextWriter writer, bool colors, bool isTerminal, int? width)
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer),
            Ansi = colors ? AnsiSupport.Detect : AnsiSupport.No,
            ColorSystem = colors ? ColorSystemSupport.Detect : ColorSystemSupport.NoColors,
            Interactive = InteractionSupport.No,
            // No extras for known CI systems (e.g. GitHub Actions), which would turn on ANSI codes despite Ansi = No
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
        });
        if (width is not null)
            console.Profile.Width = width.Value;
        else if (!isTerminal)
            console.Profile.Width = NonTerminalWidth;
        return console;
    }

    // ----- dijagnostike -----

    public void WriteDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
            WriteDiagnostic(diagnostic);
    }

    private void WriteDiagnostic(Diagnostic diagnostic)
    {
        var console = _stderr;
        var severity = diagnostic.Severity.ToString().ToLowerInvariant();
        var color = SeverityColor(diagnostic.Severity);
        var span = diagnostic.Span;
        var explanation = DiagnosticExplanations.TryGet(diagnostic.Code);

        var snippet = diagnostic.Severity == Severity.Info ? null : GetSnippet(span);
        var lineNumber = span.IsNone ? 1 : span.StartLine;
        var margin = new string(' ', lineNumber.ToString().Length + 1);

        WriteHanging(console, $"[{color} bold]{severity}[[{Esc(diagnostic.Code)}]][/][bold]: [/]", diagnostic.Message, "bold");

        if (!span.IsNone)
            console.MarkupLine($"{margin}[blue]-->[/] {Esc(span.ToString())}");

        if (snippet is not null)
        {
            console.MarkupLine($"{margin} [blue]|[/]");
            console.MarkupLine($"[blue] {span.StartLine} |[/] {Esc(snippet.Line)}");
            console.MarkupLine($"{margin} [blue]|[/] {Esc(snippet.Padding)}[{color} bold]{new string('^', snippet.CaretCount)}[/]");
        }

        if (explanation?.Help is not null)
            WriteHanging(console, $"{margin} [blue]=[/] [bold]help[/]: ", explanation.Help);
        if (explanation is not null)
            WriteHanging(console, $"{margin} [blue]=[/] [bold]more[/]: ", $"fortran2cpp explain {diagnostic.Code}");

        console.WriteLine();
    }

    private sealed record Snippet(string Line, string Padding, int CaretCount);

    // The source line and the position of ^; null when there is no span or the source cannot be read (e.g. F2C5xxx)
    private Snippet? GetSnippet(SourceSpan span)
    {
        if (span.IsNone)
            return null;

        var lines = GetSourceLines(span.File);
        if (lines is null || span.StartLine < 1 || span.StartLine > lines.Length)
            return null;

        var line = lines[span.StartLine - 1];
        var startColumn = Math.Clamp(span.StartColumn, 1, line.Length + 1);

        // Tabs stay in the whitespace before ^, so ^ lines up with the code in the terminal
        var padding = new StringBuilder();
        foreach (var ch in line.AsSpan(0, startColumn - 1))
            padding.Append(ch == '\t' ? '\t' : ' ');

        // Columns are counted over the whole line; for an expression over several lines there is a single ^
        var caretCount = span.EndLine == span.StartLine
            ? Math.Max(1, Math.Min(span.EndColumn, line.Length) - startColumn + 1)
            : 1;

        return new Snippet(line, padding.ToString(), caretCount);
    }

    // The source is read once per file (the scope is a single file, decisions, "Scope for the final week")
    private string[]? GetSourceLines(string file)
    {
        if (_sourceLines.TryGetValue(file, out var cached))
            return cached;

        string[]? lines = null;
        try
        {
            // The span carries only the file name (Transpiler.Run), and the scope is a single file
            var path = file == Path.GetFileName(_sourcePath) ? _sourcePath : file;
            if (File.Exists(path))
                lines = File.ReadAllLines(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Without a snippet the output is still readable; the message and the position are in the header
        }

        _sourceLines[file] = lines;
        return lines;
    }

    public void WriteTranslationSummary(DiagnosticBag diagnostics, bool cppGenerated)
    {
        var errors = diagnostics.Count(d => d.Severity == Severity.Error);
        var unsupported = diagnostics.Count(d => d.Severity == Severity.Unsupported);
        var warnings = diagnostics.Count(d => d.Severity == Severity.Warning);

        // A clean translation gets no summary, so the output does not repeat what the exit code already says
        if (errors + unsupported + warnings == 0 && cppGenerated)
            return;

        var parts = new List<string>
        {
            Count(errors, "error"),
            Count(unsupported, "unsupported"),
            Count(warnings, "warning"),
            cppGenerated ? "C++ generated" : "no C++ generated"
        };
        var text = $"Translation: {string.Join(", ", parts)}";
        if (!cppGenerated)
            text += $" (exit code {(int)ExitCode.TranslationFailed}: {Meaning(ExitCode.TranslationFailed)})";

        var color = cppGenerated ? (warnings > 0 ? "yellow" : "green") : "red";
        WriteHanging(_stderr, $"[{color} bold]Translation: [/]", text["Translation: ".Length..], $"{color} bold");
    }

    // ----- verification report -----

    public void WriteVerification(IReadOnlyList<VerifierOutput> outputs)
    {
        var unicode = _report.Profile.Capabilities.Unicode;

        foreach (var sample in outputs.GroupBy(o => o.SampleName))
        {
            _report.MarkupLine($"[bold]Verification: {Esc(sample.Key)}[/]");

            var rows = sample.ToList();
            var width = rows.Max(o => InputLabel(o).Length);
            foreach (var output in rows)
            {
                var (symbol, color) = Symbol(output.Result, unicode);
                var label = InputLabel(output).PadRight(width);
                _report.MarkupLine($"  [{color}]{symbol}[/] {Esc(label)}  [{color}]{output.Result}[/]");

                foreach (var difference in Differences(output.ComparisonResult))
                    WriteHanging(_report, "      ", difference);
            }

            _report.WriteLine();
        }
    }

    public void WriteVerificationSummary(IReadOnlyList<VerifierOutput> outputs, ExitCode exitCode, string? keptFolder)
    {
        var matches = outputs.Count(o => o.Result == VerificationResult.Match);
        var text = $"Summary: {matches}/{outputs.Count} inputs match";
        if (keptFolder is not null)
            text += $", build files kept in {keptFolder}";
        text += $" (exit code {(int)exitCode}: {Meaning(exitCode)})";

        var color = exitCode == ExitCode.Success ? "green" : "red";
        WriteHanging(_report, $"[{color} bold]Summary: [/]", text["Summary: ".Length..], $"{color} bold");
    }

    private static string InputLabel(VerifierOutput output) => output.InputFileName ?? "(no input)";

    private static (string Symbol, string Color) Symbol(VerificationResult result, bool unicode) => result switch
    {
        VerificationResult.Match => (unicode ? "✔" : "+", "green"),
        VerificationResult.Timeout => ("!", "yellow"),
        _ => (unicode ? "✘" : "x", "red"),
    };

    // The first difference by kind, in the same order as in ConsoleReporter
    private static IEnumerable<string> Differences(ComparisonResult? comparison)
    {
        if (comparison?.TokenDifference is { } token)
            yield return $"stdout, token {token.TokenIdx}: expected {Quote(token.ExpectedToken)}, actual {Quote(token.ActualToken)}";
        if (comparison?.ExitCodeDifference is { } exit)
            yield return $"exit code: expected {exit.ExpectedExitCode}, actual {exit.ActualExitCode}";
        if (comparison?.StopMessageDifference is { } stop)
            yield return $"stop message: expected {Quote(stop.ExpectedMessage)}, actual {Quote(stop.ActualMessage)}";
    }

    private static string Quote(string? token) => token is null ? "(none)" : $"\"{token}\"";

    // ----- shared -----

    // The meaning of the exit code, from the table in decisions.md, CLI #1
    private static string Meaning(ExitCode code) => code switch
    {
        ExitCode.Success => "success",
        ExitCode.IncorrectUse => "incorrect use",
        ExitCode.TranslationFailed => "translation failed",
        ExitCode.VerificationFailed => "output differs from gfortran",
        ExitCode.BuildFailed => "build failed",
        ExitCode.Timeout => "timeout",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Unknown exit code")
    };

    private static string SeverityColor(Severity severity) => severity switch
    {
        Severity.Error => "red",
        Severity.Unsupported => "magenta",
        Severity.Warning => "yellow",
        Severity.Info => "cyan",
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, "Unknown severity")
    };

    private static string Count(int n, string noun) => $"{n} {noun}{(n == 1 || noun == "unsupported" ? "" : "s")}";

    // A prefixed line: when the text does not fit the console width, it wraps by words, and the continuation is indented under
    // the start of the text, not from column 0. The tool wraps by itself (not Spectre), so no trailing spaces are left.
    private static void WriteHanging(IAnsiConsole console, string prefixMarkup, string text, string? style = null)
    {
        var prefixWidth = Markup.Remove(prefixMarkup).Length;
        var available = Math.Max(console.Profile.Width - prefixWidth, MinWrapWidth);
        var indent = new string(' ', prefixWidth);

        var first = true;
        foreach (var line in Wrap(text, available))
        {
            var body = Esc(line);
            if (style is not null && line.Length > 0)
                body = $"[{style}]{body}[/]";
            console.MarkupLine((first ? prefixMarkup : indent) + body);
            first = false;
        }
    }

    private const int MinWrapWidth = 20;

    // Lines of text that already break on \n stay as they are; longer ones break at a space
    private static IEnumerable<string> Wrap(string text, int width)
    {
        foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
            var current = new StringBuilder();
            foreach (var word in paragraph.Split(' '))
            {
                if (current.Length > 0 && current.Length + 1 + word.Length > width)
                {
                    yield return current.ToString();
                    current.Clear();
                }

                if (current.Length > 0)
                    current.Append(' ');
                current.Append(word);
            }

            yield return current.ToString();
        }
    }

    private static string Esc(string text) => Markup.Escape(text);
}
