using System.CommandLine;

namespace Fortran2Cpp.Cli.Output;

/// <summary>
/// The <c>--style auto|pretty|plain</c> option shared by <c>convert</c> and <c>verify</c>.
/// Each command creates its own instance, adds it with <see cref="AddTo"/> and reads it with <see cref="Bind"/>.
/// </summary>
public sealed class OutputOptions
{
    public Option<string> Style { get; } = new("--style")
    {
        Description = "Output style: auto (pretty on a terminal, plain when redirected), pretty or plain",
        DefaultValueFactory = _ => "auto",
        // An unknown value is a usage error (code 1), as with the other options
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
