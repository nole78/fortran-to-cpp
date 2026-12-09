using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Statements;

// CALL, RETURN i STOP (odluke.md, „Potprogrami i funkcije u CodeGen-u”).
public partial class StmtEmitter
{
    #region Procedure Statements
    /// <exception cref="InvalidOperationException">
    /// <c>CALL</c> nije vezan za potprogram: analizator takav poziv prijavljuje kao nepodržan (ugovor #8).
    /// </exception>
    private void Emit(CallStmt stmt)
    {
        var callee = model.GetSymbol(stmt) as UnitSymbol
                     ?? throw new InvalidOperationException($"CALL '{stmt.Name}' na {stmt.Span} nema simbol.");
        writer.WriteLine($"{exprEmitter.EmitCall(callee, stmt.Args)};");
    }

    /// <summary><c>return;</c> u potprogramu, <c>return rezultat;</c> u funkciji (ugovor #14).</summary>
    /// <exception cref="InvalidOperationException">
    /// <c>RETURN</c> van procedure: u glavnom programu ga odbija analizator (F2C2010), a emiter bez
    /// <see cref="ProcedureScope"/>-a ne zna u kojoj je jedinici.
    /// </exception>
    private void Emit(ReturnStmt stmt)
    {
        var line = scope?.Unit switch
        {
            { Kind: UnitKind.Subroutine } => "return;",
            { Kind: UnitKind.Function, Result: { } result } => $"return {exprEmitter.NameOf(result)};",
            _ => throw new InvalidOperationException($"RETURN na {stmt.Span} nije u proceduri."),
        };
        writer.WriteLine(line);
    }

    // Izlazni kod i poruku na stderr, kao gfortran, daje runtime (stop.hpp)
    private void Emit(StopStmt stmt)
    {
        var code = stmt.Code is null ? "" : exprEmitter.Emit(stmt.Code);
        writer.WriteLine($"stop({code});");
    }
    #endregion
}
