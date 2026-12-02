using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;

namespace Fortran2Cpp.Core.CodeGen;

public class StmtEmitter(
    CppWriter writer,
    ExprEmitter exprEmitter,
    DiagnosticBag diagnostics)
{
    public void Emit(Stmt stmt)
    {
        // TODO: implement
    }
}