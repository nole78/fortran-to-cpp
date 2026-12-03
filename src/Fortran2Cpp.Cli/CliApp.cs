using System.CommandLine;
using Fortran2Cpp.Cli.Commands;

namespace Fortran2Cpp.Cli;

public static class CliApp
{
    public static Task<int> StartCli(string[] args, TextWriter stdout, TextWriter stderr)
    {
        var convert = ConvertCommand.Create();
        // TODO: dodati verify nakon što se implementira
        // var verify = VerifyCommand.Create();

        // Output/Error važe i za --help i za greške parsiranja, ne samo za komande
        var configuration = new InvocationConfiguration { Output = stdout, Error = stderr };
        return new RootCommand("fortran2cpp") { convert }.Parse(args).InvokeAsync(configuration);
    }
}
