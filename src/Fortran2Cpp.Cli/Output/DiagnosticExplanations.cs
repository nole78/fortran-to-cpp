using System.Reflection;

namespace Fortran2Cpp.Cli.Output;

/// <summary>The explanation of one code from <c>docs/diagnostics/&lt;code&gt;.md</c>.</summary>
/// <param name="Code">The code, e.g. <c>F2C3003</c>.</param>
/// <param name="Title">The title from the first line of the file (the same as <c>[Description]</c> in <c>DiagnosticCodes</c>).</param>
/// <param name="Markdown">The whole text of the file, as it is on disk.</param>
/// <param name="Help">The first sentence of the <c>## Help</c> section without the final period, or <c>null</c> when there is no such section.</param>
public sealed record Explanation(string Code, string Title, string Markdown, string? Help);

/// <summary>
/// Code explanations embedded in the tool as resources (<c>diagnostics/&lt;code&gt;.md</c>, see the csproj).
/// The same files are read on GitHub, so the format is fixed: <c># CODE: title</c>, text, then an optional <c>## Help</c>.
/// </summary>
public static class DiagnosticExplanations
{
    private const string ResourcePrefix = "diagnostics/";
    private const string ResourceSuffix = ".md";
    private const string HelpHeading = "## Help";

    private static readonly Lazy<IReadOnlyDictionary<string, Explanation>> Loaded = new(Load);

    /// <summary>All embedded explanations, by code (case-insensitive).</summary>
    public static IReadOnlyDictionary<string, Explanation> All => Loaded.Value;

    /// <summary>The explanation of a code, or <c>null</c> if the tool does not have one. Case-insensitive.</summary>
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

    // The first line is "# F2C3003: title"
    private static string ParseTitle(string markdown, string code)
    {
        var firstLine = markdown.Split('\n', 2)[0];
        var prefix = $"# {code}:";
        return firstLine.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? firstLine[prefix.Length..].Trim()
            : firstLine.TrimStart('#', ' ');
    }

    // The first sentence of the first paragraph after "## Help", without the final period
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
