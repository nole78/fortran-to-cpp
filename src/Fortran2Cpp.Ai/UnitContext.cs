using Fortran2Cpp.Core.Semantics;
using Fortran2Cpp.Core.Ast;

namespace Fortran2Cpp.Ai;

/// <summary>
/// Ime koje model sme da promeni: id (<c>p1</c> za proceduru, <c>v1</c>, <c>v2</c>... za promenljive),
/// simbol i opis za prompt.
/// </summary>
public sealed record ContextVariable(string Id, Symbol Symbol, string Description);

/// <summary>Šta se šalje modelu za jednu jedinicu.</summary>
public sealed record UnitContext(
    string UnitName,
    string Source,
    IReadOnlyList<ContextVariable> Variables,
    IReadOnlyList<string> TakenNames);

public static class ContextBuilder
{
    /// <param name="source">Ceo Fortran izvor fajla; iz njega se seče jedinica.</param>
    public static UnitContext Build(SemanticModel model, UnitSymbol unit, string source, CppNameMap map)
    {
        var variables = unit.Variables
            .Where(v => v.Kind is VariableKind.Local or VariableKind.Dummy)
            .Select((v, i) => new ContextVariable($"v{i + 1}", v, Describe($"v{i + 1}", v)))
            .ToList();

        // Sama procedura ide prva (odluke.md, „Imena procedura u CppNameMap” #2); program je main
        if (unit.Kind != UnitKind.Program)
            variables.Insert(0, new ContextVariable("p1", unit, $"p1: {map.Get(unit)} ({unit.Kind.ToString().ToUpperInvariant()})"));

        // Zauzeto je sve što se u C++-u vidi u stablu jedinica, plus C++ imena drugih procedura u fajlu.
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

    /// <summary>Opis za prompt, npr. <c>v2: n (INTEGER, argument, intent in)</c>.</summary>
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

    /// <summary>Linije jedinice iz izvora, preko <c>Span</c>-a čvora.</summary>
    private static string Slice(string source, UnitSymbol unit)
    {
        var span = unit.Node.Span;
        var lines = source.Replace("\r\n", "\n").Split('\n');
        var from = Math.Max(span.StartLine - 1, 0);                 // <-- imena polja SourceSpan-a, proveri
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
