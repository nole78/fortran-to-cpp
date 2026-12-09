using System.CommandLine;
using System.CommandLine.Parsing;

namespace Fortran2Cpp.Cli.Options;

/// <summary>Podešavanja AI predloga imena iz komandne linije (odluke, „AI opcije u CLI-u”).</summary>
/// <param name="NamesEnabled">Da li je zadat <c>--ai-names</c>.</param>
/// <param name="Model">Ime Ollama modela.</param>
/// <param name="Endpoint">Adresa Ollama servera.</param>
public sealed record AiSettings(bool NamesEnabled, string Model, Uri Endpoint);

/// <summary>
/// Opcije za AI predloge imena (<c>--ai-names</c>, <c>--ai-model</c>, <c>--ai-endpoint</c>), samo za <c>convert</c>:
/// <c>verify</c> nikad ne ide kroz model (odluke, „AI predlozi imena” #7). Podrazumevane vrednosti su iz #69.
/// </summary>
public sealed class AiOptions
{
    public const string DefaultModel = "qwen2.5-coder:3b";
    public static readonly Uri DefaultEndpoint = new("http://localhost:11434");

    public Option<bool> Names { get; } = new("--ai-names")
    {
        Description = "Let a local model (Ollama) suggest readable variable names (not implemented yet)"
    };

    public Option<string> Model { get; } = new("--ai-model")
    {
        Description = $"Ollama model for --ai-names (default is {DefaultModel})",
        DefaultValueFactory = _ => DefaultModel
    };

    public Option<Uri> Endpoint { get; } = new("--ai-endpoint")
    {
        Description = $"Ollama server address for --ai-names (default is {DefaultEndpoint})",
        DefaultValueFactory = _ => DefaultEndpoint,
        CustomParser = result =>
        {
            var token = result.Tokens.Single().Value;
            if (Uri.TryCreate(token, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                return uri;

            result.AddError($"Not an http(s) address: {token}");
            return null;
        }
    };

    public void AddTo(Command command)
    {
        command.Options.Add(Names);
        command.Options.Add(Model);
        command.Options.Add(Endpoint);

        // Model i adresa bez --ai-names ne bi ništa uradili, pa se ne prihvataju bez reči
        command.Validators.Add(result =>
        {
            var namesEnabled = result.GetValue(Names);
            if (!namesEnabled && (result.GetResult(Model) is { Implicit: false } || result.GetResult(Endpoint) is { Implicit: false }))
                result.AddError("--ai-model and --ai-endpoint require --ai-names");
        });
    }

    public AiSettings Bind(ParseResult parse) =>
        new(parse.GetValue(Names), parse.GetValue(Model)!, parse.GetValue(Endpoint)!);
}
