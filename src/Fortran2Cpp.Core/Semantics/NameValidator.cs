using System.Text.RegularExpressions;

namespace Fortran2Cpp.Core.Semantics;

/// <summary>Predlog koji je validator odbacio, sa razlogom (vidi se samo u opcionom ispisu na stderr).</summary>
public sealed record RejectedName(Symbol Symbol, string Name, string Reason);

/// <summary>Ishod validacije jednog odgovora modela.</summary>
public sealed record NameValidationResult(int Accepted, IReadOnlyList<RejectedName> Rejected);

/// <summary>
/// Deterministička provera predloga imena (bez modela). Pravila su u docs/odluke.md,
/// odeljak „AI predlozi imena“. Prihvaćen predlog menja samo unos u <see cref="CppNameMap"/>,
/// odbijen ostavlja deterministično ime. Odbijanje jednog predloga ne utiče na ostale.
/// </summary>
public static partial class NameValidator
{
    public const int MaxLength = 40;

    [GeneratedRegex("^[a-z_][a-z0-9_]*$")]
    private static partial Regex ValidForm();

    /// <summary>
    /// Proverava predloge za jednu jedinicu i prihvaćene upisuje u <paramref name="map"/>.
    /// Predlozi se obrađuju redom iz rečnika; kad se dva predloga sudare, odbija se onaj koji dođe drugi.
    /// Sa <paramref name="apply"/> = false mapa se ne menja (probna provera, npr. pre dodatnog pokušaja kod modela).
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
                // Isto ime kao sada nije greška, samo nema šta da se menja.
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

    /// <summary>Razlog odbijanja ili <c>null</c> ako je predlog ispravan.</summary>
    private static string? Check(
        UnitSymbol unit, Symbol symbol, string name, HashSet<VariableSymbol> inUnit,
        CppNameMap map, Dictionary<string, Symbol> takenBySuggestion)
    {
        if (!map.TryGet(symbol, out var current))
            return "simbol nije promenljiva ni procedura iz ove jedinice";

        switch (symbol)
        {
            // Procedura se preimenuje samo dok se obrađuje njena jedinica (odluke.md, „Imena procedura u CppNameMap” #2)
            case UnitSymbol procedure when !ReferenceEquals(procedure, unit):
                return "procedura se preimenuje samo u svojoj jedinici";
            case UnitSymbol:
                break;
            case VariableSymbol v when !inUnit.Contains(v):
                return "simbol nije u ovoj jedinici";
            case VariableSymbol { Kind: not (VariableKind.Local or VariableKind.Dummy) }:
                return "preimenuju se samo lokalne promenljive, argumenti i procedura";
        }

        if (string.IsNullOrEmpty(name) || !ValidForm().IsMatch(name))
            return $"'{name}' nije ispravan oblik imena (^[a-z_][a-z0-9_]*$)";
        if (name.Length > MaxLength)
            return $"ime je duže od {MaxLength} znakova";
        if (name == current)
            return null;
        if (CppNameMap.IsReserved(name))
            return $"'{name}' je C++ ključna reč ili ime koje koristi generisani kod";
        if (takenBySuggestion.TryGetValue(name, out var other))
            return $"'{name}' je već predloženo za '{other.Name}'";
        if (map.IsTaken(symbol, name))
            return symbol is UnitSymbol
                ? $"'{name}' je već zauzeto kao ime procedure ili promenljive u fajlu"
                : $"'{name}' je već zauzeto u ovoj jedinici, njenom hostu ili kao ime procedure";

        return null;
    }
}