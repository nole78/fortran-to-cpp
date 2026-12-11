using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Statements;

// CALL, RETURN and STOP (decisions.md, "Subroutines and functions in CodeGen").
public partial class StmtEmitter
{
    #region Procedure Statements
    /// <exception cref="InvalidOperationException">
    /// <c>CALL</c> is not bound to a subroutine: the analyzer reports such a call as unsupported (contract #8).
    /// </exception>
    private void Emit(CallStmt stmt)
    {
        var callee = model.GetSymbol(stmt) as UnitSymbol
                     ?? throw new InvalidOperationException($"CALL '{stmt.Name}' at {stmt.Span} has no symbol.");
        writer.WriteLine($"{exprEmitter.EmitCall(callee, stmt.Args)};");
    }

    /// <summary><c>return;</c> in a subroutine, <c>return result;</c> in a function (contract #14).</summary>
    /// <exception cref="InvalidOperationException">
    /// <c>RETURN</c> outside a procedure: in the main program the analyzer rejects it (F2C2010), and an emitter without
    /// a <see cref="ProcedureScope"/> does not know which unit it is in.
    /// </exception>
    private void Emit(ReturnStmt stmt)
    {
        var line = scope?.Unit switch
        {
            { Kind: UnitKind.Subroutine } => "return;",
            { Kind: UnitKind.Function, Result: { } result } => $"return {exprEmitter.NameOf(result)};",
            _ => throw new InvalidOperationException($"RETURN at {stmt.Span} is not inside a procedure."),
        };
        writer.WriteLine(line);
    }

    // The runtime (stop.hpp) provides the exit code and the stderr message, as in gfortran
    private void Emit(StopStmt stmt)
    {
        var code = stmt.Code is null ? "" : exprEmitter.Emit(stmt.Code);
        writer.WriteLine($"stop({code});");
    }
    #endregion
}
