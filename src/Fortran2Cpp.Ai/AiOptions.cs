namespace Fortran2Cpp.Ai;

/// <summary>AI layer settings. Cli fills them from the flags (--ai-model, --ai-endpoint, --ai-timeout).</summary>
public sealed record AiOptions
{
    public string Model { get; init; } = "qwen2.5-coder:7b";
    public Uri Endpoint { get; init; } = new("http://localhost:11434");

    /// <summary>Per unit. The model is slow on a CPU, so the limit is deliberately generous.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The response cache folder; <c>null</c> disables the cache.</summary>
    public string? CacheDirectory { get; init; } = AiCache.DefaultDirectory;
}
