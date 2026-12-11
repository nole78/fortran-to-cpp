using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fortran2Cpp.Core.Semantics;
using Microsoft.Extensions.AI;

namespace Fortran2Cpp.Ai;

/// <summary>
/// <see cref="INameSuggester"/> over an <see cref="IChatClient"/> (Ollama in production, a fake client in tests).
/// Any model failure (unavailable, timeout, exception) gives an empty dictionary and a warning, never a translation
/// error: the tool then works as if AI were off.
/// </summary>
public sealed class OllamaNameSuggester : INameSuggester
{
    private sealed record CachedResponse(string FirstResponse, string? RetryResponse);

    private readonly IChatClient _client;
    private readonly IUnitPromptFormat _format;
    private readonly AiOptions _options;
    private readonly Action<string> _warn;

    /// <param name="warn">Where warnings go (Cli passes stderr output).</param>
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
            // The unit name, so it is clear which one was left without names, and advice, because a unit without a response is not cached
            _warn($"AI: model '{_options.Model}' did not respond within {_options.Timeout.TotalSeconds:0}s for unit '{unit.Name}', " +
                  "keeping the default names. Try a larger --ai-timeout.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _warn($"AI: model '{_options.Model}' failed: {e.Message}. Keeping the default names.");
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
