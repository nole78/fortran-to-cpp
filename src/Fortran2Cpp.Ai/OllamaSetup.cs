using OllamaSharp;

namespace Fortran2Cpp.Ai;

/// <summary>Creating the Ollama client and checking that it is ready, before the first request.</summary>
public static class OllamaSetup
{
    private static readonly TimeSpan AvailabilityTimeout = TimeSpan.FromSeconds(3);

    public static OllamaApiClient CreateClient(AiOptions options) => new(options.Endpoint, options.Model);

    /// <summary>
    /// <c>null</c> if Ollama is running and the model is pulled, otherwise a warning message
    /// (the tool then works without AI).
    /// </summary>
    public static async Task<string?> CheckAsync(OllamaApiClient client, AiOptions options, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(AvailabilityTimeout);

        try
        {
            if (!await client.IsRunningAsync(timeout.Token))
                return $"AI: Ollama is not running at {options.Endpoint}. Continuing without AI.";

            var models = await client.ListLocalModelsAsync(timeout.Token);
            var found = models.Any(m =>
                m.Name == options.Model || m.Name.StartsWith(options.Model + ":", StringComparison.Ordinal));

            return found
                ? null
                : $"AI: model '{options.Model}' is not pulled (ollama pull {options.Model}). Continuing without AI.";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return $"AI: Ollama at {options.Endpoint} did not respond within {AvailabilityTimeout.TotalSeconds:0}s. Continuing without AI.";
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return $"AI: Ollama at {options.Endpoint} is not reachable ({e.Message}). Continuing without AI.";
        }
    }
}
