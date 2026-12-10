using System.Runtime.CompilerServices;

namespace Fortran2Cpp.Core.Semantics;

public sealed class CppNameMap
{
    // Ključne reči C++20 i alternativni tokeni.
    private static readonly HashSet<string> CppKeywords = new(StringComparer.Ordinal)
    {
        "alignas", "alignof", "and", "and_eq", "asm", "auto", "bitand", "bitor", "bool", "break",
        "case", "catch", "char", "char8_t", "char16_t", "char32_t", "class", "compl", "concept",
        "const", "consteval", "constexpr", "constinit", "const_cast", "continue", "co_await",
        "co_return", "co_yield", "decltype", "default", "delete", "do", "double", "dynamic_cast",
        "else", "enum", "explicit", "export", "extern", "false", "float", "for", "friend", "goto",
        "if", "inline", "int", "long", "mutable", "namespace", "new", "noexcept", "not", "not_eq",
        "nullptr", "operator", "or", "or_eq", "private", "protected", "public", "register",
        "reinterpret_cast", "requires", "return", "short", "signed", "sizeof", "static",
        "static_assert", "static_cast", "struct", "switch", "template", "this", "thread_local",
        "throw", "true", "try", "typedef", "typeid", "typename", "union", "unsigned", "using",
        "virtual", "void", "volatile", "wchar_t", "while", "xor", "xor_eq",
    };

    // Imena koja generisani kod koristi: main, prostori imena i runtime (using namespace f2c;).
    // TODO: uskladiti sa runtime/ zaglavljima kad se doda nova funkcija.
    private static readonly HashSet<string> ReservedNames = new(StringComparer.Ordinal)
    {
        "main", "std", "f2c", "ipow", "rpow", "concat", "compare", "stop",
    };

    private readonly Dictionary<Symbol, string> _names = [];
    private readonly Dictionary<Symbol, HashSet<string>> _scopeOf = [];   // zauzeta imena stabla jedinica
    private readonly Dictionary<UnitSymbol, HashSet<string>> _unitScope = [];   // isti skup, po jedinici
    // Vlasnik se poredi po referenci, kao čvor u SemanticModel-u (ugovor #3): dve petlje istog sadržaja
    // su i dalje dve petlje, iako su jednaki record-i
    private readonly Dictionary<(UnitSymbol Unit, object Owner, string BaseName), string> _generated =
        new(new GeneratedKeyComparer());
    // Imena procedura u fajlu: Fortran ime i svako C++ ime koje je procedura imala
    private readonly HashSet<string> _procedureNames = new(StringComparer.OrdinalIgnoreCase);

    private CppNameMap() { }

    /// <summary>Ime koje nije dozvoljeno kao ime promenljive u C++-u (ključna reč, main, runtime).</summary>
    public static bool IsReserved(string name) =>
        CppKeywords.Contains(name) || ReservedNames.Contains(name);

    /// <summary>C++ ime simbola. Baca izuzetak ako simbola nema u mapi (greška u pozivaocu).</summary>
    public string Get(Symbol symbol) =>
        _names.TryGetValue(symbol, out var name)
            ? name
            : throw new InvalidOperationException($"Simbol '{symbol.Name}' nema C++ ime u CppNameMap.");

    public bool TryGet(Symbol symbol, out string name) => _names.TryGetValue(symbol, out name!);

    /// <summary>Svi simboli u mapi (za validator i ispis).</summary>
    public IReadOnlyCollection<Symbol> Symbols => _names.Keys;

    /// <summary>
    /// Da li je ime zauzeto za dati simbol: ključna reč, main, runtime ime, ime procedure u fajlu
    /// ili ime koje u istom stablu jedinica (jedinica, njen host i interne procedure) već koristi
    /// neka promenljiva. Za proceduru je zauzeto ime svake promenljive u fajlu, jer je funkcija u C++-u
    /// vidljiva svuda, a lokalna promenljiva istog imena bi je zaklonila. Ime koje je simbol imao pre
    /// zamene ostaje zauzeto (bezbednije).
    /// </summary>
    public bool IsTaken(Symbol symbol, string name) =>
        IsReserved(name)
        || _procedureNames.Contains(name)
        || (symbol is UnitSymbol
            ? UsedByAnyVariable(name)
            : _scopeOf.TryGetValue(symbol, out var scope) && scope.Contains(name));

    /// <summary>
    /// Menja ime simbola. Ne proverava ništa, proveru radi <c>NameValidator</c> pre poziva.
    /// Za funkciju bez <c>RESULT</c> menja i ime promenljive rezultata, koja se zove kao funkcija.
    /// </summary>
    /// <exception cref="InvalidOperationException">Simbol nije u mapi (greška u pozivaocu).</exception>
    public void Replace(Symbol symbol, string newName)
    {
        if (!_names.ContainsKey(symbol))
            throw new InvalidOperationException($"Simbol '{symbol.Name}' nema C++ ime u CppNameMap.");

        _names[symbol] = newName;
        if (_scopeOf.TryGetValue(symbol, out var scope)) scope.Add(newName);

        if (symbol is UnitSymbol procedure)
        {
            _procedureNames.Add(newName);
            if (ResultNamedAfter(procedure) is { } result)
                Replace(result, newName);
        }
    }

