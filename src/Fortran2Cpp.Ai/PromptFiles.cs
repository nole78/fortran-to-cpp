using System.Text.Json;

namespace Fortran2Cpp.Ai;

/// <summary>Reads the prompts embedded as resources in the AI assembly.</summary>
internal static class PromptFiles
{
    private static string Load(string name)
    {
        var resourceName = $"Fortran2Cpp.Ai.Prompts.{name}";
        using var stream = typeof(PromptFiles).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"AI prompt resource '{resourceName}' is missing from the assembly.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static string System => Load("system.txt");
    public static string User => Load("user.txt");
    public static string Retry => Load("retry.txt");
    public static JsonElement Schema => JsonDocument.Parse(Load("schema.json")).RootElement.Clone();
}
