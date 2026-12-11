using System.CommandLine;
using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Cli.Options;
using Fortran2Cpp.Cli.Output;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Cli;

public static class CliApp
{
    /// <param name="terminal">whether stdout and stderr are terminals; without it the output is always <c>plain</c> (<c>--style auto</c>)</param>
    /// <param name="aiNameSuggesterFactory">an optional replacement for Ollama, mainly for tests</param>
    /// <param name="aiCacheDirectory">the cache folder for the <c>cache</c> command; <c>null</c> is the default, tests pass a temporary one</param>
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

        // Output/Error also apply to --help and to parse errors, not only to commands
        var configuration = new InvocationConfiguration { Output = stdout, Error = stderr };
        return new RootCommand("fortran2cpp") { convert, verify, ExplainCommand.Create(), CacheCommand.Create(aiCacheDirectory) }.Parse(args).InvokeAsync(configuration);
    }
}
