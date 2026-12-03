using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen;

public class CodeGenerator(
    DiagnosticBag diagnostics,
    SemanticModel model,
    CompilationUnit compilationUnit)
{
    private CppWriter _cppWriter;
    private ExprEmitter _exprEmitter;
    private StmtEmitter _stmtEmitter;
    private DeclEmitter _declEmitter;
    
    public string? Generate()
    {
        if (!diagnostics.CanGenerate)
            return null;
        
        _cppWriter = new CppWriter();
        _exprEmitter = new ExprEmitter(diagnostics);
        _stmtEmitter = new StmtEmitter(_cppWriter, _exprEmitter, diagnostics, model);        
        _declEmitter = new DeclEmitter(_cppWriter, _exprEmitter, diagnostics, model);

        AddRuntimeLibrary();
        foreach (var unit in compilationUnit.Units)
        {
            GenerateUnit(unit);
        }

        return diagnostics.CanGenerate ? _cppWriter.GetCode() : null;
    }

    private void GenerateUnit(ProgramUnit unit)
    {
        var unitSymbol = model.GetUnit(unit);
        if (unitSymbol.Kind != UnitKind.Program)
        {
            diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"{unit.Name} nije podržan u CodeGen", unit.Span);
            return;
        }
        
        foreach(var internalUnit in unitSymbol.Internal)
        {
            diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"Interna {internalUnit.Name} nije podržana u CodeGen", internalUnit.Node.Span);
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