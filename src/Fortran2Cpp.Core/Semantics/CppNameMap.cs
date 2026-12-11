using System.Runtime.CompilerServices;

namespace Fortran2Cpp.Core.Semantics;

public sealed class CppNameMap
{
    // C++20 keywords and alternative tokens.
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

    // Names the generated code uses: main, namespaces and the runtime (using namespace f2c;).
    // TODO: keep in sync with the runtime/ headers when a new function is added.
    private static readonly HashSet<string> ReservedNames = new(StringComparer.Ordinal)
    {
        "main", "std", "f2c", "ipow", "rpow", "concat", "compare", "stop",
    };

    private readonly Dictionary<Symbol, string> _names = [];
    private readonly Dictionary<Symbol, HashSet<string>> _scopeOf = [];   // taken names of the unit tree
    private readonly Dictionary<UnitSymbol, HashSet<string>> _unitScope = [];   // the same set, per unit
    // The owner is compared by reference, like a node in the SemanticModel (contract #3): two loops with the same
    // content are still two loops, even though they are equal records
    private readonly Dictionary<(UnitSymbol Unit, object Owner, string BaseName), string> _generated =
        new(new GeneratedKeyComparer());
    // Procedure names in the file: the Fortran name and every C++ name the procedure has had
    private readonly HashSet<string> _procedureNames = new(StringComparer.OrdinalIgnoreCase);

    private CppNameMap() { }

    /// <summary>A name that is not allowed as a variable name in C++ (keyword, main, runtime).</summary>
    public static bool IsReserved(string name) =>
        CppKeywords.Contains(name) || ReservedNames.Contains(name);

    /// <summary>The symbol's C++ name. Throws if the symbol is not in the map (a bug in the caller).</summary>
    public string Get(Symbol symbol) =>
        _names.TryGetValue(symbol, out var name)
            ? name
            : throw new InvalidOperationException($"Symbol '{symbol.Name}' has no C++ name in CppNameMap.");

    public bool TryGet(Symbol symbol, out string name) => _names.TryGetValue(symbol, out name!);

    /// <summary>All symbols in the map (for the validator and the output).</summary>
    public IReadOnlyCollection<Symbol> Symbols => _names.Keys;

    /// <summary>
    /// Whether a name is taken for the given symbol: a keyword, main, a runtime name, a procedure name in the file,
    /// or a name already used by some variable in the same unit tree (the unit, its host and internal procedures).
    /// For a procedure, the name of every variable in the file is taken, because a function in C++ is
    /// visible everywhere, and a local variable with the same name would shadow it. The name the symbol had before
    /// a replacement stays taken (safer).
    /// </summary>
    public bool IsTaken(Symbol symbol, string name) =>
        IsReserved(name)
        || _procedureNames.Contains(name)
        || (symbol is UnitSymbol
            ? UsedByAnyVariable(name)
            : _scopeOf.TryGetValue(symbol, out var scope) && scope.Contains(name));

    /// <summary>
    /// Changes the symbol's name. Checks nothing; <c>NameValidator</c> does the checking before the call.
    /// For a function without <c>RESULT</c> it also changes the name of the result variable, which is named after the function.
    /// </summary>
    /// <exception cref="InvalidOperationException">The symbol is not in the map (a bug in the caller).</exception>
    public void Replace(Symbol symbol, string newName)
    {
        if (!_names.ContainsKey(symbol))
            throw new InvalidOperationException($"Symbol '{symbol.Name}' has no C++ name in CppNameMap.");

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
    /// A name that CodeGen introduces itself (a <c>DO</c> loop temporary, a host variable alias):
    /// <paramref name="baseName"/>, and if that is taken <c>baseName2</c>, <c>baseName3</c>... The name is recorded as
    /// taken in the unit tree that <paramref name="unit"/> belongs to, so neither the next introduced name nor a
    /// replacement gets it (<see cref="IsTaken"/>). The same <paramref name="owner"/> and <paramref name="baseName"/> always return
    /// the same name, so generating the same node again gives the same code.
    /// </summary>
    /// <param name="owner">What the name belongs to, e.g. a <c>DoLoop</c> node; compared by reference.</param>
    /// <exception cref="InvalidOperationException">The unit is not in the map (a bug in the caller).</exception>
    public string Generated(UnitSymbol unit, object owner, string baseName)
    {
        if (_generated.TryGetValue((unit, owner, baseName), out var existing))
            return existing;
        if (!_unitScope.TryGetValue(unit, out var scope))
            throw new InvalidOperationException($"Unit '{unit.Name}' is not in CppNameMap.");

        var candidate = baseName;
        for (var i = 2; IsReserved(candidate) || _procedureNames.Contains(candidate) || scope.Contains(candidate); i++)
            candidate = $"{baseName}{i}";

        scope.Add(candidate);
        _generated[(unit, owner, baseName)] = candidate;
        return candidate;
    }

    /// <summary>Deterministic names for every variable and procedure in the model.</summary>
    public static CppNameMap Build(SemanticModel model)
    {
        var map = new CppNameMap();

        // model.Units are the top-level units; internal ones are in UnitSymbol.Internal.
        var roots = model.Units.Where(u => u.Host is null).ToList();

        // Procedure names in the file. The program is called main in C++, so its name is not taken.
        var procedures = roots.SelectMany(Flatten).Where(u => u.Kind != UnitKind.Program).ToList();
        foreach (var unit in procedures)
            map._procedureNames.Add(unit.Node.Name);

        // A procedure with a taken name must not get the name of any variable in the file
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

    /// <summary>The result variable of a function without <c>RESULT</c>, which carries the function's name; otherwise <c>null</c>.</summary>
    private static VariableSymbol? ResultNamedAfter(UnitSymbol unit) =>
        unit.Result is { } result && result.Name == unit.Name ? result : null;

    private bool UsedByAnyVariable(string name) => _unitScope.Values.Any(scope => scope.Contains(name));

    /// <summary>A unit and all of its internal procedures (recursively).</summary>
    private static IEnumerable<UnitSymbol> Flatten(UnitSymbol unit)
    {
        yield return unit;
        foreach (var inner in unit.Internal)
            foreach (var u in Flatten(inner))
                yield return u;
    }

    /// <summary>
    /// One unit with its internal procedures. Everything that is visible to each other in C++
    /// (host variables are references in internal procedures) shares one set of taken names.
    /// </summary>
    private void AddTree(List<UnitSymbol> units)
    {
        var variables = units.SelectMany(u => u.Variables).ToList();   // <-- if Variables is a dictionary: .Values

        // All original Fortran names are reserved first, so a replacement never takes someone else's name.
        var scope = new HashSet<string>(variables.Select(v => v.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var unit in units)
            _unitScope[unit] = scope;

        foreach (var v in variables)
        {
            _scopeOf[v] = scope;

            // A function result without RESULT is named after the function, in C++ too
            if (ResultNamedAfter(v.Owner) == v)
            {
                _names[v] = _names[v.Owner];
                scope.Add(_names[v]);
                continue;
            }

            var name = v.Name;

            // The function result has the same name as the function, so the procedure name does not count as taken for it.
            var clashesWithProcedure = v.Kind != VariableKind.FunctionResult && _procedureNames.Contains(name);

            if (IsReserved(name) || clashesWithProcedure)
                name = FreeName(name, scope);

            _names[v] = name;
        }
    }

    /// <summary><c>name_</c>, and if that is taken <c>name_2</c>, <c>name_3</c>...</summary>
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
