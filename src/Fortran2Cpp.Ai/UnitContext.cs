using Fortran2Cpp.Core.Semantics;
using Fortran2Cpp.Core.Ast;

namespace Fortran2Cpp.Ai;

/// <summary>
/// A name the model may change: an id (<c>p1</c> for the procedure, <c>v1</c>, <c>v2</c>... for variables),
/// the symbol and a description for the prompt.
/// </summary>
public sealed record ContextVariable(string Id, Symbol Symbol, string Description);

/// <summary>What is sent to the model for one unit.</summary>
public sealed record UnitContext(
    string UnitName,
    string Source,
    IReadOnlyList<ContextVariable> Variables,
    IReadOnlyList<string> TakenNames);

public static class ContextBuilder
{
    /// <param name="source">The whole Fortran source of the file; the unit is cut out of it.</param>
    public static UnitContext Build(SemanticModel model, UnitSymbol unit, string source, CppNameMap map)
    {
        var variables = unit.Variables
            .Where(v => v.Kind is VariableKind.Local or VariableKind.Dummy)
            .Select((v, i) => new ContextVariable($"v{i + 1}", v, Describe($"v{i + 1}", v)))
            .ToList();

        // The procedure itself goes first (decisions.md, "Procedure names in CppNameMap" #2); the program is main
        if (unit.Kind != UnitKind.Program)
            variables.Insert(0, new ContextVariable("p1", unit, $"p1: {map.Get(unit)} ({unit.Kind.ToString().ToUpperInvariant()})"));

        // Everything visible in C++ within the unit tree is taken, plus the C++ names of other procedures in the file.
        var tree = Flatten(Root(unit)).ToList();
        var taken = tree.SelectMany(u => u.Variables).Select(map.Get)
            .Concat(model.Units.SelectMany(Flatten)
                .Where(u => u.Kind != UnitKind.Program && !ReferenceEquals(u, unit))
                .Select(map.Get))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .ToList();

        return new UnitContext($"{unit.Kind.ToString().ToLowerInvariant()} {unit.Name}", Slice(source, unit), variables, taken);
    }

    /// <summary>A description for the prompt, e.g. <c>v2: n (INTEGER, argument, intent in)</c>.</summary>
    private static string Describe(string id, VariableSymbol v)
    {
        var type = v.Type.Base switch
        {
            BaseType.Integer => "INTEGER",
            BaseType.Real => "REAL",
            BaseType.DoublePrecision => "DOUBLE PRECISION",
            BaseType.Logical => "LOGICAL",
            _ => "CHARACTER",
        };

        var parts = new List<string> { type };
        if (v.Type.IsArray) parts.Add("array");
        parts.Add(v.Kind == VariableKind.Dummy ? "argument" : "local");

        var intent = v.Intent switch
        {
            Intent.In => "intent in",
            Intent.Out => "intent out",
            Intent.InOut => "intent inout",
            _ => null,
        };
        if (v.Kind == VariableKind.Dummy && intent is not null) parts.Add(intent);

        return $"{id}: {v.Name} ({string.Join(", ", parts)})";
    }

    /// <summary>The unit's source lines, through the node's <c>Span</c>.</summary>
    private static string Slice(string source, UnitSymbol unit)
    {
        var span = unit.Node.Span;
        var lines = source.Replace("\r\n", "\n").Split('\n');
        var from = Math.Max(span.StartLine - 1, 0);                 // <-- SourceSpan field names, check
        var to = Math.Min(span.EndLine, lines.Length);
        return string.Join('\n', lines[from..to]);
    }

    private static UnitSymbol Root(UnitSymbol unit)
    {
        while (unit.Host is not null) unit = unit.Host;
        return unit;
    }

    private static IEnumerable<UnitSymbol> Flatten(UnitSymbol unit)
    {
        yield return unit;
        foreach (var inner in unit.Internal)
            foreach (var u in Flatten(inner))
                yield return u;
    }
}
