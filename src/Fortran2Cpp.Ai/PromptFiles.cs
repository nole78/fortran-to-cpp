using System.Text.Json;

namespace Fortran2Cpp.Ai;

/// <summary>Čita promptove iz fajlova pored dll-a (folder Prompts).</summary>
internal static class PromptFiles
{
    private static string Load(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Prompts", name));

    public static string System => Load("system.txt");
    public static string User => Load("user.txt");
    public static string Retry => Load("retry.txt");
    public static JsonElement Schema => JsonDocument.Parse(Load("schema.json")).RootElement.Clone();
}
