using OllamaSharp;

namespace Fortran2Cpp.Ai;

/// <summary>Pravljenje Ollama klijenta i provera da je spreman, pre prvog zahteva.</summary>
public static class OllamaSetup
{
    private static readonly TimeSpan AvailabilityTimeout = TimeSpan.FromSeconds(3);

    public static OllamaApiClient CreateClient(AiOptions options) => new(options.Endpoint, options.Model);

    /// <summary>
    /// <c>null</c> ako je Ollama pokrenuta i model preuzet, inače poruka za upozorenje
    /// (alat tada radi bez AI-ja).
    /// </summary>
    public static async Task<string?> CheckAsync(OllamaApiClient client, AiOptions options, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(AvailabilityTimeout);

        try
        {
            if (!await client.IsRunningAsync(timeout.Token))
                return $"AI: Ollama nije pokrenuta na {options.Endpoint}. Radim bez AI-ja.";

            var models = await client.ListLocalModelsAsync(timeout.Token);
            var found = models.Any(m =>
                m.Name == options.Model || m.Name.StartsWith(options.Model + ":", StringComparison.Ordinal));

            return found
                ? null
                : $"AI: model '{options.Model}' nije preuzet (ollama pull {options.Model}). Radim bez AI-ja.";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return $"AI: Ollama na {options.Endpoint} nije odgovorila za {AvailabilityTimeout.TotalSeconds:0}s. Radim bez AI-ja.";
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return $"AI: Ollama na {options.Endpoint} nije dostupna ({e.Message}). Radim bez AI-ja.";
        }
    }
}
