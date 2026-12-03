using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen;

/// <summary>
/// Prevodi AST i <see cref="SemanticModel"/> u C++. Jedna instanca je za jedan prevod: writer i emiteri
/// se prave u konstruktoru i ne dele se između dva poziva <see cref="Generate"/>.
/// </summary>
public class CodeGenerator
{
    private readonly DiagnosticBag _diagnostics;
    private readonly SemanticModel _model;
    private readonly CompilationUnit _compilationUnit;
    private readonly CppWriter _cppWriter;
    private readonly ExprEmitter _exprEmitter;
    private readonly StmtEmitter _stmtEmitter;
    private readonly DeclEmitter _declEmitter;

    public CodeGenerator(DiagnosticBag diagnostics, SemanticModel model, CompilationUnit compilationUnit)
    {
        _diagnostics = diagnostics;
        _model = model;
        _compilationUnit = compilationUnit;

        _cppWriter = new CppWriter();
        _exprEmitter = new ExprEmitter(diagnostics);
        _stmtEmitter = new StmtEmitter(_cppWriter, _exprEmitter, diagnostics, model);
        _declEmitter = new DeclEmitter(_cppWriter, _exprEmitter, diagnostics, model);
    }

    public string? Generate()
    {
        if (!_diagnostics.CanGenerate)
            return null;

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
        
        GenerateDeclarations(unitSymbol.Variables);
            
        // Generate statements
        _cppWriter.OpenBlock("int main()");
        foreach (var stmt in unit.Body )
        {
            _stmtEmitter.Emit(stmt);
        }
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
        if (variables.Count == 0)
            return;
        
        _cppWriter.OpenBlock("namespace");
        foreach (var decl in variables)
        {
            _declEmitter.Emit(decl);
        }
        _cppWriter.CloseBlock();
    }
}