using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen;

public class StmtEmitter(
    CppWriter writer,
    ExprEmitter exprEmitter,
    DiagnosticBag diagnostics,
    SemanticModel model)
{
    public void Emit(Stmt stmt)
    {
        switch(stmt)
        {
            case PrintStmt printStmt: Emit(printStmt); break;
            case ReadStmt readStmt: Emit(readStmt); break;
            case Assignment assignment: Emit(assignment); break;
            case IfStmt ifStmt: Emit(ifStmt); break;
            case DoLoop doLoop: Emit(doLoop); break;
            case DoWhile doWhile: Emit(doWhile); break;
            case DoInfinite doInfinite: Emit(doInfinite); break;
            case ContinueStmt continueStmt: Emit(continueStmt); break;
            case ExitStmt exitStmt: Emit(exitStmt); break;
            case CycleStmt cycleStmt: Emit(cycleStmt); break;
            default: UnsupportedStmt(stmt); break;
        }
        
    }
    
    #region IO Statements
    private void Emit(PrintStmt stmt)
    {
        var line = new StringBuilder("Print()");
        foreach (var item in stmt.Items)
        {
            if(IsLogicalExpression(item))
                line.Append($" << ({exprEmitter.Emit(item)})");
            else
                line.Append($" << {exprEmitter.Emit(item)}");
        }

        line.Append(';');
        writer.WriteLine(line.ToString());
    }

    private void Emit(ReadStmt stmt)
    {
        var line = new StringBuilder("Read()");
        foreach (var item in stmt.Targets)
        {
            line.Append($" >> {exprEmitter.Emit(item)}");
        }

        line.Append(';');
        writer.WriteLine(line.ToString());
    }
    #endregion
    
    #region Assignment Statement
    private void Emit(Assignment stmt)
    {
        var targetType = model.GetType(stmt.Target);
        var value = EmitConverted(stmt.Value, targetType, stmt.Span);
        writer.WriteLine($"{exprEmitter.Emit(stmt.Target)} = {value};");
    }
    #endregion
    
    #region Flow Control Statements
    private void Emit(IfStmt stmt)
    {
        var isFirst = true;
        foreach (var branch in stmt.Branches)
        {
            Emit(branch, isFirst);
            isFirst = false;
        }

        if (stmt.Else is null)
            return;
        writer.OpenBlock("else");
        foreach (var elseStmt in stmt.Else)
        {
            Emit(elseStmt);
        }
        writer.CloseBlock();
    }
    private void Emit(IfBranch branch, bool isFirst)
    {
        var line = new StringBuilder();
        if (!isFirst)
            line.Append("else ");
        line.Append($"if ({exprEmitter.Emit(branch.Condition)})");
        writer.OpenBlock(line.ToString());
        foreach (var stmt in branch.Body)
        {
            Emit(stmt);
        }
        writer.CloseBlock();
    }
    private void Emit(DoLoop doLoop)
    {
        // Start, kraj i korak se pretvaraju u tip promenljive petlje, kao vrednost u dodeli
        // (gfortran: do i = 1.9, 4.9 je do i = 1, 4).
        var variableType = ((VariableSymbol)model.GetSymbol(doLoop)!).Type;
        // Promenljiva petlje koja nije INTEGER se prijavljuje dok se ne uradi #51 (odluka od 2026-12-03 #5):
        // oblik sa uslovom x <= kraj daje drugačiji broj prolaza od gfortrana.
        if (variableType.Base != BaseType.Integer)
        {
            diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
                $"DO petlja sa promenljivom tipa {variableType} nije podržana u CodeGen-u (#51)", doLoop.Span);
            return;
        }
        var cppType = TypeMapper.ToCppType(variableType);
        var step = doLoop.Step is null? "1" : EmitConverted(doLoop.Step, variableType, doLoop.Span);
        var stop = EmitConverted(doLoop.End, variableType, doLoop.Span);
        var start = EmitConverted(doLoop.Start, variableType, doLoop.Span);
        var variable = doLoop.Var;
        var condition = "";
        if (doLoop.Step is null)
            condition = $"{variable} <= _stop";
        else
            condition = $"_step > 0? {variable} <= _stop : {variable} >= _stop";
        // Open block around for loop so that variables are exclusive to it
        writer.OpenBlock(null);
        writer.WriteLine($"{cppType} _step = {step};");
        writer.WriteLine($"{cppType} _stop = {stop};");

        // For loop
        writer.OpenBlock($"for ({variable} = {start}; {condition}; {variable} += _step)");
        foreach (var stmt in doLoop.Body)
        {
            Emit(stmt);
        }
        writer.CloseBlock();
        
        writer.CloseBlock();
    }
    private void Emit(DoWhile doWhile)
    {
        writer.OpenBlock($"while ({exprEmitter.Emit(doWhile.Condition)})");
        foreach (var stmt in doWhile.Body)
        {
            Emit(stmt);
        }
        writer.CloseBlock();
    }
    private void Emit(DoInfinite doInfinite)
    {
        writer.OpenBlock("while (true)");
        foreach (var stmt in doInfinite.Body)
        {
            Emit(stmt);
        }
        writer.CloseBlock();
    }

    private void Emit(ExitStmt stmt)
    {
        writer.WriteLine("break;");
    }
    private void Emit(CycleStmt stmt)
    {
        writer.WriteLine("continue;");
    }
    private void Emit(ContinueStmt stmt) {}
    #endregion
    
    #region Helpers
    private void UnsupportedStmt(Stmt stmt)
    {
        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"{stmt.GetType().Name} nije podržan u CodeGen-u",
            stmt.Span);
    }

    private static bool IsLogicalExpression(Expr expr)
    {
        if (expr is not BinaryExpr binaryExpr) return false;
        return binaryExpr.Op is BinaryOp.And or BinaryOp.Or ||
               binaryExpr.Op == BinaryOp.Eqv ||
               binaryExpr.Op == BinaryOp.Neqv ||
               binaryExpr.Op == BinaryOp.Eq ||
               binaryExpr.Op == BinaryOp.Ne ||
               binaryExpr.Op == BinaryOp.Le ||
               binaryExpr.Op == BinaryOp.Lt ||
               binaryExpr.Op == BinaryOp.Ge ||
               binaryExpr.Op == BinaryOp.Gt;
    }
    /// <summary>
    /// Emituje <paramref name="value"/> kao vrednost tipa <paramref name="targetType"/>, po tabeli
    /// <see cref="TypeConversions"/> (odluka od 2026-12-02 #6–#8): <c>Same</c> i <c>Implicit</c> pišu izraz
    /// bez izmene, <c>Cast</c> i <c>LossyCast</c> ga obuhvataju sa <c>static_cast</c>, a <c>LossyCast</c>
    /// prijavljuje i F2C4001 na <paramref name="span"/>. Koriste ga dodela i granice DO petlje.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Za <c>Invalid</c>: takav par mora da odbije SemanticAnalyzer (F2C2006), pa je ovo greška u alatu.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Za vrednost <see cref="ConversionKind"/> koja nije imenovana u enumu. Greška u kodu alata.
    /// </exception>
    private string EmitConverted(Expr value, FortranType targetType, SourceSpan span)
    {
        var valueType = model.GetType(value);
        var cpp = exprEmitter.Emit(value);
        if (valueType == targetType)
            return cpp;

        var conversion = TypeConversions.Get(targetType.Base, valueType.Base);
        switch (conversion)
        {
            case ConversionKind.Same:
            case ConversionKind.Implicit:
                return cpp;
            case ConversionKind.Cast:
                return $"static_cast<{TypeMapper.ToCppType(targetType)}>({cpp})";
            case ConversionKind.LossyCast:
                diagnostics.Warning(DiagnosticCodes.LossyConversion,
                    $"Konverzija sa gubicima iz {valueType} u {targetType}", span);
                return $"static_cast<{TypeMapper.ToCppType(targetType)}>({cpp})";
            case ConversionKind.Invalid:
                throw new NotSupportedException("Conversion not supported");
            default:
                throw new ArgumentOutOfRangeException(nameof(conversion), conversion, "Unknown ConversionKind");
        }
    }
    #endregion
}