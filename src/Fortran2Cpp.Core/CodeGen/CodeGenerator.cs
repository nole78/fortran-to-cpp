using System.Diagnostics.CodeAnalysis;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen;

/// <summary>
/// Prevodi AST i <see cref="SemanticModel"/> u C++. Svaki poziv <see cref="Generate"/> počinje sa novim
/// writer-om i emiterima, pa uzastopni pozivi (npr. za više fajlova) ne dele izlaz.
/// </summary>
public class CodeGenerator
{
    private readonly DiagnosticBag _diagnostics;
    private readonly SemanticModel _model;
    private readonly CompilationUnit _compilationUnit;
    private CppWriter _cppWriter;
    private ExprEmitter _exprEmitter;
    private StmtEmitter _stmtEmitter;
    private DeclEmitter _declEmitter;

    public CodeGenerator(DiagnosticBag diagnostics, SemanticModel model, CompilationUnit compilationUnit)
    {
        _diagnostics = diagnostics;
        _model = model;
        _compilationUnit = compilationUnit;
        CreateWriterAndEmitters();
    }

    // Emiteri pišu u writer koji dobiju, pa se uz novi writer prave i novi emiteri
    [MemberNotNull(nameof(_cppWriter), nameof(_exprEmitter), nameof(_stmtEmitter), nameof(_declEmitter))]
    private void CreateWriterAndEmitters()
    {
        _cppWriter = new CppWriter();
        _exprEmitter = new ExprEmitter(_diagnostics, _model);
        _stmtEmitter = new StmtEmitter(_cppWriter, _exprEmitter, _diagnostics, _model);
        _declEmitter = new DeclEmitter(_cppWriter, _exprEmitter, _diagnostics, _model);
    }

    public string? Generate()
    {
        if (!_diagnostics.CanGenerate)
            return null;

        CreateWriterAndEmitters();
        AddRuntimeLibrary();
        foreach (var unit in _compilationUnit.Units)
        {
            GenerateUnit(unit);
        }

        return _diagnostics.CanGenerate ? _cppWriter.GetCode() : null;
    }

    private void GenerateUnit(ProgramUnit unit)
    {
        var unitSymbol = _model.GetUnit(unit);
        if (unitSymbol.Kind != UnitKind.Program)
        {
            _diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"{unit.Name} nije podržan u CodeGen", unit.Span);
            return;
        }
        
        foreach(var internalUnit in unitSymbol.Internal)
        {
            _diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"Interna {internalUnit.Name} nije podržana u CodeGen", internalUnit.Node.Span);
        }
        
        // Generates main block with variables at the beggining of it
        _cppWriter.OpenBlock("int main()");
        GenerateDeclarations(unitSymbol.Variables);
        if (unitSymbol.Variables.Count > 0 && unit.Body.Length > 0)
            _cppWriter.WriteEmptyLine();
        GenerateStatements(unit.Body);
        _cppWriter.CloseBlock();
    }
    
    private void AddRuntimeLibrary()
    {
        _cppWriter.WriteLine("#include \"f2c/runtime.hpp\"");
        _cppWriter.WriteEmptyLine();
        _cppWriter.WriteLine("using namespace f2c;");
        _cppWriter.WriteEmptyLine();
    }

    private void GenerateDeclarations(IReadOnlyList<VariableSymbol> variables)
    {
        foreach (var decl in variables)
        {
            _declEmitter.Emit(decl);
        }
    }

    private void GenerateStatements(IReadOnlyList<Stmt> stmts)
    {
        foreach (var stmt in stmts)
        {
            _stmtEmitter.Emit(stmt);
        }
    }
}