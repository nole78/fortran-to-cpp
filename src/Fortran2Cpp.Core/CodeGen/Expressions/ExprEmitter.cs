using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Expressions;

/// <param name="names">
/// C++ names of variables and procedures (#75). Without it, the map is built from the model (<see cref="CppNameMap.Build"/>), with the same
/// names <c>Transpiler</c> gives without AI suggestions.
/// </param>
public partial class ExprEmitter(
    DiagnosticBag diagnostics,
    SemanticModel? model = null,
    ProcedureScope? scope = null,
    CppNameMap? names = null)
{
    private const string Unsupported = "/* unsupported */";
    private CppNameMap? _names = names;

    /// <summary>The C++ name map that <c>StmtEmitter</c> and <c>DeclEmitter</c> also use with this emitter.</summary>
    /// <exception cref="InvalidOperationException">The emitter has neither a map nor a <see cref="SemanticModel"/>.</exception>
    public CppNameMap Names => _names ??= CppNameMap.Build(
        model ?? throw new InvalidOperationException("ExprEmitter has neither a CppNameMap nor a SemanticModel, but a variable name was requested."));

    /// <summary>The variable's C++ name from <see cref="CppNameMap"/>, never the Fortran name directly (#66).</summary>
    /// <exception cref="InvalidOperationException">The variable has no name in the map (a bug in the tool).</exception>
    public string NameOf(VariableSymbol variable) => Names.Get(variable);

    // A node bound to a variable gives the name from the map. Without a symbol (only in a hand-built AST in a test; the analyzer
    // binds every name) the Fortran name stays.
    private string NameOf(Node node, string fortranName) =>
        model?.GetSymbol(node) is VariableSymbol variable ? NameOf(variable) : fortranName;

    /// <summary>
    /// Converts an expression to a C++ expression. A node the emitter does not know (e.g. <c>RangeExpr</c>)
    /// does not stop emission: <c>CodeGenUnsupportedNode</c> (F2C4002) is written to the <c>DiagnosticBag</c>,
    /// and <c>/* unsupported */</c> stands in its place in the result. The caller must check the bag
    /// before using the result. The same applies to a whole array as an operand (<c>v + 1</c>, <c>mod(v, 2)</c>):
    /// whole-array operations are not supported (decisions.md, "Arrays in CodeGen" #3).
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// If the operator in a <c>BinaryExpr</c> or <c>UnaryExpr</c> is an enum value the emitter does not know
    /// (see <see cref="MapBinaryOp"/> and <see cref="MapUnaryOp"/>).
    /// </exception>
    public string Emit(Expr expr)
    {
        return expr switch
        {
            // Expressions
            ParenExpr parenExpr => Emit(parenExpr),
            BinaryExpr binaryExpr => Emit(binaryExpr),
            UnaryExpr unaryExpr => Emit(unaryExpr),
            NameExpr nameExpr => Emit(nameExpr),
            NameOrCall nameOrCall => Emit(nameOrCall),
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
            BinaryOp.Concat => "concat(" + EmitOperand(expr.Left) + ", " + EmitOperand(expr.Right) + ")",
            BinaryOp.Pow => EmitPow(expr),
            _ => EmitInnerExpr(expr.Left) + MapBinaryOp(expr.Op) + EmitInnerExpr(expr.Right)
        };
    }

    /// <summary>
    /// <c>**</c> per runtime decision #10. An integer exponent goes to <c>ipow</c> (squaring and multiplying),
    /// and the base keeps its type, because that is also the result type (<c>x ** 2</c> is REAL, <c>2 ** 2</c> INTEGER).
    /// A real exponent goes to <c>rpow</c> (<c>std::pow</c>). <c>rpow</c> requires both arguments to have the same type, so
    /// an operand that is not of the promoted type is wrapped in <c>static_cast</c>, as in Fortran
    /// (<c>i ** 0.5</c> → <c>rpow(static_cast&lt;float&gt;(i), 0.5f)</c>; contract #11).
    /// The operand types are read from the <see cref="SemanticModel"/> (contract #6).
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// If the emitter has no <see cref="SemanticModel"/> or the model has no type for an operand: without the type it is not known whether
    /// the exponent is an integer, and guessing would silently give a wrong result. A bug in the tool, not in the input.
    /// </exception>
    private string EmitPow(BinaryExpr expr)
    {
        if (model is null)
            throw new InvalidOperationException($"ExprEmitter has no SemanticModel, but ** at {expr.Span} needs the operand types.");

        var baseType = model.GetType(expr.Left).Base;
        var exponentType = model.GetType(expr.Right).Base;

        if (exponentType == BaseType.Integer)
            return "ipow(" + EmitOperand(expr.Left) + ", " + EmitOperand(expr.Right) + ")";

        var promoted = SemanticAnalyzer.Promote(baseType, exponentType);
        return "rpow(" + EmitAs(expr.Left, baseType, promoted) + ", " + EmitAs(expr.Right, exponentType, promoted) + ")";
    }

    /// <summary>
    /// Emits an operand, with <c>static_cast</c> only when its type differs from the required one (contract #11).
    /// A whole array as an operand gives F2C4002 (<see cref="EmitOperand"/>).
    /// </summary>
    private string EmitAs(Expr expr, BaseType type, BaseType target)
    {
        var cpp = EmitOperand(expr);
        return type == target
            ? cpp
            : $"static_cast<{TypeMapper.ToCppType(new FortranType(target, []))}>({cpp})";
    }

    private string Emit(UnaryExpr expr)
    {
        return MapUnaryOp(expr.Op) + EmitInnerExpr(expr.Operand);
    }

    private string Emit(NameExpr expr)
    {
        return NameOf(expr, expr.Name);
    }

    private string Emit(NameOrCall expr)
    {
        if (model is not null && model.GetNameOrCallKind(expr) == NameOrCallKind.IntrinsicCall)
            return EmitIntrinsic(model, expr);

        if (model is not null && model.GetNameOrCallKind(expr) == NameOrCallKind.ArrayElement)
            return $"{NameOf(expr, expr.Name)}({string.Join(", ", expr.Args.Select(Emit))})";

        if (model is not null && model.GetNameOrCallKind(expr) == NameOrCallKind.FunctionCall)
        {
            var callee = model.GetSymbol(expr) as UnitSymbol
                         ?? throw new InvalidOperationException($"The call to function '{expr.Name}' at {expr.Span} has no symbol.");
            return EmitCall(callee, expr.Args);
        }

        return UnsupportedExpr(expr);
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
    /// Converts the content of a Fortran string to a quoted C++ literal. \ is doubled first,
    /// and only then is " escaped; otherwise the \ we add before " would be doubled again.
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
    /// Emits an operand of a binary or unary expression. Nested binary and unary expressions are
    /// wrapped in parentheses so C++ keeps the order from the tree: Add(3, Add(5, 6)) gives "3 + (5 + 6)".
    /// ParenExpr (parentheses from the source) and Pow (a function call) are not wrapped.
    /// </summary>
    private string EmitInnerExpr(Expr expr)
    {
        if (expr is not (BinaryExpr or UnaryExpr) || IsArray(expr))
            return EmitOperand(expr);
        if(expr is BinaryExpr { Op: BinaryOp.Concat or BinaryOp.Pow } binaryExpr)
            return Emit(binaryExpr);
        return "(" + Emit(expr) + ")";
    }
    /// <summary>
    /// Emits an operand of an operator, a call (<c>ipow</c>, <c>concat</c>) or an intrinsic. An operand that is a whole array
    /// reports F2C4002 in its place.
    /// </summary>
    private string EmitOperand(Expr expr)
    {
        if (!IsArray(expr))
            return Emit(expr);

        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
            "A whole array as an operand is not supported in CodeGen", expr.Span);
        return Unsupported;
    }

    // Without a model (unit tests of the emitter itself) the type is unknown, and so is whether the operand is an array
    private bool IsArray(Expr expr) => model is not null && model.GetType(expr).IsArray;

    /// <summary>Maps a binary operator to a C++ operator, with spaces around it.</summary>
    /// <exception cref="NotSupportedException">
    /// For a <see cref="BinaryOp"/> that has no mapping. <c>Pow</c> and <c>Concat</c> are not mapped here; they are
    /// emitted as calls (<c>ipow</c>/<c>rpow</c>, <c>concat</c>), so they must not reach this method. All other
    /// enum values are mapped, so the exception happens only when the enum is extended and the emitter is not,
    /// or on an invalid cast. That is a bug in the tool's code, not in the user's input, so it is not reported
    /// through the <c>DiagnosticBag</c>.
    /// </exception>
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

    /// <summary>Maps a unary operator to a C++ operator.</summary>
    /// <exception cref="NotSupportedException">
    /// For a <see cref="UnaryOp"/> that has no mapping. All current enum values are mapped, so the exception
    /// happens only when the enum is extended and the emitter is not, or on an invalid cast. That is a bug in the tool's code,
    /// not in the user's input, so it is not reported through the <c>DiagnosticBag</c>.
    /// </exception>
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
        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"{expr.GetType().Name} is not supported in CodeGen", expr.Span);
        return Unsupported;
    }
    #endregion
}