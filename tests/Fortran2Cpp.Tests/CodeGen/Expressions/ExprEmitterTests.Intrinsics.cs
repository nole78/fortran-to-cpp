using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Expressions;

// Intrinsics (#50). The expected forms come from the decision "Intrinsics in CodeGen".
public partial class ExprEmitterTests
{
    private const BaseType I = BaseType.Integer;
    private const BaseType R = BaseType.Real;
    private const BaseType D = BaseType.DoublePrecision;

    private readonly SemanticModelBuilder _model = new();

    private Expr Var(string name, FortranType type)
    {
        var expr = new NameExpr(name, L(1));
        _model.SetType(expr, type);
        return expr;
    }

    private Expr Var(string name, BaseType type) => Var(name, Scalar(type));

    private static FortranType ArrayType(BaseType type, int rank = 1)
    {
        var bound = new IntLiteral(3, "3", L(1));
        return Scalar(type).WithDims([.. Enumerable.Repeat(new ArrayDim(bound, bound), rank)]);
    }

    private NameOrCall Intrinsic(string name, FortranType result, params Expr[] args)
    {
        var call = new NameOrCall(name, [.. args], L(1));
        _model.SetType(call, result).SetKind(call, NameOrCallKind.IntrinsicCall);
        return call;
    }

    private NameOrCall Intrinsic(string name, BaseType result, params Expr[] args) =>
        Intrinsic(name, Scalar(result), args);

    private (string Cpp, ExprEmitter Emitter) EmitIntrinsic(Expr expr)
    {
        var emitter = new ExprEmitter(_diagnostics, _model.Build());
        return (emitter.Emit(expr), emitter);
    }

