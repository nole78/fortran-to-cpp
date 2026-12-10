namespace Fortran2Cpp.Ai;

/// <summary>Podešavanja AI sloja. Cli ih popunjava iz zastavica (--ai-model, --ai-endpoint).</summary>
public sealed record AiOptions
{
    public string Model { get; init; } = "qwen2.5-coder:7b";
    public Uri Endpoint { get; init; } = new("http://localhost:11434");

    /// <summary>Po jedinici. Na CPU-u je model spor, pa je ograničenje namerno široko.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Folder keša odgovora; <c>null</c> isključuje keš.</summary>
    public string? CacheDirectory { get; init; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "fortran2cpp", "ai-cache");
}
