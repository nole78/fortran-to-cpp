using System.Text.RegularExpressions;

namespace Fortran2Cpp.Core.Semantics;

/// <summary>A suggestion the validator rejected, with the reason (shown only in the optional stderr output).</summary>
public sealed record RejectedName(Symbol Symbol, string Name, string Reason);

/// <summary>The validation outcome of one model response.</summary>
public sealed record NameValidationResult(int Accepted, IReadOnlyList<RejectedName> Rejected);

/// <summary>
/// A deterministic check of name suggestions (no model). The rules are in docs/decisions.md,
/// section "AI name suggestions". An accepted suggestion changes only the entry in <see cref="CppNameMap"/>;
/// a rejected one keeps the deterministic name. Rejecting one suggestion does not affect the others.
/// </summary>
public static partial class NameValidator
{
    public const int MaxLength = 40;

    [GeneratedRegex("^[a-z_][a-z0-9_]*$")]
    private static partial Regex ValidForm();

    /// <summary>
    /// Checks the suggestions for one unit and writes the accepted ones into <paramref name="map"/>.
    /// Suggestions are processed in dictionary order; when two suggestions collide, the one that comes second is rejected.
    /// With <paramref name="apply"/> = false the map does not change (a dry run, e.g. before another attempt with the model).
    /// </summary>
    public static NameValidationResult Validate(
        UnitSymbol unit,
        IReadOnlyDictionary<Symbol, string> suggestions,
        CppNameMap map,
        bool apply = true)
    {
        var rejected = new List<RejectedName>();
        var accepted = 0;
        var inUnit = unit.Variables.ToHashSet();
        var takenBySuggestion = new Dictionary<string, Symbol>(StringComparer.OrdinalIgnoreCase);

        foreach (var (symbol, name) in suggestions)
        {
            var reason = Check(unit, symbol, name, inUnit, map, takenBySuggestion);

            if (reason is null)
            {
                // The same name as now is not an error; there is just nothing to change.
                if (map.Get(symbol) == name) continue;

                if (apply) map.Replace(symbol, name);
                takenBySuggestion[name] = symbol;
                accepted++;
            }
            else
            {
                rejected.Add(new RejectedName(symbol, name, reason));
            }
        }

        return new NameValidationResult(accepted, rejected);
    }

    /// <summary>The rejection reason, or <c>null</c> if the suggestion is valid.</summary>
    private static string? Check(
        UnitSymbol unit, Symbol symbol, string name, HashSet<VariableSymbol> inUnit,
        CppNameMap map, Dictionary<string, Symbol> takenBySuggestion)
    {
        if (!map.TryGet(symbol, out var current))
            return "the symbol is neither a variable nor a procedure of this unit";

        switch (symbol)
        {
            // A procedure is renamed only while its own unit is processed (decisions.md, "Procedure names in CppNameMap" #2)
            case UnitSymbol procedure when !ReferenceEquals(procedure, unit):
                return "a procedure is renamed only in its own unit";
            case UnitSymbol:
                break;
            case VariableSymbol v when !inUnit.Contains(v):
                return "the symbol is not in this unit";
            case VariableSymbol { Kind: not (VariableKind.Local or VariableKind.Dummy) }:
                return "only local variables, arguments and the procedure are renamed";
        }

        if (string.IsNullOrEmpty(name) || !ValidForm().IsMatch(name))
            return $"'{name}' is not a valid name (^[a-z_][a-z0-9_]*$)";
        if (name.Length > MaxLength)
            return $"the name is longer than {MaxLength} characters";
        if (name == current)
            return null;
        if (CppNameMap.IsReserved(name))
            return $"'{name}' is a C++ keyword or a name used by the generated code";
        if (takenBySuggestion.TryGetValue(name, out var other))
            return $"'{name}' was already suggested for '{other.Name}'";
        if (map.IsTaken(symbol, name))
            return symbol is UnitSymbol
                ? $"'{name}' is already taken by a procedure or variable in the file"
                : $"'{name}' is already taken in this unit, its host, or by a procedure";

        return null;
    }
}