    /// <summary><code>sqrt(a)</code>, ..., <code>atan2(a, b)</code> nad REAL i DOUBLE PRECISION</summary>
    [Theory]
    [InlineData("sqrt")]
    [InlineData("exp")]
    [InlineData("log")]
    [InlineData("log10")]
    [InlineData("sin")]
    [InlineData("cos")]
    [InlineData("tan")]
    [InlineData("asin")]
    [InlineData("acos")]
    [InlineData("atan")]
    [InlineData("sinh")]
    [InlineData("cosh")]
    [InlineData("tanh")]
    public void Emit_MathIntrinsic_ShouldCallStdFunctionAndRequireCmath(string name)
    {
        // Arrange
        var call = Intrinsic(name, R, Var("a", R));

        // Act
        var (cpp, emitter) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe($"std::{name}(a)");
        emitter.RequiredHeaders.ShouldBe(["cmath"]);
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary><code>sqrt(2.0)</code>: the literal stays float, so C++ picks the float version.</summary>
    [Theory]
    [InlineData("2.0", false, "std::sqrt(2.0f)")]
    [InlineData("2.0d0", true, "std::sqrt(2.0e0)")]
    public void Emit_MathIntrinsicOfLiteral_ShouldKeepLiteralPrecision(string text, bool isDouble, string expected)
    {
        // Arrange
        var literal = new RealLiteral(text, isDouble, L(1));
        _model.SetType(literal, Scalar(isDouble ? D : R));
        var call = Intrinsic("sqrt", isDouble ? D : R, literal);

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary><code>atan2(y, x)</code></summary>
    [Fact]
    public void Emit_Atan2_ShouldKeepArgumentOrder()
    {
        // Arrange
        var call = Intrinsic("atan2", D, Var("y", D), Var("x", D));

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("std::atan2(y, x)");
    }

    /// <summary><code>abs(a)</code></summary>
    [Theory]
    [InlineData(BaseType.Integer, "cstdlib")]
    [InlineData(BaseType.Real, "cmath")]
    [InlineData(BaseType.DoublePrecision, "cmath")]
    public void Emit_Abs_ShouldCallStdAbsWithHeaderForType(BaseType type, string header)
    {
        // Arrange
        var call = Intrinsic("abs", type, Var("a", type));

        // Act
        var (cpp, emitter) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("std::abs(a)");
        emitter.RequiredHeaders.ShouldBe([header]);
    }

    /// <summary><code>mod(a, b)</code> for integers.</summary>
    [Fact]
    public void Emit_ModOfIntegers_ShouldEmitParenthesizedRemainder()
    {
        // Arrange
        var call = Intrinsic("mod", I, Var("a", I), Var("b", I));

        // Act
        var (cpp, emitter) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("(a % b)");
        emitter.RequiredHeaders.ShouldBeEmpty();
    }

    /// <summary><code>x * mod(a, b)</code>: <c>x * a % b</c> would be <c>(x * a) % b</c>.</summary>
    [Fact]
    public void Emit_ModAsOperandOfMultiplication_ShouldStayGrouped()
    {
        // Arrange
        var mod = Intrinsic("mod", I, Var("a", I), Var("b", I));
        var product = new BinaryExpr(BinaryOp.Mul, Var("x", I), mod, L(1));
        _model.SetType(product, Scalar(I));

        // Act
        var (cpp, _) = EmitIntrinsic(product);

        // Assert
        cpp.ShouldBe("x * (a % b)");
    }

    /// <summary><code>mod(a + 1, -b)</code></summary>
    [Fact]
    public void Emit_ModOfExpressions_ShouldParenthesizeOperands()
    {
        // Arrange
        var one = Int(1);
        var sum = new BinaryExpr(BinaryOp.Add, Var("a", I), one, L(1));
        var negated = new UnaryExpr(UnaryOp.Minus, Var("b", I), L(1));
        _model.SetType(one, Scalar(I)).SetType(sum, Scalar(I)).SetType(negated, Scalar(I));
        var call = Intrinsic("mod", I, sum, negated);

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("((a + 1) % (-b))");
    }

    /// <summary><code>mod(a, b)</code> for reals, and mixed REAL and DOUBLE PRECISION.</summary>
    [Theory]
    [InlineData(BaseType.Real, BaseType.Real, "std::fmod(a, b)")]
    [InlineData(BaseType.DoublePrecision, BaseType.DoublePrecision, "std::fmod(a, b)")]
    [InlineData(BaseType.Real, BaseType.DoublePrecision, "std::fmod(static_cast<double>(a), b)")]
    [InlineData(BaseType.DoublePrecision, BaseType.Real, "std::fmod(a, static_cast<double>(b))")]
    public void Emit_ModOfReals_ShouldCallFmod(BaseType left, BaseType right, string expected)
    {
        // Arrange
        var result = left == D || right == D ? D : R;
        var call = Intrinsic("mod", result, Var("a", left), Var("b", right));

        // Act
        var (cpp, emitter) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe(expected);
        emitter.RequiredHeaders.ShouldBe(["cmath"]);
    }

    /// <summary><code>min(a, b)</code>, <code>max(a, b, c)</code></summary>
    [Theory]
    [InlineData("min", 2, "std::min(a, b)")]
    [InlineData("max", 2, "std::max(a, b)")]
    [InlineData("min", 3, "std::min({a, b, c})")]
    [InlineData("max", 4, "std::max({a, b, c, d})")]
    public void Emit_MinMax_ShouldCallStdFunction(string name, int count, string expected)
    {
        // Arrange
        var args = new[] { "a", "b", "c", "d" }.Take(count).Select(n => Var(n, I)).ToArray();
        var call = Intrinsic(name, I, args);

        // Act
        var (cpp, emitter) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe(expected);
        emitter.RequiredHeaders.ShouldBe(["algorithm"]);
    }

    /// <summary><code>max(x, d, x)</code> uz REAL x i DOUBLE PRECISION d.</summary>
    [Fact]
    public void Emit_MaxOfMixedRealKinds_ShouldCastToDouble()
    {
        // Arrange
        var call = Intrinsic("max", D, Var("x", R), Var("d", D), Var("y", R));

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("std::max({static_cast<double>(x), d, static_cast<double>(y)})");
    }

    /// <summary><code>sign(a, b)</code></summary>
    [Theory]
    [InlineData(BaseType.Integer, "intSign(a, b)")]
    [InlineData(BaseType.Real, "std::copysign(std::abs(a), b)")]
    [InlineData(BaseType.DoublePrecision, "std::copysign(std::abs(a), b)")]
    public void Emit_Sign_ShouldUseRuntimeOnlyForIntegers(BaseType type, string expected)
    {
        // Arrange
        var call = Intrinsic("sign", type, Var("a", type), Var("b", type));

        // Act
        var (cpp, emitter) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe(expected);
        emitter.RequiredHeaders.ShouldBe(type == I ? [] : ["cmath"]);
    }

    /// <summary><code>real(a)</code>, <code>dble(a)</code>, <code>int(a)</code></summary>
    [Theory]
    [InlineData("real", BaseType.Real, BaseType.Integer, "static_cast<float>(a)")]
    [InlineData("real", BaseType.Real, BaseType.DoublePrecision, "static_cast<float>(a)")]
    [InlineData("real", BaseType.Real, BaseType.Real, "a")]
    [InlineData("dble", BaseType.DoublePrecision, BaseType.Integer, "static_cast<double>(a)")]
    [InlineData("dble", BaseType.DoublePrecision, BaseType.Real, "static_cast<double>(a)")]
    [InlineData("dble", BaseType.DoublePrecision, BaseType.DoublePrecision, "a")]
    [InlineData("int", BaseType.Integer, BaseType.Real, "static_cast<int>(a)")]
    [InlineData("int", BaseType.Integer, BaseType.DoublePrecision, "static_cast<int>(a)")]
    [InlineData("int", BaseType.Integer, BaseType.Integer, "a")]
    public void Emit_Conversion_ShouldCastOnlyWhenTypeChanges(
        string name, BaseType result, BaseType argument, string expected)
    {
        // Arrange
        var call = Intrinsic(name, result, Var("a", argument));

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe(expected);
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary><code>int(a + b)</code> with integer a and b: no cast, but the expression stays grouped.</summary>
    [Fact]
    public void Emit_NoOpConversionOfExpression_ShouldKeepParentheses()
    {
        // Arrange
        var sum = new BinaryExpr(BinaryOp.Add, Var("a", I), Var("b", I), L(1));
        _model.SetType(sum, Scalar(I));
        var call = Intrinsic("int", I, sum);

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("(a + b)");
    }

    /// <summary><code>nint(a)</code>, <code>floor(a)</code>, <code>ceiling(a)</code></summary>
    [Theory]
    [InlineData("nint", BaseType.Real, "static_cast<int>(std::lround(a))")]
    [InlineData("nint", BaseType.DoublePrecision, "static_cast<int>(std::lround(a))")]
    [InlineData("floor", BaseType.Real, "static_cast<int>(std::floor(a))")]
    [InlineData("ceiling", BaseType.DoublePrecision, "static_cast<int>(std::ceil(a))")]
    public void Emit_Rounding_ShouldReturnInt(string name, BaseType argument, string expected)
    {
        // Arrange
        var call = Intrinsic(name, I, Var("a", argument));

        // Act
        var (cpp, emitter) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe(expected);
        emitter.RequiredHeaders.ShouldBe(["cmath"]);
    }

    /// <summary><code>size(v)</code> i <code>size((v))</code></summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Emit_Size_ShouldCastSizeToInt(bool parenthesized)
    {
        // Arrange
        var v = Var("v", ArrayType(I));
        if (parenthesized)
        {
            v = new ParenExpr(v, L(1));
            _model.SetType(v, ArrayType(I));
        }

        var call = Intrinsic("size", I, v);

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("static_cast<int>(v.size())");
    }

    /// <summary><code>size(m, d)</code></summary>
    [Fact]
    public void Emit_SizeWithDimension_ShouldPassDimension()
    {
        // Arrange
        var call = Intrinsic("size", I, Var("m", ArrayType(R, 2)), Var("d", I));

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("static_cast<int>(m.size(d))");
    }

    /// <summary><code>sum(v)</code>, <code>maxval(v)</code>, <code>minval(v)</code></summary>
    [Theory]
    [InlineData("sum", BaseType.Integer)]
    [InlineData("sum", BaseType.Real)]
    [InlineData("maxval", BaseType.Real)]
    [InlineData("minval", BaseType.DoublePrecision)]
    public void Emit_Reduction_ShouldCallArrayMethod(string name, BaseType element)
    {
        // Arrange
        var call = Intrinsic(name, element, Var("v", ArrayType(element)));

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe($"v.{name}()");
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// character(len=5) :: s
    /// character(len=*) :: t
    /// len(s), len(t)
    /// </code>
    /// </summary>
    [Theory]
    [InlineData(5L)]
    [InlineData(null)]
    public void Emit_LenOfVariable_ShouldAskTheString(long? length)
    {
        // Arrange
        var call = Intrinsic("len", I, Var("s", FortranType.Character(length)));

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("static_cast<int>(s.length())");
    }

    /// <summary><code>len('čaj')</code>: gfortran counts bytes.</summary>
    [Fact]
    public void Emit_LenOfLiteral_ShouldBeByteCount()
    {
        // Arrange
        var literal = new StringLiteral("čaj", L(1));
        _model.SetType(literal, FortranType.Character(3));
        var call = Intrinsic("len", I, literal);

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("4");
    }

    /// <summary><code>character(len=3) :: names(2); len(names)</code></summary>
    [Fact]
    public void Emit_LenOfArray_ShouldBeElementLength()
    {
        // Arrange
        var names = Var("names", FortranType.Character(3).WithDims(ArrayType(I).Dims[0]));
        var call = Intrinsic("len", I, names);

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("3");
    }

    /// <summary><code>len(s // 'x')</code> uz <c>character(len=*) :: s</c>.</summary>
    [Fact]
    public void Emit_LenOfExpressionWithUnknownLength_ShouldAskTheValue()
    {
        // Arrange
        var literal = new StringLiteral("x", L(1));
        var concat = new BinaryExpr(BinaryOp.Concat, Var("s", FortranType.Character(null)), literal, L(1));
        _model.SetType(literal, FortranType.Character(1)).SetType(concat, FortranType.Character(null));
        var call = Intrinsic("len", I, concat);

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        cpp.ShouldBe("static_cast<int>(concat(s, \"x\").length())");
    }

    /// <summary>
    /// <code>sqrt(v)</code>, <code>sum(v + 1)</code> and <code>len</code> of a <c>character(len=*)</c> array:
    /// valid Fortran that CodeGen does not translate.
    /// </summary>
    [Theory]
    [InlineData("elemental")]
    [InlineData("reduction of expression")]
    [InlineData("size of expression")]
    [InlineData("len of assumed length array")]
    public void Emit_IntrinsicOverUnsupportedArray_ShouldReportCodeGenUnsupported(string kind)
    {
        // Arrange
        var v = Var("v", ArrayType(R));
        var sum = new BinaryExpr(BinaryOp.Add, v, Int(1), L(1));
        _model.SetType(sum, ArrayType(R));
        var call = kind switch
        {
            "elemental" => Intrinsic("sqrt", ArrayType(R), v),
            "reduction of expression" => Intrinsic("sum", R, sum),
            "size of expression" => Intrinsic("size", I, sum),
            _ => Intrinsic("len", I, Var("t", FortranType.Character(null).WithDims(ArrayType(I).Dims[0]))),
        };

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        _diagnostics.ShouldHaveSingleItem().Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        cpp.ShouldContain("/* unsupported */");
    }

    /// <summary>An intrinsic the analyzer knows, but CodeGen has no emitter for (e.g. <c>modulo</c>).</summary>
    [Fact]
    public void Emit_IntrinsicWithoutEmitter_ShouldReportCodeGenUnsupported()
    {
        // Arrange
        var call = Intrinsic("modulo", I, Var("a", I), Var("b", I));

        // Act
        var (cpp, _) = EmitIntrinsic(call);

        // Assert
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        diagnostic.Severity.ShouldBe(Severity.Unsupported);
        cpp.ShouldBe("/* unsupported */");
    }
}
