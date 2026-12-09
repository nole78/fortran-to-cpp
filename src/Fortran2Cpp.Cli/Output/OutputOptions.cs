using System.CommandLine;

namespace Fortran2Cpp.Cli.Output;

/// <summary>
/// Opcija <c>--style auto|pretty|plain</c> koju dele <c>convert</c> i <c>verify</c>.
/// Svaka komanda pravi svoju instancu, pa je dodaje sa <see cref="AddTo"/> i čita sa <see cref="Bind"/>.
/// </summary>
public sealed class OutputOptions
{
    public Option<string> Style { get; } = new("--style")
    {
        Description = "Output style: auto (pretty on a terminal, plain when redirected), pretty or plain",
        DefaultValueFactory = _ => "auto",
        // Nepoznata vrednost je greška upotrebe (kod 1), kao i kod drugih opcija
        CompletionSources = { "auto", "pretty", "plain" },
        Validators =
        {
            result =>
            {
                var value = result.GetValueOrDefault<string>();
                if (!Enum.TryParse<OutputStyle>(value, ignoreCase: true, out _) || value is null || char.IsDigit(value[0]))
                    result.AddError($"Unknown style '{value}' (expected auto, pretty or plain)");
            }
        }
    };

    public void AddTo(Command command) => command.Options.Add(Style);

    public OutputStyle Bind(ParseResult parse) =>
        Enum.Parse<OutputStyle>(parse.GetValue(Style)!, ignoreCase: true);
}
