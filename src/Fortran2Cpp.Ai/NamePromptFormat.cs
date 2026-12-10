using System.Text.Json;
using Fortran2Cpp.Core.Semantics;
using Microsoft.Extensions.AI;

namespace Fortran2Cpp.Ai;

/// <summary>
/// Prompt i JSON odgovor za predloge imena. Model vidi samo id-eve (v1, v2...), a mapiranje
/// id → <see cref="Symbol"/> drži ovaj kod. Tekstovi promptova su u folderu Prompts.
/// </summary>
public sealed class NamePromptFormat(string source) : IUnitPromptFormat
{
    public ChatResponseFormat ResponseFormat { get; } =
        ChatResponseFormat.ForJsonSchema(PromptFiles.Schema, "renames", "Suggested variable names");

    public string CacheKey { get; } = PromptFiles.Retry + "\n" + PromptFiles.Schema.GetRawText();

    public IList<ChatMessage> Build(SemanticModel model, UnitSymbol unit, CppNameMap names)
    {
        var ctx = ContextBuilder.Build(model, unit, source, names);

        var user = PromptFiles.User
            .Replace("{unit}", ctx.UnitName)
            .Replace("{source}", ctx.Source)
            .Replace("{variables}", string.Join('\n', ctx.Variables.Select(v => v.Description)))
            .Replace("{taken}", string.Join(", ", ctx.TakenNames));

        return [new ChatMessage(ChatRole.System, PromptFiles.System), new ChatMessage(ChatRole.User, user)];
    }

    public ChatMessage BuildRetry(
        SemanticModel model, UnitSymbol unit, CppNameMap names, IReadOnlyList<RejectedName> rejected)
    {
        var ids = ContextBuilder.Build(model, unit, source, names).Variables.ToDictionary(v => v.Symbol, v => v.Id);

        var issues = string.Join('\n', rejected.Select(r =>
            $"- {(ids.TryGetValue((VariableSymbol)r.Symbol, out var id) ? id : r.Symbol.Name)}: '{r.Name}' - {r.Reason}"));

        return new ChatMessage(ChatRole.User, PromptFiles.Retry.Replace("{issues}", issues));
    }

    public IReadOnlyDictionary<Symbol, string> Parse(
        string response, SemanticModel model, UnitSymbol unit, CppNameMap names)
    {
        var result = new Dictionary<Symbol, string>();
        var bySymbolId = ContextBuilder.Build(model, unit, source, names).Variables.ToDictionary(v => v.Id, v => v.Symbol);

        foreach (var (id, name) in ReadRenames(response))
        {
            if (bySymbolId.TryGetValue(id, out var symbol))
                result.TryAdd(symbol, name);              // ponovljen id: važi prvi
        }

        return result;
    }

    /// <summary>
    /// Tolerantno čitanje: ograde (```json) i tekst oko JSON-a se ignorišu, a loš odgovor daje prazan spisak.
    /// </summary>
    internal static IEnumerable<(string Id, string Name)> ReadRenames(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) yield break;

        JsonDocument doc;
        try { doc = JsonDocument.Parse(text[start..(end + 1)]); }
        catch (JsonException) { yield break; }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("renames", out var renames) || renames.ValueKind != JsonValueKind.Array)
                yield break;

            foreach (var item in renames.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                    && item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                    yield return (id.GetString()!, name.GetString()!);
            }
        }
    }
}
