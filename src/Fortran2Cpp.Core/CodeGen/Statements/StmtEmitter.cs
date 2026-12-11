using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Statements;

public partial class StmtEmitter(
    CppWriter writer,
    ExprEmitter exprEmitter,
    DiagnosticBag diagnostics,
    SemanticModel model,
    ProcedureScope? scope = null)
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
            case CallStmt callStmt: Emit(callStmt); break;
            case ReturnStmt returnStmt: Emit(returnStmt); break;
            case StopStmt stopStmt: Emit(stopStmt); break;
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
        // v = w would also copy the bounds of w in C++ (decisions.md, "Arrays in CodeGen" #3)
        if (targetType.IsArray)
        {
            diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
                "Whole-array assignment is not supported in CodeGen", stmt.Span);
            return;
        }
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
        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"{stmt.GetType().Name} is not supported in CodeGen",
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
    /// Emits <paramref name="value"/> as a value of type <paramref name="targetType"/>, according to the
    /// <see cref="TypeConversions"/> table (decision from 2026-12-02 #6–#8): <c>Same</c> and <c>Implicit</c> write the expression
    /// unchanged, <c>Cast</c> and <c>LossyCast</c> wrap it in <c>static_cast</c>, and <c>LossyCast</c>
    /// also reports F2C4001 at <paramref name="span"/>. Used by assignment and DO loop bounds.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// For <c>Invalid</c>: SemanticAnalyzer must reject such a pair (F2C2006), so this is a bug in the tool.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// For a <see cref="ConversionKind"/> value that is not named in the enum. A bug in the tool's code.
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
                    $"Lossy conversion from {valueType} to {targetType}", span);
                return $"static_cast<{TypeMapper.ToCppType(targetType)}>({cpp})";
            case ConversionKind.Invalid:
                throw new NotSupportedException("Conversion not supported");
            default:
                throw new ArgumentOutOfRangeException(nameof(conversion), conversion, "Unknown ConversionKind");
        }
    }
    #endregion
}
