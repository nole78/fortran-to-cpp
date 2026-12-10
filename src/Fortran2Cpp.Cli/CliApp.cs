using System.CommandLine;
using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Cli.Options;
using Fortran2Cpp.Cli.Output;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Cli;

public static class CliApp
{
    /// <param name="terminal">da li su stdout i stderr terminal; bez njega je ispis uvek <c>plain</c> (<c>--style auto</c>)</param>
    /// <param name="aiNameSuggesterFactory">opciona zamena za Ollama, prvenstveno za testove</param>
    /// <param name="aiCacheDirectory">folder keša za komandu <c>cache</c>; <c>null</c> je podrazumevani, testovi zadaju privremeni</param>
    public static Task<int> StartCli(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        TerminalInfo? terminal = null,
        Func<AiSettings, INameSuggester?>? aiNameSuggesterFactory = null,
        string? aiCacheDirectory = null)
    {
        var convert = ConvertCommand.Create(terminal, aiNameSuggesterFactory);
        var verify = VerifyCommand.Create(terminal);

        // Output/Error važe i za --help i za greške parsiranja, ne samo za komande
        var configuration = new InvocationConfiguration { Output = stdout, Error = stderr };
        return new RootCommand("fortran2cpp") { convert, verify, ExplainCommand.Create(), CacheCommand.Create(aiCacheDirectory) }.Parse(args).InvokeAsync(configuration);
    }
}
