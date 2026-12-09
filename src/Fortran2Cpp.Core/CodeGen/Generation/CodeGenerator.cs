using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Declarations;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.CodeGen.Statements;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Generation;

/// <summary>
/// Prevodi AST i <see cref="SemanticModel"/> u C++: zaglavlje, prototipovi svih procedura, njihove
/// definicije, pa <c>main</c>. Svaki poziv <see cref="Generate"/> počinje sa novim writer-om i emiterima,
/// pa uzastopni pozivi (npr. za više fajlova) ne dele izlaz.
/// </summary>
/// <param name="names">
/// C++ imena promenljivih (<c>Transpiler</c> je gradi, a AI predlozi je mogu promeniti). Imena koja CodeGen sam
/// uvodi (<c>i_stop</c>, <c>a_host</c>) upisuje u nju preko <see cref="CppNameMap.Generated"/>, pa se ne sudaraju
/// ni sa jednim imenom iz mape.
/// </param>
public partial class CodeGenerator(
    DiagnosticBag diagnostics,
    SemanticModel model,
    CompilationUnit compilationUnit,
    CppNameMap names)
{
    private CppWriter _cppWriter = new();
    // Standardna zaglavlja koja je tražio emitovan kod; poznata su tek kad se sve emituje
    private readonly SortedSet<string> _headers = new(StringComparer.Ordinal);

    /// <exception cref="InvalidOperationException">
    /// Model nije saglasan sa AST-om (npr. <c>CONTAINS</c> u proceduri, koji analizator odbija).
    /// </exception>
    public string? Generate()
    {
        if (!diagnostics.CanGenerate)
            return null;

        _cppWriter = new CppWriter();
        _headers.Clear();
        // Naredbe se uzimaju iz AST-a, a deklaracije iz simbola (odluka od 2026-12-02 #1)
        var units = compilationUnit.Units;
        var programs = units.OfType<MainProgram>().ToList();
        var hosts = new HostVariableAnalyzer(model, programs.Select(model.GetUnit).FirstOrDefault(), names);
        var procedures = units
            .SelectMany(unit => unit is MainProgram ? unit.Contains.AsEnumerable() : [(Procedure)unit])
            .ToList();

        // Prototipovi, da redosled definicija ne bude bitan (međusobni pozivi i rekurzija)
        foreach (var procedure in procedures)
        {
            Check(model.GetUnit(procedure), units);
            _cppWriter.WriteLine($"{Signature(model.GetUnit(procedure), hosts)};");
        }

        foreach (var procedure in procedures)
        {
            _cppWriter.WriteEmptyLine();
            GenerateProcedure(procedure, hosts);
        }

        if (procedures.Count > 0 && programs.Count > 0)
            _cppWriter.WriteEmptyLine();
        foreach (var program in programs)
            GenerateProgram(program, hosts);

        return diagnostics.CanGenerate ? Preamble() + _cppWriter.GetCode() : null;
    }

    private void GenerateProgram(MainProgram node, HostVariableAnalyzer hosts)
    {
        var program = model.GetUnit(node);
        var variables = DeclaredVariables(node, program);

        // Promenljive programa su lokalne u main-u (odluke.md, „Čitljiviji generisani kod” #1)
        _cppWriter.OpenBlock("int main()");
        GenerateBody(node, program, hosts, variables);
        _cppWriter.CloseBlock();
    }

    private void GenerateProcedure(Procedure node, HostVariableAnalyzer hosts)
    {
        var procedure = model.GetUnit(node);
        var result = procedure.Kind == UnitKind.Function ? ResultOf(procedure) : null;
        // Rezultat len=* je već prijavljen, a DeclEmitter ga ne ume da deklariše
        var variables = DeclaredVariables(node, procedure)
            .Where(variable => variable != result || !IsStringWithoutLength(variable))
            .ToList();

        _cppWriter.OpenBlock(Signature(procedure, hosts));
        GenerateBody(node, procedure, hosts, variables);
        // RETURN na kraju tela već vraća rezultat
        if (result is not null && node.Body.LastOrDefault() is not ReturnStmt)
            _cppWriter.WriteLine($"return {names.Get(result)};");
        _cppWriter.CloseBlock();
    }

    private void GenerateBody(ProgramUnit node, UnitSymbol unit, HostVariableAnalyzer hosts,
        IReadOnlyList<VariableSymbol> variables)
    {
        var scope = new ProcedureScope(unit, hosts);
        var exprEmitter = new ExprEmitter(diagnostics, model, scope, names);
        var declEmitter = new DeclEmitter(_cppWriter, exprEmitter, diagnostics, model);
        var stmtEmitter = new StmtEmitter(_cppWriter, exprEmitter, diagnostics, model, scope);

        // Redom deklarisanja: granice dummy niza mogu da koriste lokalnu konstantu, a lokalna deklaracija niz
        foreach (var variable in variables)
        {
            if (variable.Kind == VariableKind.Dummy)
                declEmitter.EmitDummyBounds(variable);
            else
                declEmitter.Emit(variable);
        }

        var hasMore = node.Body.Length > 0 || unit.Kind == UnitKind.Function;
        if (variables.Count > 0 && hasMore)
            _cppWriter.WriteEmptyLine();

        foreach (var stmt in node.Body)
            stmtEmitter.Emit(stmt);

        _headers.UnionWith(exprEmitter.RequiredHeaders);
    }

    /// <summary>
    /// Promenljive koje dobijaju red u telu: sve osim skalarnih dummy argumenata (oni su samo u potpisu) i
    /// deklaracija tipa funkcije (<c>integer :: kvadrat</c> uz eksternu funkciju), koje bi u C++-u zaklonile
    /// funkciju. Dummy niz ostaje, jer u telu dobija granice.
    /// </summary>
    private List<VariableSymbol> DeclaredVariables(ProgramUnit node, UnitSymbol unit)
    {
        var calledFunctions = AstWalker.Statements(node.Body)
            .SelectMany(AstWalker.Expressions)
            .SelectMany(AstWalker.SubExpressions)
            .OfType<NameOrCall>()
            .Where(call => model.GetSymbol(call) is UnitSymbol)
            .Select(call => call.Name)
            .ToHashSet();

        return unit.Variables
            .Where(variable => variable.Kind != VariableKind.Dummy || variable.Type.IsArray)
            .Where(variable => !(variable.Kind == VariableKind.Local && !variable.Type.IsArray
                                 && variable.Initializer is null && calledFunctions.Contains(variable.Name)))
            .ToList();
    }

    // Runtime, pa standardna zaglavlja koja kod koristi (odluke.md, „Intrinsici u CodeGen-u”)
    private string Preamble()
    {
        var writer = new CppWriter();
        writer.WriteLine("#include \"f2c/runtime.hpp\"");
        foreach (var header in _headers)
            writer.WriteLine($"#include <{header}>");
        writer.WriteEmptyLine();
        writer.WriteLine("using namespace f2c;");
        writer.WriteEmptyLine();
        return writer.GetCode();
    }
}
