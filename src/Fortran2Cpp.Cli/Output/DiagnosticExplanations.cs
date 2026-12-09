using System.Reflection;

namespace Fortran2Cpp.Cli.Output;

/// <summary>Objašnjenje jedne šifre iz <c>docs/diagnostics/&lt;šifra&gt;.md</c>.</summary>
/// <param name="Code">Šifra, npr. <c>F2C3003</c>.</param>
/// <param name="Title">Naslov iz prvog reda fajla (isti kao <c>[Description]</c> u <c>DiagnosticCodes</c>).</param>
/// <param name="Markdown">Ceo tekst fajla, kakav je na disku.</param>
/// <param name="Help">Prva rečenica odeljka <c>## Help</c> bez završne tačke, ili <c>null</c> kad odeljka nema.</param>
public sealed record Explanation(string Code, string Title, string Markdown, string? Help);

/// <summary>
/// Objašnjenja šifara ugrađena u alat kao resursi (<c>diagnostics/&lt;šifra&gt;.md</c>, vidi csproj).
/// Isti fajlovi se čitaju i na GitHub-u, pa je format fiksan: <c># ŠIFRA: naslov</c>, tekst, pa opcioni <c>## Help</c>.
/// </summary>
public static class DiagnosticExplanations
{
    private const string ResourcePrefix = "diagnostics/";
    private const string ResourceSuffix = ".md";
    private const string HelpHeading = "## Help";

    private static readonly Lazy<IReadOnlyDictionary<string, Explanation>> Loaded = new(Load);

    /// <summary>Sva ugrađena objašnjenja, po šifri (velika i mala slova se ne razlikuju).</summary>
    public static IReadOnlyDictionary<string, Explanation> All => Loaded.Value;

    /// <summary>Objašnjenje šifre, ili <c>null</c> ako je alat nema. Velika i mala slova se ne razlikuju.</summary>
    public static Explanation? TryGet(string code) => All.GetValueOrDefault(code);

    private static IReadOnlyDictionary<string, Explanation> Load()
    {
        var assembly = typeof(DiagnosticExplanations).Assembly;
        var result = new Dictionary<string, Explanation>(StringComparer.OrdinalIgnoreCase);

        foreach (var resource in assembly.GetManifestResourceNames())
        {
            if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal) ||
                !resource.EndsWith(ResourceSuffix, StringComparison.Ordinal))
                continue;

            var code = resource[ResourcePrefix.Length..^ResourceSuffix.Length];
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            var markdown = reader.ReadToEnd().Replace("\r\n", "\n");

            result[code] = new Explanation(code, ParseTitle(markdown, code), markdown, ParseHelp(markdown));
        }

        return result;
    }

    // Prvi red je "# F2C3003: naslov"
    private static string ParseTitle(string markdown, string code)
    {
        var firstLine = markdown.Split('\n', 2)[0];
        var prefix = $"# {code}:";
        return firstLine.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? firstLine[prefix.Length..].Trim()
            : firstLine.TrimStart('#', ' ');
    }

    // Prva rečenica prvog pasusa posle "## Help", bez završne tačke
    private static string? ParseHelp(string markdown)
    {
        var lines = markdown.Split('\n');
        var start = Array.FindIndex(lines, l => l.TrimEnd() == HelpHeading);
        if (start < 0)
            return null;

        var paragraph = lines
            .Skip(start + 1)
            .SkipWhile(string.IsNullOrWhiteSpace)
            .TakeWhile(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith("```", StringComparison.Ordinal))
            .Select(l => l.Trim());
        var text = string.Join(' ', paragraph);
        if (text.Length == 0)
            return null;

        var end = text.IndexOf(". ", StringComparison.Ordinal);
        var sentence = end >= 0 ? text[..end] : text;
        return sentence.TrimEnd('.');
    }
}
