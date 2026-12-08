using System.Runtime.CompilerServices;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen;

public partial class ExprEmitterTests
{
    // xUnit pravi novu instancu klase za svaki test, pa bag i emiter nisu deljeni između testova.
    private readonly DiagnosticBag _diagnostics = new();
    private readonly ExprEmitter _emitter;

    public ExprEmitterTests()
    {
        _emitter = new ExprEmitter(_diagnostics);
    }

    private static SourceSpan L(int line) => new("test.f90", line, 1, line, 1);

    private static Expr Int(long value) => new IntLiteral(value, value.ToString(), L(1));
    private static Expr Name(string name) => new NameExpr(name, L(1));
    private static Expr Bin(BinaryOp op, Expr left, Expr right) => new BinaryExpr(op, left, right, L(1));
    private static Expr Un(UnaryOp op, Expr operand) => new UnaryExpr(op, operand, L(1));
    private static Expr Paren(Expr inner) => new ParenExpr(inner, L(1));
    private static FortranType Scalar(BaseType type) => new(type, []);

    /// <summary>
    /// Emiter sa modelom u kome zadati izrazi imaju zadate tipove. <c>**</c> bira <c>ipow</c> ili <c>rpow</c>
    /// po tipovima operanada iz modela (ugovor #6), pa im testovi za <c>**</c> moraju dati tip.
    /// </summary>
    private ExprEmitter EmitterWithTypes(params (Expr Expr, FortranType Type)[] types)
    {
        var builder = new SemanticModelBuilder();
        foreach (var (expr, type) in types)
            builder.SetType(expr, type);
        return new ExprEmitter(_diagnostics, builder.Build());
    }

