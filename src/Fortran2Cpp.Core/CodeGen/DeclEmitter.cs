using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen;

public class DeclEmitter(
    CppWriter writer,
    ExprEmitter exprEmitter,
    DiagnosticBag diagnostics)
{
    public void Emit(VariableSymbol decl)
    {   
        // TODO: implement
    }
}
