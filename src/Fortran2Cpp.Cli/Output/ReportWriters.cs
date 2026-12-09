namespace Fortran2Cpp.Cli.Output;

/// <summary>Bira <see cref="IReportWriter"/> prema <c>--style</c> i terminalu (odluke, „Čitljiv ispis i <c>explain</c> (#79)”).</summary>
public static class ReportWriters
{
    /// <param name="sourcePath">putanja do Fortran fajla, odakle <c>pretty</c> čita isečke koda</param>
    /// <param name="style">vrednost <c>--style</c></param>
    /// <param name="terminal">šta se zna o terminalu</param>
    /// <param name="stderr">dijagnostike i poruke alata</param>
    /// <param name="report">izlaz izveštaja provere</param>
    /// <param name="reportIsStdout"><c>true</c> kad je <paramref name="report"/> stdout (<c>verify</c>), <c>false</c> kad je stderr (<c>convert</c>)</param>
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
