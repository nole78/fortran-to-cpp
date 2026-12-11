using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Declarations;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.CodeGen.Statements;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Generation;

/// <summary>
/// Translates the AST and the <see cref="SemanticModel"/> into C++: the header, prototypes of all procedures, their
/// definitions, then <c>main</c>. Every call to <see cref="Generate"/> starts with a new writer and new emitters,
/// so consecutive calls (e.g. for several files) do not share output.
/// </summary>
/// <param name="names">
/// C++ variable names (<c>Transpiler</c> builds the map, and AI suggestions may change it). Names CodeGen introduces
/// itself (<c>i_stop</c>, <c>a_host</c>) are recorded in it through <see cref="CppNameMap.Generated"/>, so they do not collide
/// with any name in the map.
/// </param>
public partial class CodeGenerator(
    DiagnosticBag diagnostics,
    SemanticModel model,
    CompilationUnit compilationUnit,
    CppNameMap names)
{
    private CppWriter _cppWriter = new();
    // Standard headers the emitted code asked for; known only once everything is emitted
    private readonly SortedSet<string> _headers = new(StringComparer.Ordinal);

    /// <exception cref="InvalidOperationException">
    /// The model does not match the AST (e.g. <c>CONTAINS</c> in a procedure, which the analyzer rejects).
    /// </exception>
    public string? Generate()
    {
        if (!diagnostics.CanGenerate)
            return null;

        _cppWriter = new CppWriter();
        _headers.Clear();
        // Statements come from the AST, and declarations from the symbols (decision from 2026-12-02 #1)
        var units = compilationUnit.Units;
        var programs = units.OfType<MainProgram>().ToList();
        var hosts = new HostVariableAnalyzer(model, programs.Select(model.GetUnit).FirstOrDefault(), names);
        var procedures = units
            .SelectMany(unit => unit is MainProgram ? unit.Contains.AsEnumerable() : [(Procedure)unit])
            .ToList();

        // Prototypes, so the order of definitions does not matter (mutual calls and recursion)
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

        // Program variables are local to main (decisions.md, "More readable generated code" #1)
        _cppWriter.OpenBlock("int main()");
        GenerateBody(node, program, hosts, variables);
        _cppWriter.CloseBlock();
    }

    private void GenerateProcedure(Procedure node, HostVariableAnalyzer hosts)
    {
        var procedure = model.GetUnit(node);
        var result = procedure.Kind == UnitKind.Function ? ResultOf(procedure) : null;
        // A len=* result is already reported, and DeclEmitter cannot declare it
        var variables = DeclaredVariables(node, procedure)
            .Where(variable => variable != result || !IsStringWithoutLength(variable))
            .ToList();

        _cppWriter.OpenBlock(Signature(procedure, hosts));
        GenerateBody(node, procedure, hosts, variables);
        // A RETURN at the end of the body already returns the result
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

        // In declaration order: dummy array bounds may use a local constant, and a local declaration may use an array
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
    /// Variables that get a line in the body: all except scalar dummy arguments (they are only in the signature) and
    /// function type declarations (<c>integer :: kvadrat</c> alongside an external function), which would shadow the
    /// function in C++. A dummy array stays, because it gets its bounds in the body.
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

    // The runtime, then the standard headers the code uses (decisions.md, "Intrinsics in CodeGen")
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