    /// <summary>
    /// Ime koje CodeGen sam uvodi (privremena promenljiva <c>DO</c> petlje, alias host promenljive):
    /// <paramref name="baseName"/>, a ako je zauzeto <c>baseName2</c>, <c>baseName3</c>... Ime se upisuje kao
    /// zauzeto u stablu jedinica kojem <paramref name="unit"/> pripada, pa ga ne dobija ni sledeće uvedeno ime ni
    /// zamena (<see cref="IsTaken"/>). Isti <paramref name="owner"/> i <paramref name="baseName"/> uvek vraćaju
    /// isto ime, pa ponovljeno generisanje istog čvora daje isti kod.
    /// </summary>
    /// <param name="owner">Ono čemu ime pripada, npr. čvor <c>DoLoop</c>; poredi se po referenci.</param>
    /// <exception cref="InvalidOperationException">Jedinica nije u mapi (greška u pozivaocu).</exception>
    public string Generated(UnitSymbol unit, object owner, string baseName)
    {
        if (_generated.TryGetValue((unit, owner, baseName), out var existing))
            return existing;
        if (!_unitScope.TryGetValue(unit, out var scope))
            throw new InvalidOperationException($"Jedinica '{unit.Name}' nije u CppNameMap.");

        var candidate = baseName;
        for (var i = 2; IsReserved(candidate) || _procedureNames.Contains(candidate) || scope.Contains(candidate); i++)
            candidate = $"{baseName}{i}";

        scope.Add(candidate);
        _generated[(unit, owner, baseName)] = candidate;
        return candidate;
    }

    /// <summary>Deterministička imena za sve promenljive i procedure iz modela.</summary>
    public static CppNameMap Build(SemanticModel model)
    {
        var map = new CppNameMap();

        // model.Units su jedinice najvišeg nivoa, interne su u UnitSymbol.Internal.
        var roots = model.Units.Where(u => u.Host is null).ToList();

        // Imena procedura u fajlu. Program se u C++-u zove main, pa njegovo ime nije zauzeto.
        var procedures = roots.SelectMany(Flatten).Where(u => u.Kind != UnitKind.Program).ToList();
        foreach (var unit in procedures)
            map._procedureNames.Add(unit.Node.Name);

        // Procedura sa zauzetim imenom ne sme da dobije ime nijedne promenljive u fajlu
        var allVariables = new HashSet<string>(
            roots.SelectMany(Flatten).SelectMany(u => u.Variables).Select(v => v.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var unit in procedures)
        {
            var name = IsReserved(unit.Name) ? map.FreeName(unit.Name, allVariables) : unit.Name;
            map._names[unit] = name;
            map._procedureNames.Add(name);
        }

        foreach (var root in roots)
            map.AddTree(Flatten(root).ToList());

        return map;
    }

    /// <summary>Promenljiva rezultata funkcije bez <c>RESULT</c>, koja nosi ime funkcije; inače <c>null</c>.</summary>
    private static VariableSymbol? ResultNamedAfter(UnitSymbol unit) =>
        unit.Result is { } result && result.Name == unit.Name ? result : null;

    private bool UsedByAnyVariable(string name) => _unitScope.Values.Any(scope => scope.Contains(name));

    /// <summary>Jedinica i sve njene interne procedure (rekurzivno).</summary>
    private static IEnumerable<UnitSymbol> Flatten(UnitSymbol unit)
    {
        yield return unit;
        foreach (var inner in unit.Internal)
            foreach (var u in Flatten(inner))
                yield return u;
    }

    /// <summary>
    /// Jedna jedinica sa svojim internim procedurama. Sve što je u C++-u vidljivo jedno drugom
    /// (host promenljive su reference u internim procedurama) deli skup zauzetih imena.
    /// </summary>
    private void AddTree(List<UnitSymbol> units)
    {
        var variables = units.SelectMany(u => u.Variables).ToList();   // <-- ako je Variables rečnik: .Values

        // Prvo se rezervišu sva originalna Fortran imena, da zamena nikad ne zauzme tuđe ime.
        var scope = new HashSet<string>(variables.Select(v => v.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var unit in units)
            _unitScope[unit] = scope;

        foreach (var v in variables)
        {
            _scopeOf[v] = scope;

            // Rezultat funkcije bez RESULT se zove kao funkcija, i u C++-u
            if (ResultNamedAfter(v.Owner) == v)
            {
                _names[v] = _names[v.Owner];
                scope.Add(_names[v]);
                continue;
            }

            var name = v.Name;

            // Rezultat funkcije se zove isto kao funkcija pa ime procedure ne važi za njega.
            var clashesWithProcedure = v.Kind != VariableKind.FunctionResult && _procedureNames.Contains(name);

            if (IsReserved(name) || clashesWithProcedure)
                name = FreeName(name, scope);

            _names[v] = name;
        }
    }

    /// <summary><c>ime_</c>, a ako je zauzeto <c>ime_2</c>, <c>ime_3</c>...</summary>
    private string FreeName(string name, HashSet<string> scope)
    {
        var candidate = name + "_";
        for (var i = 2; IsReserved(candidate) || _procedureNames.Contains(candidate) || scope.Contains(candidate); i++)
            candidate = $"{name}_{i}";

        scope.Add(candidate);
        return candidate;
    }

    private sealed class GeneratedKeyComparer : IEqualityComparer<(UnitSymbol Unit, object Owner, string BaseName)>
    {
        public bool Equals((UnitSymbol Unit, object Owner, string BaseName) x, (UnitSymbol Unit, object Owner, string BaseName) y) =>
            ReferenceEquals(x.Unit, y.Unit) && ReferenceEquals(x.Owner, y.Owner) && x.BaseName == y.BaseName;

        public int GetHashCode((UnitSymbol Unit, object Owner, string BaseName) key) =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(key.Unit), RuntimeHelpers.GetHashCode(key.Owner), key.BaseName);
    }
}
