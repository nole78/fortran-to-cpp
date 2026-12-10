using System.CommandLine;
using System.CommandLine.Parsing;

namespace Fortran2Cpp.Cli.Options;

/// <summary>Podešavanja AI predloga imena iz komandne linije (odluke, „AI opcije u CLI-u”).</summary>
/// <param name="NamesEnabled">Da li je zadat <c>--ai-names</c>.</param>
/// <param name="Model">Ime Ollama modela.</param>
/// <param name="Endpoint">Adresa Ollama servera.</param>
/// <param name="Timeout">Koliko najduže sme da se čeka odgovor modela za jednu jedinicu.</param>
public sealed record AiSettings(bool NamesEnabled, string Model, Uri Endpoint, TimeSpan Timeout);

/// <summary>
/// Opcije za AI predloge imena (<c>--ai-names</c>, <c>--ai-model</c>, <c>--ai-endpoint</c>, <c>--ai-timeout</c>), samo za <c>convert</c>:
/// <c>verify</c> nikad ne ide kroz model (odluke, „AI predlozi imena” #7). Podrazumevane vrednosti su iz #69.
/// </summary>
public sealed class AiOptions
{
    public const string DefaultModel = "qwen2.5-coder:7b";
    public static readonly Uri DefaultEndpoint = new("http://localhost:11434");
    public const int DefaultTimeoutSeconds = 60;

    public Option<bool> Names { get; } = new("--ai-names")
    {
        Description = "Let a local model (Ollama) suggest readable variable names"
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

    // U sekundama, a ne u ms kao --timeout: odgovor modela traje desetine sekundi do minuta
    public Option<int> Timeout { get; } = new("--ai-timeout")
    {
        Description = $"Seconds to wait for the model per unit for --ai-names (at least 1, default is {DefaultTimeoutSeconds})",
        DefaultValueFactory = _ => DefaultTimeoutSeconds,
        // Parser umesto validatora: validator bi bacio izuzetak za vrednost koja nije broj
        CustomParser = result =>
        {
            var token = result.Tokens.Single().Value;
            if (int.TryParse(token, out var seconds) && seconds >= 1)
                return seconds;

            result.AddError($"--ai-timeout must be a whole number of seconds, at least 1: {token}");
            return 0;
        }
    };

    public void AddTo(Command command)
    {
        command.Options.Add(Names);
        command.Options.Add(Model);
        command.Options.Add(Endpoint);
        command.Options.Add(Timeout);

        // Model, adresa i rok bez --ai-names ne bi ništa uradili, pa se ne prihvataju bez reči
        command.Validators.Add(result =>
        {
            var namesEnabled = result.GetValue(Names);
            if (!namesEnabled && (result.GetResult(Model) is { Implicit: false }
                                  || result.GetResult(Endpoint) is { Implicit: false }
                                  || result.GetResult(Timeout) is { Implicit: false }))
                result.AddError("--ai-model, --ai-endpoint and --ai-timeout require --ai-names");
        });
    }

    public AiSettings Bind(ParseResult parse) =>
        new(parse.GetValue(Names), parse.GetValue(Model)!, parse.GetValue(Endpoint)!,
            TimeSpan.FromSeconds(parse.GetValue(Timeout)));
}
