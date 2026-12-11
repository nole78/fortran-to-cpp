namespace Fortran2Cpp.Cli.Output;

/// <summary>
/// What the tool knows about the environment it runs in. <c>CliApp</c> does not look at <c>Console</c> itself, so tests
/// (<c>StringWriter</c>) can set up both cases.
/// </summary>
/// <param name="StdoutIsTerminal">stdout is not redirected</param>
/// <param name="StderrIsTerminal">stderr is not redirected</param>
/// <param name="NoColor">the <c>NO_COLOR</c> environment variable is set and non-empty (no-color.org)</param>
public sealed record TerminalInfo(bool StdoutIsTerminal = false, bool StderrIsTerminal = false, bool NoColor = false)
{
    /// <summary>Default: nothing is a terminal, so <c>auto</c> is always <c>plain</c>.</summary>
    public static readonly TerminalInfo None = new();

    /// <summary>The state of the real process, for <c>Program.cs</c>.</summary>
    public static TerminalInfo FromConsole() => new(
        StdoutIsTerminal: !Console.IsOutputRedirected,
        StderrIsTerminal: !Console.IsErrorRedirected,
        NoColor: !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR")));
}
