using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Generation;

/// <summary>
/// Computes which program variables each internal procedure uses, so it can receive them as parameters
/// (decisions.md, "More readable generated code" #1). A procedure also receives those used by the procedures it
/// calls, because it passes them on. Everything is read from the <see cref="SemanticModel"/>.
/// </summary>
public sealed class HostVariableAnalyzer
{
    private readonly Dictionary<UnitSymbol, IReadOnlyList<VariableSymbol>> _hostVariables = [];
    private readonly CppNameMap _names;

    /// <param name="program">The main program; <c>null</c> when the file has none, so there are no host variables either.</param>
    /// <param name="names">C++ names; without it they are built from the model (<see cref="CppNameMap.Build"/>).</param>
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

        // Fixed point: the sets only grow, so the loop ends even when procedures call each other in a cycle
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
    /// The procedure's host variables, in the same order as in the program's <c>UnitSymbol.Variables</c>. Empty for the program and
    /// an external procedure.
    /// </summary>
    public IReadOnlyList<VariableSymbol> Of(UnitSymbol procedure) =>
        _hostVariables.GetValueOrDefault(procedure) ?? [];

    /// <summary>
    /// The name under which a host variable is available in <paramref name="unit"/>. That is its C++ name from
    /// <see cref="CppNameMap"/>, except when the unit has its own variable with the same name and only passes the host variable
    /// on: then <c>name_host</c>, and if that is taken <c>name_host2</c> (<see cref="CppNameMap.Generated"/>).
    /// </summary>
    public string NameIn(UnitSymbol unit, VariableSymbol hostVariable)
    {
        var name = _names.Get(hostVariable);
        if (unit == hostVariable.Owner || unit.Lookup(hostVariable.Name) is null)
            return name;

        return _names.Generated(unit, hostVariable, name + "_host");
    }

    // Host variables the procedure uses itself, and the internal procedures it calls
    private static void Collect(SemanticModel model, UnitSymbol program, UnitSymbol procedure,
        HashSet<VariableSymbol> used, HashSet<UnitSymbol> calls)
    {
        var body = AstWalker.Statements(procedure.Node.Body).ToList();

        // Array bounds and initializers in the procedure's declarations may use host constants
        var declarations = procedure.Variables.SelectMany(variable =>
            (variable.Type.IsArray ? variable.Type.Dims.SelectMany(dim => new[] { dim.Lower, dim.Upper }) : [])
            .Concat(variable.Initializer is { } initializer ? [initializer] : []));

        var expressions = body.SelectMany(AstWalker.Expressions)
            .Concat(declarations)
            .SelectMany(AstWalker.SubExpressions);

        // Statements that bind to a symbol themselves: the DO loop variable and the subroutine in a CALL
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
