using System.CommandLine;
using Fortran2Cpp.Cli.Output;
using Fortran2Cpp.Core.Diagnostics;

namespace Fortran2Cpp.Cli.Commands;

/// <summary>
/// <c>explain [code]</c>: the list of diagnostic codes or the explanation of one of them.
/// Works without compilers and without an input file.
/// </summary>
public static class ExplainCommand
{
    public static Command Create()
    {
        var codeArg = new Argument<string?>("code")
        {
            Description = "Diagnostic code, e.g. F2C3003. Without it, all codes are listed",
            Arity = ArgumentArity.ZeroOrOne
        };

        var explain = new Command("explain", "Explain a diagnostic code, or list all codes") { codeArg };

        explain.SetAction(parse =>
        {
            var stdout = parse.InvocationConfiguration.Output;
            var stderr = parse.InvocationConfiguration.Error;

            var code = parse.GetValue(codeArg);
            if (code is null)
            {
                foreach (var (known, title) in DiagnosticCodes.All())
                    stdout.WriteLine($"{known}  {title}");
                return (int)ExitCode.Success;
            }

            var explanation = DiagnosticExplanations.TryGet(code.Trim());
            if (explanation is null)
            {
                stderr.WriteLine($"Unknown diagnostic code: {code}. Run 'fortran2cpp explain' to list all codes");
                return (int)ExitCode.IncorrectUse;
            }

            // The text is printed as is; only the "# " before the title is dropped
            var markdown = explanation.Markdown.StartsWith("# ", StringComparison.Ordinal)
                ? explanation.Markdown[2..]
                : explanation.Markdown;
            stdout.Write(markdown);
            return (int)ExitCode.Success;
        });

        return explain;
    }
}
