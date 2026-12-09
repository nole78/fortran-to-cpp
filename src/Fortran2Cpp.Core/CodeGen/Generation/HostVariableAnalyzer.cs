using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Generation;

/// <summary>
/// Računa koje promenljive programa koristi svaka interna procedura, da bi ih dobila kao parametre
/// (odluke.md, „Čitljiviji generisani kod” #1). Procedura dobija i one koje koriste procedure koje ona
/// poziva, jer im ih ona prosleđuje. Sve se čita iz <see cref="SemanticModel"/>-a.
/// </summary>
public sealed class HostVariableAnalyzer
{
    private readonly Dictionary<UnitSymbol, IReadOnlyList<VariableSymbol>> _hostVariables = [];
    private readonly CppNameMap _names;

    /// <param name="program">Glavni program; <c>null</c> kad ga fajl nema, pa nema ni host promenljivih.</param>
    /// <param name="names">C++ imena; bez nje se gradi iz modela (<see cref="CppNameMap.Build"/>).</param>
    public HostVariableAnalyzer(SemanticModel model, UnitSymbol? program, CppNameMap? names = null)
    {
        _names = names ?? CppNameMap.Build(model);
        if (program is null)
            return;

        var used = new Dictionary<UnitSymbol, HashSet<VariableSymbol>>();
        var calls = new Dictionary<UnitSymbol, HashSet<UnitSymbol>>();
        foreach (var procedure in program.Internal)
        {
            used[procedure] = [];
            calls[procedure] = [];
            Collect(model, program, procedure, used[procedure], calls[procedure]);
        }

        // Fiksna tačka: skupovi samo rastu, pa se petlja završava i kad se procedure pozivaju u krug
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var procedure in program.Internal)
            foreach (var callee in calls[procedure])
            {
                var before = used[procedure].Count;
                used[procedure].UnionWith(used[callee]);
                changed |= used[procedure].Count != before;
            }
        }

        foreach (var procedure in program.Internal)
            _hostVariables[procedure] = program.Variables.Where(used[procedure].Contains).ToList();
    }

    /// <summary>
    /// Host promenljive procedure, redom kao u <c>UnitSymbol.Variables</c> programa. Prazno za program i
    /// eksternu proceduru.
    /// </summary>
    public IReadOnlyList<VariableSymbol> Of(UnitSymbol procedure) =>
        _hostVariables.GetValueOrDefault(procedure) ?? [];

    /// <summary>
    /// Pod kojim imenom je host promenljiva dostupna u <paramref name="unit"/>. To je njeno C++ ime iz
    /// <see cref="CppNameMap"/>, osim kad jedinica ima svoju promenljivu istog imena, a host promenljivu samo
    /// prosleđuje dalje: tada <c>ime_host</c>, a ako je zauzeto <c>ime_host2</c> (<see cref="CppNameMap.Generated"/>).
    /// </summary>
    public string NameIn(UnitSymbol unit, VariableSymbol hostVariable)
    {
        var name = _names.Get(hostVariable);
        if (unit == hostVariable.Owner || unit.Lookup(hostVariable.Name) is null)
            return name;

        return _names.Generated(unit, hostVariable, name + "_host");
    }

    // Host promenljive koje procedura koristi sama i interne procedure koje poziva
    private static void Collect(SemanticModel model, UnitSymbol program, UnitSymbol procedure,
        HashSet<VariableSymbol> used, HashSet<UnitSymbol> calls)
    {
        var body = AstWalker.Statements(procedure.Node.Body).ToList();

        // Granice nizova i inicijalizatori u deklaracijama procedure mogu da koriste host konstante
        var declarations = procedure.Variables.SelectMany(variable =>
            (variable.Type.IsArray ? variable.Type.Dims.SelectMany(dim => new[] { dim.Lower, dim.Upper }) : [])
            .Concat(variable.Initializer is { } initializer ? [initializer] : []));

        var expressions = body.SelectMany(AstWalker.Expressions)
            .Concat(declarations)
            .SelectMany(AstWalker.SubExpressions);

        // Naredbe koje se same vezuju za simbol: promenljiva DO petlje i potprogram u CALL-u
        var nodes = body.Where(stmt => stmt is DoLoop or CallStmt).Concat<Node>(expressions);

        foreach (var node in nodes)
        {
            switch (model.GetSymbol(node))
            {
                case VariableSymbol variable when variable.Owner == program:
                    used.Add(variable);
                    break;
                case UnitSymbol callee when callee.Host == program:
                    calls.Add(callee);
                    break;
            }
        }
    }
}
