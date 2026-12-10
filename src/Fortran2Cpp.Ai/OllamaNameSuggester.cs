using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
    private sealed record CachedResponse(string FirstResponse, string? RetryResponse);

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
        SemanticModel model, UnitSymbol unit, CppNameMap names, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.Timeout);

        try
        {
            var messages = _format.Build(model, unit, names);
            var cachePath = CachePath(messages);
            if (cachePath is not null && TryReadCache(cachePath, out var cached))
                return MergeResponses(cached, model, unit, names);

            var chatOptions = new ChatOptions
            {
                Temperature = 0f,
                Seed = 42,
                ResponseFormat = _format.ResponseFormat,
            };

            var firstResponse = await _client.GetResponseAsync(messages, chatOptions, timeout.Token);
            var firstText = firstResponse.Text ?? string.Empty;
            var firstSuggestions = _format.Parse(firstText, model, unit, names);
            string? retryText = null;

            var validation = NameValidator.Validate(unit, firstSuggestions, names, apply: false);
            if (validation.Rejected.Count > 0)
            {
                foreach (var message in firstResponse.Messages)
                    messages.Add(message);
                messages.Add(_format.BuildRetry(model, unit, names, validation.Rejected));
                var retry = await _client.GetResponseAsync(messages, chatOptions, timeout.Token);
                retryText = retry.Text ?? string.Empty;
            }

            var cachedResponse = new CachedResponse(firstText, retryText);
            if (cachePath is not null)
                TryWriteCache(cachePath, JsonSerializer.Serialize(cachedResponse));

            return MergeResponses(cachedResponse, model, unit, names);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Ime jedinice, da se vidi koja je ostala bez imena, i savet, jer se jedinica bez odgovora ne kešira
            _warn($"AI: model '{_options.Model}' nije odgovorio za {_options.Timeout.TotalSeconds:0}s za jedinicu '{unit.Name}', " +
                  "ostaju osnovna imena. Probaj veći --ai-timeout.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _warn($"AI: greška modela '{_options.Model}': {e.Message}. Ostaju osnovna imena.");
        }

        return new Dictionary<Symbol, string>();
    }

    private IReadOnlyDictionary<Symbol, string> MergeResponses(
        CachedResponse cached, SemanticModel model, UnitSymbol unit, CppNameMap names)
    {
        var suggestions = new Dictionary<Symbol, string>(_format.Parse(cached.FirstResponse, model, unit, names));
        if (cached.RetryResponse is not null)
        {
            foreach (var (symbol, name) in _format.Parse(cached.RetryResponse, model, unit, names))
                suggestions[symbol] = name;
        }

        return suggestions;
    }

    private string? CachePath(IEnumerable<ChatMessage> messages)
    {
        if (string.IsNullOrWhiteSpace(_options.CacheDirectory))
            return null;

        var prompt = string.Join('\n', messages.Select(message => $"{message.Role}: {message.Text}"));
        var input = $"v2\n{_options.Model}\n{_format.CacheKey}\n{prompt}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
        return System.IO.Path.Combine(_options.CacheDirectory, hash + ".json");
    }

    private static bool TryReadCache(string path, out CachedResponse response)
    {
        response = new CachedResponse(string.Empty, null);
        try
        {
            if (!File.Exists(path))
                return false;

            var content = File.ReadAllText(path);
            var cached = JsonSerializer.Deserialize<CachedResponse>(content);
            if (cached is null || string.IsNullOrEmpty(cached.FirstResponse))
                return false;

            response = cached;
            return true;
        }
        catch (JsonException)
        {
            return false;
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