    // ---------------------------------------------------------------------
    // Literali i imena
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(2147483647)]
    public void Emit_IntLiteral_ShouldUseOriginalText(long value)
    {
        // Arrange
        var expr = Int(value);

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe(value.ToString());
    }

    /// <summary>
    /// <code>x</code>
    /// </summary>
    [Fact]
    public void Emit_NameExpr_ShouldEmitName()
    {
        // Arrange
        var expr = Name("x");

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("x");
    }

    [Theory]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public void Emit_LogicalLiteral_ShouldBeLowercaseCppBool(bool value, string expected)
    {
        // Arrange
        var expr = new LogicalLiteral(value, L(1));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe(expected);
    }

    // Single precision dobija sufiks f, a d/D eksponent double literala postaje e.
    [Theory]
    [InlineData("1.0", false, "1.0f")]
    [InlineData("1.5e3", false, "1.5e3f")]
    [InlineData(".5", false, ".5f")]
    [InlineData("1.5d3", true, "1.5e3")]
    [InlineData("2.5D-2", true, "2.5e-2")]
    [InlineData("1.0d0", true, "1.0e0")]
    public void Emit_RealLiteral_ShouldMapSingleAndDoublePrecision(string text, bool isDouble, string expected)
    {
        // Arrange
        var expr = new RealLiteral(text, isDouble, L(1));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>'hello'</code>
    /// </summary>
    [Fact]
    public void Emit_StringLiteral_ShouldBeInDoubleQuotes()
    {
        // Arrange
        var expr = new StringLiteral("hello", L(1));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("\"hello\"");
    }

    [Theory]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("a\\b", "\"a\\\\b\"")]
    [InlineData("", "\"\"")]
    public void Emit_StringLiteral_ShouldEscapeQuoteAndBackslash(string value, string expected)
    {
        // Arrange
        var expr = new StringLiteral(value, L(1));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe(expected);
    }

    // ---------------------------------------------------------------------
    // Binarni operatori
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>a + b</code>  (isto za -, *, /)
    /// </summary>
    [Theory]
    [InlineData(BinaryOp.Add, "a + b")]
    [InlineData(BinaryOp.Sub, "a - b")]
    [InlineData(BinaryOp.Mul, "a * b")]
    [InlineData(BinaryOp.Div, "a / b")]
    public void Emit_ArithmeticBinary_ShouldUseCppOperator(BinaryOp op, string expected)
    {
        // Arrange
        var expr = Bin(op, Name("a"), Name("b"));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>a == b</code> i <code>a .eq. b</code> su isti operator.
    /// </summary>
    [Theory]
    [InlineData(BinaryOp.Eq, "a == b")]
    [InlineData(BinaryOp.Ne, "a != b")]
    [InlineData(BinaryOp.Lt, "a < b")]
    [InlineData(BinaryOp.Le, "a <= b")]
    [InlineData(BinaryOp.Gt, "a > b")]
    [InlineData(BinaryOp.Ge, "a >= b")]
    public void Emit_RelationalBinary_ShouldUseCppOperator(BinaryOp op, string expected)
    {
        // Arrange
        var expr = Bin(op, Name("a"), Name("b"));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>a .and. b</code>, <code>.or.</code>, <code>.eqv.</code>, <code>.neqv.</code>
    /// </summary>
    [Theory]
    [InlineData(BinaryOp.And, "a && b")]
    [InlineData(BinaryOp.Or, "a || b")]
    [InlineData(BinaryOp.Eqv, "a == b")]
    [InlineData(BinaryOp.Neqv, "a != b")]
    public void Emit_LogicalBinary_ShouldUseCppOperator(BinaryOp op, string expected)
    {
        // Arrange
        var expr = Bin(op, Name("a"), Name("b"));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>a ** 2</code>
    /// </summary>
    [Fact]
    public void Emit_Pow_ShouldBeIpowCall()
    {
        // Arrange
        var a = Name("a");
        var two = Int(2);
        var expr = Bin(BinaryOp.Pow, a, two);
        var emitter = EmitterWithTypes((a, FortranType.Integer), (two, FortranType.Integer));

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("ipow(a, 2)");
    }

    /// <summary>
    /// <code>2 ** 3 ** 2</code>  (desno asocijativno: 2 ** (3 ** 2))
    /// </summary>
    [Fact]
    public void Emit_NestedPow_ShouldNestIpowCalls()
    {
        // Arrange
        var two = Int(2);
        var three = Int(3);
        var innerTwo = Int(2);
        var inner = Bin(BinaryOp.Pow, three, innerTwo);
        var expr = Bin(BinaryOp.Pow, two, inner);
        var emitter = EmitterWithTypes(
            (two, FortranType.Integer), (three, FortranType.Integer),
            (innerTwo, FortranType.Integer), (inner, FortranType.Integer));

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("ipow(2, ipow(3, 2))");
    }

    // ---------------------------------------------------------------------
    // ** : ipow za ceo eksponent, rpow za realan (odluke o runtime-u #10)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>x ** n</code>  (n INTEGER; x INTEGER, REAL ili DOUBLE PRECISION)
    /// </summary>
    [Theory]
    [InlineData(BaseType.Integer)]
    [InlineData(BaseType.Real)]
    [InlineData(BaseType.DoublePrecision)]
    public void Emit_PowWithIntegerExponent_ShouldBeIpowCallWithoutCast(BaseType baseType)
    {
        // Arrange
        var x = Name("x");
        var n = Name("n");
        var expr = Bin(BinaryOp.Pow, x, n);
        var emitter = EmitterWithTypes((x, Scalar(baseType)), (n, FortranType.Integer));

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("ipow(x, n)");
    }

    /// <summary>
    /// <code>x ** y</code>  (oba REAL ili oba DOUBLE PRECISION)
    /// </summary>
    [Theory]
    [InlineData(BaseType.Real)]
    [InlineData(BaseType.DoublePrecision)]
    public void Emit_PowWithRealExponentOfSameType_ShouldBeRpowCallWithoutCast(BaseType type)
    {
        // Arrange
        var x = Name("x");
        var y = Name("y");
        var expr = Bin(BinaryOp.Pow, x, y);
        var emitter = EmitterWithTypes((x, Scalar(type)), (y, Scalar(type)));

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("rpow(x, y)");
    }

    /// <summary>
    /// <code>x ** y</code>  (y realan, x drugog tipa): operand se pretvara u promovisani tip, kao u Fortranu
    /// (ugovor #11), jer <c>rpow</c> traži isti tip oba argumenta.
    /// </summary>
    [Theory]
    [InlineData(BaseType.Integer, BaseType.Real, "rpow(static_cast<float>(x), y)")]
    [InlineData(BaseType.Integer, BaseType.DoublePrecision, "rpow(static_cast<double>(x), y)")]
    [InlineData(BaseType.Real, BaseType.DoublePrecision, "rpow(static_cast<double>(x), y)")]
    [InlineData(BaseType.DoublePrecision, BaseType.Real, "rpow(x, static_cast<double>(y))")]
    public void Emit_PowWithRealExponentOfOtherType_ShouldCastToPromotedType(
        BaseType baseType, BaseType exponentType, string expected)
    {
        // Arrange
        var x = Name("x");
        var y = Name("y");
        var expr = Bin(BinaryOp.Pow, x, y);
        var emitter = EmitterWithTypes((x, Scalar(baseType)), (y, Scalar(exponentType)));

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>2.0 ** 0.5</code>  (bio je ipow(2.0f, 0.5f), što daje 1.0 umesto 1.41421354)
    /// </summary>
    [Fact]
    public void Emit_PowOfRealLiterals_ShouldBeRpowCall()
    {
        // Arrange
        var two = new RealLiteral("2.0", false, L(1));
        var half = new RealLiteral("0.5", false, L(1));
        var expr = Bin(BinaryOp.Pow, two, half);
        var emitter = EmitterWithTypes((two, FortranType.Real), (half, FortranType.Real));

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("rpow(2.0f, 0.5f)");
    }

    /// <summary>
    /// <code>a ** 2</code>  (emiter bez SemanticModel-a): bez tipa eksponenta ne zna se ipow ili rpow,
    /// a pogađanje bi tiho dalo pogrešan rezultat, pa je to greška u alatu.
    /// </summary>
    [Fact]
    public void Emit_PowWithoutModel_ShouldThrowInvalidOperation()
    {
        // Arrange
        var expr = Bin(BinaryOp.Pow, Name("a"), Int(2));

        // Act
        var act = () => _emitter.Emit(expr);

        // Assert
        act.ShouldThrow<InvalidOperationException>();
    }

    /// <summary>
    /// <code>a ** n</code>  (model nema tip za n; ugovor #6)
    /// </summary>
    [Fact]
    public void Emit_PowWithUntypedExponent_ShouldThrowInvalidOperation()
    {
        // Arrange
        var a = Name("a");
        var expr = Bin(BinaryOp.Pow, a, Name("n"));
        var emitter = EmitterWithTypes((a, FortranType.Real));

        // Act
        var act = () => emitter.Emit(expr);

        // Assert
        act.ShouldThrow<InvalidOperationException>();
    }

    // ---------------------------------------------------------------------
    // Unarni operatori
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>-a</code>, <code>+a</code>, <code>.not. a</code>
    /// </summary>
    [Theory]
    [InlineData(UnaryOp.Minus, "-a")]
    [InlineData(UnaryOp.Plus, "+a")]
    [InlineData(UnaryOp.Not, "!a")]
    public void Emit_Unary_ShouldPutOperatorDirectlyBeforeOperand(UnaryOp op, string expected)
    {
        // Arrange
        var expr = Un(op, Name("a"));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe(expected);
    }

    // ---------------------------------------------------------------------
    // Zagrade
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>(a + b) * 3</code>  (zagrade iz izvora, bez dodatnih)
    /// </summary>
    [Fact]
    public void Emit_ParenExprAsOperand_ShouldNotAddExtraParentheses()
    {
        // Arrange
        var expr = Bin(BinaryOp.Mul, Paren(Bin(BinaryOp.Add, Name("a"), Name("b"))), Int(3));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("(a + b) * 3");
    }

    /// <summary>
    /// <code>(a)</code>
    /// </summary>
    [Fact]
    public void Emit_ParenExpr_ShouldKeepSourceParentheses()
    {
        // Arrange
        var expr = Paren(Name("a"));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("(a)");
    }

    /// <summary>
    /// <code>a + b * 3</code>  (stablo: a + (b * 3))
    /// </summary>
    [Fact]
    public void Emit_BinaryInsideBinary_ShouldParenthesizeInnerOperand()
    {
        // Arrange
        var expr = Bin(BinaryOp.Add, Name("a"), Bin(BinaryOp.Mul, Name("b"), Int(3)));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("a + (b * 3)");
    }

    /// <summary>
    /// <code>a - b - 3</code>  (levo asocijativno: (a - b) - 3)
    /// </summary>
    [Fact]
    public void Emit_LeftNestedBinary_ShouldParenthesizeLeftOperand()
    {
        // Arrange
        var expr = Bin(BinaryOp.Sub, Bin(BinaryOp.Sub, Name("a"), Name("b")), Int(3));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("(a - b) - 3");
    }

    /// <summary>
    /// Stablo je desno ugnježdeno: Add(3, Add(5, 6)).
    /// <code>3 + (5 + 6)</code>
    /// </summary>
    [Fact]
    public void Emit_RightNestedBinary_ShouldParenthesizeRightOperand()
    {
        // Arrange
        var expr = Bin(BinaryOp.Add, Int(3), Bin(BinaryOp.Add, Int(5), Int(6)));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("3 + (5 + 6)");
    }

    /// <summary>
    /// <code>-a * b</code>  (u Fortranu je to -(a * b))
    /// </summary>
    [Fact]
    public void Emit_UnaryOfBinary_ShouldParenthesizeOperand()
    {
        // Arrange
        var expr = Un(UnaryOp.Minus, Bin(BinaryOp.Mul, Name("a"), Name("b")));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("-(a * b)");
    }

    /// <summary>
    /// <code>- (-a)</code>  (bez zagrada bi u C++-u ispalo <c>--a</c>, dekrement)
    /// </summary>
    [Fact]
    public void Emit_UnaryOfUnary_ShouldParenthesizeOperand()
    {
        // Arrange
        var expr = Un(UnaryOp.Minus, Un(UnaryOp.Minus, Name("a")));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("-(-a)");
    }

    /// <summary>
    /// <code>(-a) * b</code>  (unarni izraz kao operand binarnog)
    /// </summary>
    [Fact]
    public void Emit_UnaryAsBinaryOperand_ShouldParenthesizeUnary()
    {
        // Arrange
        var expr = Bin(BinaryOp.Mul, Un(UnaryOp.Minus, Name("a")), Name("b"));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("(-a) * b");
    }

    /// <summary>
    /// <code>-a ** 2</code>  (stablo: -(a ** 2); Pow je poziv funkcije, pa mu zagrade ne trebaju)
    /// </summary>
    [Fact]
    public void Emit_UnaryOfPow_ShouldNotWrapIpowCall()
    {
        // Arrange
        var a = Name("a");
        var two = Int(2);
        var pow = Bin(BinaryOp.Pow, a, two);
        var expr = Un(UnaryOp.Minus, pow);
        var emitter = EmitterWithTypes(
            (a, FortranType.Integer), (two, FortranType.Integer), (pow, FortranType.Integer), (expr, FortranType.Integer));

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("-ipow(a, 2)");
    }

    /// <summary>
    /// <code>a + b ** 2</code>
    /// </summary>
    [Fact]
    public void Emit_PowAsBinaryOperand_ShouldNotWrapIpowCall()
    {
        // Arrange
        var b = Name("b");
        var two = Int(2);
        var a = Name("a");
        var pow = Bin(BinaryOp.Pow, b, two);
        var expr = Bin(BinaryOp.Add, a, pow);
        var emitter = EmitterWithTypes(
            (a, FortranType.Integer), (b, FortranType.Integer), (two, FortranType.Integer),
            (pow, FortranType.Integer), (expr, FortranType.Integer));

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("a + ipow(b, 2)");
    }

    /// <summary>
    /// <code>a // b</code>
    /// </summary>
    [Fact]
    public void Emit_Concat_ShouldBeConcatCall()
    {
        // Arrange
        var expr = Bin(BinaryOp.Concat, Name("a"), Name("b"));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("concat(a, b)");
    }

    /// <summary>
    /// <code>a // b // c</code>  (levo asocijativno)
    /// </summary>
    [Fact]
    public void Emit_NestedConcat_ShouldNestConcatCalls()
    {
        // Arrange
        var expr = Bin(BinaryOp.Concat, Bin(BinaryOp.Concat, Name("a"), Name("b")), Name("c"));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("concat(concat(a, b), c)");
    }

    /// <summary>
    /// <code>(a + b) ** 2</code>
    /// </summary>
    [Fact]
    public void Emit_PowWithParenBase_ShouldKeepSourceParentheses()
    {
        // Arrange
        var a = Name("a");
        var b = Name("b");
        var add = Bin(BinaryOp.Add, a, b);
        var sum = Paren(add);
        var two = Int(2);
        var expr = Bin(BinaryOp.Pow, sum, two);
        var emitter = EmitterWithTypes(
            (a, FortranType.Integer), (b, FortranType.Integer), (add, FortranType.Integer),
            (sum, FortranType.Integer), (two, FortranType.Integer), (expr, FortranType.Integer));

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("ipow((a + b), 2)");
    }

    /// <summary>
    /// <code>.not. a .and. b</code>  (stablo: (.not. a) .and. b)
    /// </summary>
    [Fact]
    public void Emit_NotAsAndOperand_ShouldParenthesizeUnary()
    {
        // Arrange
        var expr = Bin(BinaryOp.And, Un(UnaryOp.Not, Name("a")), Name("b"));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("(!a) && b");
    }

    /// <summary>
    /// <code>a &lt; b .and. c &gt; d</code>  (stablo: (a &lt; b) .and. (c &gt; d))
    /// </summary>
    [Fact]
    public void Emit_RelationalsInsideAnd_ShouldParenthesizeBothOperands()
    {
        // Arrange
        var expr = Bin(BinaryOp.And,
            Bin(BinaryOp.Lt, Name("a"), Name("b")),
            Bin(BinaryOp.Gt, Name("c"), Name("d")));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("(a < b) && (c > d)");
    }

    /// <summary>
    /// <code>a + b + c + d</code>  (stablo ((a + b) + c) + d)
    /// </summary>
    [Fact]
    public void Emit_DeeplyLeftNestedBinary_ShouldParenthesizeEveryLevel()
    {
        // Arrange
        var ab = Bin(BinaryOp.Add, Name("a"), Name("b"));
        var abc = Bin(BinaryOp.Add, ab, Name("c"));
        var expr = Bin(BinaryOp.Add, abc, Name("d"));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("((a + b) + c) + d");
    }

    /// <summary><code>mod(i, 2)</code>, semanticki prepoznat kao intrinsic.</summary>
    [Fact]
    public void Emit_IntrinsicMod_ShouldEmitRuntimeMod()
    {
        // Arrange
        var i = new NameExpr("i", L(1));
        var two = new IntLiteral(2, "2", L(1));
        var expr = new NameOrCall("mod", [i, two], L(1));
        var unit = new MainProgram("test", [], [], [], L(1));
        var builder = new SemanticModelBuilder();
        var unitSymbol = builder.DeclareUnit(unit);
        builder.DeclareVariable(unitSymbol, "i", FortranType.Integer);
        builder.SetType(i, FortranType.Integer)
            .SetType(two, FortranType.Integer)
            .SetType(expr, FortranType.Integer)
            .SetKind(expr, NameOrCallKind.IntrinsicCall);
        var emitter = new ExprEmitter(_diagnostics, builder.Build());

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("mod(i, 2)");
        _diagnostics.Count.ShouldBe(0);
    }

    // ---------------------------------------------------------------------
    // Element niza (#16)
    // ---------------------------------------------------------------------

    /// <summary>Element niza kako ga predaje SemanticAnalyzer: vrsta ArrayElement i tipovi indeksa.</summary>
    private static NameOrCall Element(SemanticModelBuilder builder, string name, params Expr[] indices)
    {
        var element = new NameOrCall(name, [.. indices], L(1));
        builder.SetKind(element, NameOrCallKind.ArrayElement).SetType(element, FortranType.Integer);
        foreach (var index in indices)
            builder.SetType(index, FortranType.Integer);
        return element;
    }

    /// <summary>
    /// <code>
    /// v(1)
    /// m(2, 3)
    /// </code>
    /// </summary>
    [Theory]
    [InlineData("v(1)", "v", 1L)]
    [InlineData("m(2, 3)", "m", 2L, 3L)]
    public void Emit_ArrayElement_ShouldIndexWithEveryDimension(string expected, string name, params long[] indices)
    {
        // Arrange
        var builder = new SemanticModelBuilder();
        var expr = Element(builder, name, [.. indices.Select(Int)]);
        var emitter = new ExprEmitter(_diagnostics, builder.Build());

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe(expected);
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary><code>v(i + 1)</code></summary>
    [Fact]
    public void Emit_ArrayElementWithExpressionIndex_ShouldTranslateIndex()
    {
        // Arrange
        var builder = new SemanticModelBuilder();
        var i = Name("i");
        var one = Int(1);
        builder.SetType(i, FortranType.Integer).SetType(one, FortranType.Integer);
        var expr = Element(builder, "v", Bin(BinaryOp.Add, i, one));
        var emitter = new ExprEmitter(_diagnostics, builder.Build());

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("v(i + 1)");
    }

    /// <summary><code>v(1) * 2</code></summary>
    [Fact]
    public void Emit_ArrayElementAsOperand_ShouldNotParenthesize()
    {
        // Arrange
        var builder = new SemanticModelBuilder();
        var element = Element(builder, "v", Int(1));
        var two = Int(2);
        var expr = Bin(BinaryOp.Mul, element, two);
        builder.SetType(two, FortranType.Integer).SetType(expr, FortranType.Integer);
        var emitter = new ExprEmitter(_diagnostics, builder.Build());

        // Act
        var cpp = emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("v(1) * 2");
        _diagnostics.ShouldBeEmpty();
    }

    // ---------------------------------------------------------------------
    // Nepodržani čvorovi (dijagnostike)
    // ---------------------------------------------------------------------

    // Čvorovi koje parser podržava, a CodeGen još ne (nizovi i pozivi dolaze u kasnijim issue-ima).
    public static TheoryData<Expr> UnsupportedNodes => new()
    {
        new NameOrCall("f", [new IntLiteral(1, "1", L(7))], L(7)),
        new RangeExpr(null, null, null, L(7)),
        new ArrayConstructor([new IntLiteral(1, "1", L(7))], L(7)),
    };

    /// <summary>
    /// <code>f(1)</code>, <code>(/ 1 /)</code>  (čvor koji CodeGen ne podržava)
    /// </summary>
    [Theory]
    [MemberData(nameof(UnsupportedNodes))]
    public void Emit_UnsupportedNode_ShouldAddUnsupportedDiagnosticAtNodeSpan(Expr expr)
    {
        // Arrange

        // Act
        _emitter.Emit(expr);

        // Assert
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        diagnostic.Severity.ShouldBe(Severity.Unsupported);
        diagnostic.Span.ShouldBe(expr.Span);
    }

    /// <summary>
    /// <code>f(1)</code>
    /// </summary>
    [Fact]
    public void Emit_UnsupportedNode_ShouldReturnPlaceholderInsteadOfThrowing()
    {
        // Arrange
        var expr = new NameOrCall("f", [new IntLiteral(1, "1", L(1))], L(1));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("/* unsupported */");
    }

    /// <summary>
    /// <code>f(1) + g(2)</code>  (emitovanje se nastavlja, pa se prijavljuju obe greške)
    /// </summary>
    [Fact]
    public void Emit_TwoUnsupportedNodes_ShouldReportBothAndKeepEmitting()
    {
        // Arrange
        var f = new NameOrCall("f", [new IntLiteral(1, "1", L(1))], L(1));
        var g = new NameOrCall("g", [new IntLiteral(2, "2", L(2))], L(2));
        var expr = Bin(BinaryOp.Add, f, g);

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldBe("/* unsupported */ + /* unsupported */");
        _diagnostics.Count.ShouldBe(2);
        _diagnostics.Select(d => d.Span.StartLine).ShouldBe([1, 2]);
        _diagnostics.ShouldAllBe(d => d.Code == DiagnosticCodes.CodeGenUnsupportedNode);
    }

    /// <summary>
    /// <code>a + f(1)</code>  (podržani deo ostaje ispravno emitovan)
    /// </summary>
    [Fact]
    public void Emit_UnsupportedNodeInsideSupportedExpr_ShouldKeepSupportedPart()
    {
        // Arrange
        var f = new NameOrCall("f", [new IntLiteral(1, "1", L(1))], L(1));
        var expr = Bin(BinaryOp.Add, Name("a"), f);

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        cpp.ShouldStartWith("a + ");
        _diagnostics.ShouldHaveSingleItem();
    }

    /// <summary>
    /// <code>f(1)</code>  (posle ovoga CodeGen ne sme da vrati kod)
    /// </summary>
    [Fact]
    public void Emit_UnsupportedNode_ShouldMakeCanGenerateFalse()
    {
        // Arrange
        var expr = new NameOrCall("f", [new IntLiteral(1, "1", L(1))], L(1));

        // Act
        _emitter.Emit(expr);

        // Assert
        _diagnostics.CanGenerate.ShouldBeFalse();
    }

    /// <summary>
    /// <code>a + b * 3</code>
    /// </summary>
    [Fact]
    public void Emit_SupportedExpr_ShouldNotAddDiagnostics()
    {
        // Arrange
        var expr = Bin(BinaryOp.Add, Name("a"), Bin(BinaryOp.Mul, Name("b"), Int(3)));

        // Act
        _emitter.Emit(expr);

        // Assert
        _diagnostics.ShouldBeEmpty();
        _diagnostics.CanGenerate.ShouldBeTrue();
    }

    // ---------------------------------------------------------------------
    // Reflection: svaki konkretan Expr (issue #14, ugovor #15)
    // ---------------------------------------------------------------------

    /// <summary>Izrazi koje ExprEmitter prevodi u issue-u #14. Ostali moraju da daju F2C4002.</summary>
    private static readonly Type[] SupportedExpressions =
    [
        typeof(IntLiteral), typeof(RealLiteral), typeof(LogicalLiteral), typeof(StringLiteral),
        typeof(NameExpr), typeof(UnaryExpr), typeof(BinaryExpr), typeof(ParenExpr),
    ];

    private static IEnumerable<Type> ConcreteExpressionTypes() =>
        typeof(Expr).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(Expr)) && !t.IsAbstract)
            .OrderBy(t => t.Name, StringComparer.Ordinal);

    /// <summary>Svaki konkretan Expr record koji ExprEmitter još ne prevodi, otkriven preko reflection-a.</summary>
    public static TheoryData<Type> UnsupportedExpressionTypes()
    {
        var data = new TheoryData<Type>();
        foreach (var type in ConcreteExpressionTypes().Except(SupportedExpressions))
            data.Add(type);
        return data;
    }

    /// <summary>
    /// Reflection test iz issue-a #14: <c>switch</c> ne proverava potpunost (ugovor #15), pa za svaki
    /// konkretan Expr koji nije u <see cref="SupportedExpressions"/> (NameOrCall, RangeExpr,
    /// ArrayConstructor i svaki novi record koji se doda u AST) emiter mora da prijavi F2C4002
    /// Unsupported na mestu čvora i vrati placeholder, a ne da baci izuzetak ili tiho napiše nešto.
    /// Čvor se pravi bez konstruktora: emiter za nepodržan izraz sme da pročita samo tip i Span.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnsupportedExpressionTypes))]
    public void Emit_ExpressionOutsideIssueScope_ShouldReportCodeGenUnsupported(Type expressionType)
    {
        // Arrange
        var expr = (Expr)RuntimeHelpers.GetUninitializedObject(expressionType);
        typeof(Node).GetProperty(nameof(Node.Span))!.SetValue(expr, L(5));

        // Act
        var cpp = _emitter.Emit(expr);

        // Assert
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        diagnostic.Severity.ShouldBe(Severity.Unsupported);
        diagnostic.Span.ShouldBe(L(5));
        cpp.ShouldBe("/* unsupported */");
    }

    /// <summary>
    /// Čuva reflection test od toga da prođe naprazno: lista podržanih mora da postoji u AST-u
    /// (inače je zastarela), a van opsega mora da ostane bar jedan poznat čvor.
    /// </summary>
    [Fact]
    public void ConcreteExpressionTypes_ShouldIncludeSupportedAndOutOfScopeExpressions()
    {
        // Arrange
        var all = ConcreteExpressionTypes().ToList();

        // Act
        var outOfScope = all.Except(SupportedExpressions).ToList();

        // Assert
        SupportedExpressions.ShouldBeSubsetOf(all);
        outOfScope.ShouldContain(typeof(NameOrCall));
        outOfScope.ShouldContain(typeof(ArrayConstructor));
    }

    // ---------------------------------------------------------------------
    // Interne greške (izuzeci)
    // ---------------------------------------------------------------------

    // Nevažeći operator nije greška u korisnikovom ulazu nego u alatu, pa se baca izuzetak
    // umesto da se upiše dijagnostika.
    [Fact]
    public void Emit_UndefinedBinaryOp_ShouldThrowInsteadOfEmittingWrongCode()
    {
        // Arrange
        var expr = Bin((BinaryOp)999, Name("a"), Name("b"));

        // Act
        var act = () => _emitter.Emit(expr);

        // Assert
        Should.Throw<NotSupportedException>(act);
    }

    [Fact]
    public void Emit_UndefinedUnaryOp_ShouldThrowInsteadOfEmittingWrongCode()
    {
        // Arrange
        var expr = Un((UnaryOp)999, Name("a"));

        // Act
        var act = () => _emitter.Emit(expr);

        // Assert
        Should.Throw<NotSupportedException>(act);
    }
}
