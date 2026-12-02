using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;

namespace Fortran2Cpp.Core.CodeGen;

public class ExprEmitter(
    DiagnosticBag diagnostics)
{
    private const string Unsupported = "/* unsupported */";
    public string Emit(Expr expr)
    {
        return expr switch
        {
            // Expressions
            ParenExpr parenExpr => Emit(parenExpr),
            BinaryExpr binaryExpr => Emit(binaryExpr),
            UnaryExpr unaryExpr => Emit(unaryExpr),
            NameExpr nameExpr =>  Emit(nameExpr),
            // literals
            IntLiteral intLiteral => Emit(intLiteral),
            RealLiteral realLiteral => Emit(realLiteral),
            LogicalLiteral literal => Emit(literal),
            StringLiteral stringLiteral => Emit(stringLiteral),
            _ => UnsupportedExpr(expr)
        };
    }
    
    #region Expressions
    private string Emit(ParenExpr expr)
    {
        return "(" + Emit(expr.Inner) + ")";
    }
    
    private string Emit(BinaryExpr expr)
    {
        return expr.Op switch
        {
            BinaryOp.Concat => "concat(" + Emit(expr.Left) + ", " + Emit(expr.Right) + ")",
            BinaryOp.Pow => "ipow(" + Emit(expr.Left) + ", " + Emit(expr.Right) + ")",
            _ => EmitInnerExpr(expr.Left) + MapBinaryOp(expr.Op) + EmitInnerExpr(expr.Right)
        };
    }

    private string Emit(UnaryExpr expr)
    {
        return MapUnaryOp(expr.Op) + EmitInnerExpr(expr.Operand);
    }

    private string Emit(NameExpr expr)
    {
        return expr.Name;
    }
    #endregion
    
    #region Literals
    private static string Emit(IntLiteral literal)
    {
        return literal.Text;
    }

    private static string Emit(RealLiteral literal)
    {
        return literal.IsDouble?
            literal.Text.ToLowerInvariant().Replace('d','e') :
            literal.Text + "f";
    }

    private static string Emit(LogicalLiteral literal)
    {
        return literal.Value.ToString().ToLowerInvariant();
    }

    /// <summary>
    /// Pretvara sadržaj Fortran stringa u C++ literal pod navodnicima. Prvo se udvaja \,
    /// pa tek onda escape-uje ", inače bi se \ koji dodamo ispred " ponovo udvojio.
    /// </summary>
    private static string Emit(StringLiteral literal)
    {
        var str = literal.Value;
        var parts = str.Split('\\');
        str = string.Join(@"\\", parts);
        parts = str.Split('\"');
        return "\"" + string.Join("\\\"", parts) + "\"";
    }
    #endregion
    
    #region Helpers

    /// <summary>
    /// Emituje operand binarnog ili unarnog izraza. Ugnježdeni binarni i unarni izrazi se
    /// okružuju zagradama da C++ zadrži redosled iz stabla: Add(3, Add(5, 6)) daje "3 + (5 + 6)".
    /// ParenExpr (zagrade iz izvora) i Pow (poziv funkcije) se ne okružuju.
    /// </summary>
    private string EmitInnerExpr(Expr expr)
    {
        if (expr is not (BinaryExpr or UnaryExpr))
            return Emit(expr);
        if(expr is BinaryExpr { Op: BinaryOp.Concat or BinaryOp.Pow } binaryExpr)
            return Emit(binaryExpr);
        return "(" + Emit(expr) + ")";
    }
    private static string MapBinaryOp(BinaryOp operand)
    {
        return operand switch
        {
            // Arithmetic operands
            BinaryOp.Add => " + ",
            BinaryOp.Sub => " - ",
            BinaryOp.Mul => " * ",
            BinaryOp.Div => " / ",
            // Relational operands
            BinaryOp.Eq => " == ",
            BinaryOp.Ne => " != ",
            BinaryOp.Lt => " < ",
            BinaryOp.Le => " <= ",
            BinaryOp.Gt => " > ",
            BinaryOp.Ge => " >= ",
            // Logical operands
            BinaryOp.And => " && ",
            BinaryOp.Or => " || ",
            BinaryOp.Eqv => " == ",
            BinaryOp.Neqv => " != ",
            _ => throw new NotSupportedException("Unknown binary op")
        };
    }

    private static string MapUnaryOp(UnaryOp operand)
    {
        return operand switch
        {
            UnaryOp.Minus => "-",
            UnaryOp.Not => "!",
            UnaryOp.Plus => "+",
            _ => throw new NotSupportedException("Unknown unary op")
        };
    }

    private string UnsupportedExpr(Expr expr)
    {
        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"{expr.GetType().Name} nije podržan u CodeGen-u", expr.Span);
        return Unsupported;
    }
    #endregion
}