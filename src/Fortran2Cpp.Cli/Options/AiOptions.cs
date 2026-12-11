using System.CommandLine;
using System.CommandLine.Parsing;

namespace Fortran2Cpp.Cli.Options;

/// <summary>Command-line settings for AI name suggestions (decisions, "AI options in the CLI").</summary>
/// <param name="NamesEnabled">Whether <c>--ai-names</c> was given.</param>
/// <param name="Model">The Ollama model name.</param>
/// <param name="Endpoint">The Ollama server address.</param>
/// <param name="Timeout">How long to wait at most for the model's response for one unit.</param>
public sealed record AiSettings(bool NamesEnabled, string Model, Uri Endpoint, TimeSpan Timeout);

/// <summary>
/// Options for AI name suggestions (<c>--ai-names</c>, <c>--ai-model</c>, <c>--ai-endpoint</c>, <c>--ai-timeout</c>), for <c>convert</c> only:
/// <c>verify</c> never goes through the model (decisions, "AI name suggestions" #7). The defaults are from #69.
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

    // In seconds, not in ms like --timeout: a model response takes tens of seconds to minutes
    public Option<int> Timeout { get; } = new("--ai-timeout")
    {
        Description = $"Seconds to wait for the model per unit for --ai-names (at least 1, default is {DefaultTimeoutSeconds})",
        DefaultValueFactory = _ => DefaultTimeoutSeconds,
        // A parser instead of a validator: a validator would throw for a value that is not a number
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

        // A model, an address and a timeout without --ai-names would do nothing, so they are not accepted silently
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
