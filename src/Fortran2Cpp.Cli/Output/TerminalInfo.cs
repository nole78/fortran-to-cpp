namespace Fortran2Cpp.Cli.Output;

/// <summary>
/// Šta alat zna o okruženju u kom radi. <c>CliApp</c> ne gleda <c>Console</c> sam, da bi testovi
/// (<c>StringWriter</c>) mogli da zadaju oba slučaja.
/// </summary>
/// <param name="StdoutIsTerminal">stdout nije preusmeren</param>
/// <param name="StderrIsTerminal">stderr nije preusmeren</param>
/// <param name="NoColor">promenljiva okruženja <c>NO_COLOR</c> je postavljena i neprazna (no-color.org)</param>
public sealed record TerminalInfo(bool StdoutIsTerminal = false, bool StderrIsTerminal = false, bool NoColor = false)
{
    /// <summary>Podrazumevano: ništa nije terminal, pa je <c>auto</c> uvek <c>plain</c>.</summary>
    public static readonly TerminalInfo None = new();

    /// <summary>Stanje pravog procesa, za <c>Program.cs</c>.</summary>
    public static TerminalInfo FromConsole() => new(
        StdoutIsTerminal: !Console.IsOutputRedirected,
        StderrIsTerminal: !Console.IsErrorRedirected,
        NoColor: !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR")));
}
