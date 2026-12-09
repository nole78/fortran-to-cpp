using System.CommandLine;
using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Cli.Output;

namespace Fortran2Cpp.Cli;

public static class CliApp
{
    /// <param name="terminal">da li su stdout i stderr terminal; bez njega je ispis uvek <c>plain</c> (<c>--style auto</c>)</param>
    public static Task<int> StartCli(string[] args, TextWriter stdout, TextWriter stderr, TerminalInfo? terminal = null)
    {
        var convert = ConvertCommand.Create(terminal);
        var verify = VerifyCommand.Create(terminal);

        // Output/Error važe i za --help i za greške parsiranja, ne samo za komande
        var configuration = new InvocationConfiguration { Output = stdout, Error = stderr };
        return new RootCommand("fortran2cpp") { convert, verify, ExplainCommand.Create() }.Parse(args).InvokeAsync(configuration);
    }
}
