namespace Fortran2Cpp.Cli.Output;

/// <summary>Chooses the <see cref="IReportWriter"/> based on <c>--style</c> and the terminal (decisions, "Readable output and <c>explain</c> (#79)").</summary>
public static class ReportWriters
{
    /// <param name="sourcePath">the path to the Fortran file, from which <c>pretty</c> reads code snippets</param>
    /// <param name="style">the value of <c>--style</c></param>
    /// <param name="terminal">what is known about the terminal</param>
    /// <param name="stderr">diagnostics and tool messages</param>
    /// <param name="report">the verification report output</param>
    /// <param name="reportIsStdout"><c>true</c> when <paramref name="report"/> is stdout (<c>verify</c>), <c>false</c> when it is stderr (<c>convert</c>)</param>
    public static IReportWriter Create(
        string sourcePath, OutputStyle style, TerminalInfo terminal, TextWriter stderr, TextWriter report, bool reportIsStdout)
    {
        var reportIsTerminal = reportIsStdout ? terminal.StdoutIsTerminal : terminal.StderrIsTerminal;

        var prettyDiagnostics = IsPretty(style, terminal.StderrIsTerminal);
        var prettyReport = IsPretty(style, reportIsTerminal);

        IReportWriter Plain() => new PlainReportWriter(stderr, report);
        IReportWriter Pretty() =>
            new PrettyReportWriter(sourcePath, stderr, terminal.StderrIsTerminal, report, reportIsTerminal, terminal.NoColor);

        if (prettyDiagnostics == prettyReport)
            return prettyDiagnostics ? Pretty() : Plain();

        return prettyDiagnostics
            ? new SplitReportWriter(Pretty(), Plain())
            : new SplitReportWriter(Plain(), Pretty());
    }

    private static bool IsPretty(OutputStyle style, bool isTerminal) => style switch
    {
        OutputStyle.Pretty => true,
        OutputStyle.Plain => false,
        OutputStyle.Auto => isTerminal,
        _ => throw new ArgumentOutOfRangeException(nameof(style), style, "Unknown output style")
    };
}
