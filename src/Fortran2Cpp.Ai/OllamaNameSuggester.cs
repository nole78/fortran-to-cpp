using System.Security.Cryptography;
using System.Text;
using Fortran2Cpp.Core.Semantics;
using Microsoft.Extensions.AI;

namespace Fortran2Cpp.Ai;

/// <summary>
/// <see cref="INameSuggester"/> preko <see cref="IChatClient"/> (Ollama u produkciji, lažni klijent u testovima).
/// Svaka greška modela (nedostupan, timeout, izuzetak) daje prazan rečnik i upozorenje, nikad grešku
/// prevođenja: alat tada radi kao bez AI-ja.
/// </summary>
public sealed class OllamaNameSuggester : INameSuggester
{
    private readonly IChatClient _client;
    private readonly IUnitPromptFormat _format;
    private readonly AiOptions _options;
    private readonly Action<string> _warn;

    /// <param name="warn">Gde idu upozorenja (Cli prosleđuje ispis na stderr).</param>
    public OllamaNameSuggester(IChatClient client, IUnitPromptFormat format, AiOptions options, Action<string> warn)
    {
        _client = client;
        _format = format;
        _options = options;
        _warn = warn;
    }

    public async Task<IReadOnlyDictionary<Symbol, string>> SuggestAsync(
        SemanticModel model, UnitSymbol unit, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.Timeout);

        try
        {
            var cachePath = CachePath(model, unit);
            if (cachePath is not null && TryReadCache(cachePath, out var cached))
                return _format.Parse(cached, model, unit);

            var chatOptions = new ChatOptions
            {
                Temperature = 0f,
                Seed = 42,
                ResponseFormat = _format.ResponseFormat,
            };

            var messages = _format.Build(model, unit);
            var response = await _client.GetResponseAsync(messages, chatOptions, timeout.Token);
            var text = response.Text ?? string.Empty;
            var suggestions = _format.Parse(text, model, unit);

            var map = CppNameMap.Build(model);
            var validation = NameValidator.Validate(unit, suggestions, map, apply: false);
            if (validation.Rejected.Count > 0)
            {
                messages.Add(_format.BuildRetry(model, unit, validation.Rejected));
                var retry = await _client.GetResponseAsync(messages, chatOptions, timeout.Token);
                text = retry.Text ?? string.Empty;
                suggestions = _format.Parse(text, model, unit);
            }

            if (cachePath is not null)
                TryWriteCache(cachePath, text);

            return suggestions;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _warn($"AI: model '{_options.Model}' nije odgovorio za {_options.Timeout.TotalSeconds:0}s, ostaju osnovna imena.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _warn($"AI: greška modela '{_options.Model}': {e.Message}. Ostaju osnovna imena.");
        }

        return new Dictionary<Symbol, string>();
    }

    private string? CachePath(SemanticModel model, UnitSymbol unit)
    {
        if (string.IsNullOrWhiteSpace(_options.CacheDirectory))
            return null;

        var variables = unit.Variables
            .Select(v => $"{v.Name}|{v.Kind}|{v.Type.Base}|{v.Type.Rank}|{v.Type.CharLength}")
            .ToList();
        var input = string.Join('\n', new[]
        {
            _options.Model,
            unit.Name,
            unit.Kind.ToString(),
            unit.Node.Span.StartLine.ToString(),
            unit.Node.Span.EndLine.ToString(),
        }.Concat(variables));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
        return System.IO.Path.Combine(_options.CacheDirectory, hash + ".json");
    }

    private static bool TryReadCache(string path, out string response)
    {
        response = string.Empty;
        try
        {
            if (!File.Exists(path))
                return false;
            response = File.ReadAllText(path);
            return response.Length > 0;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryWriteCache(string path, string response)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, response);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
