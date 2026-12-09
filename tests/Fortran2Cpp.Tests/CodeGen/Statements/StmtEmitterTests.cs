using System.Runtime.CompilerServices;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.CodeGen.Statements;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Statements;

/// <summary>
/// Testovi za StmtEmitter u opsegu issue-a #14: <c>PRINT</c> → <c>Print() &lt;&lt; a &lt;&lt; b;</c>,
/// <c>READ</c> → <c>Read() &gt;&gt; a &gt;&gt; b;</c> (odluke o runtime-u #7, imena bez <c>f2c::</c> po odluci
/// o <c>using namespace f2c;</c>) i dodela sa konverzijom tipa (ugovor #11, TypeConversions, odluka od
/// 2026-12-02 #6–#8), i u opsegu issue-a #15: IF / ELSE IF / ELSE, DO, DO WHILE, DO bez kontrole,
/// EXIT → <c>break</c>, CYCLE → <c>continue</c>, CONTINUE bez efekta, i u opsegu issue-a #17 CALL, RETURN i
/// STOP (u <c>StmtEmitterTests.Procedures.cs</c>). Ostale naredbe su van opsega i daju F2C4002 sa severity <c>Unsupported</c> (odluka od 2026-12-02 #1 i #2).
/// Ponašanje DO petlje (broj prolaza, vrednost promenljive posle petlje) proveravaju E2E testovi
/// u <c>EndToEnd/Phase1SamplesTests</c>, jer zavisi od izvršavanja, a ne od oblika koda.
/// </summary>
public partial class StmtEmitterTests
{
    // xUnit pravi novu instancu klase za svaki test, pa writer, bag i builder nisu deljeni između testova.
    private readonly DiagnosticBag _diagnostics = new();
    private readonly CppWriter _writer = new();
    private readonly SemanticModelBuilder _builder = new();
    private readonly UnitSymbol _program;

    public StmtEmitterTests()
    {
        _program = _builder.DeclareUnit(new MainProgram("p", [], [], [], L(1)));
    }

    /// <summary>
    /// Emiter se pravi tek posle Arrange-a: <c>SemanticModelBuilder.Build()</c> kopira rečnike,
    /// pa model napravljen ranije ne bi video tipove koje test kasnije doda.
    /// </summary>
    private StmtEmitter CreateEmitter()
    {
        var model = _builder.Build();
        return new StmtEmitter(_writer, new ExprEmitter(_diagnostics, model), _diagnostics, model);
    }

    /// <summary>Emituje naredbe redom, jednim emiterom, i vraća sve što je napisano.</summary>
    private string Emit(params Stmt[] statements)
    {
        var emitter = CreateEmitter();
        foreach (var stmt in statements)
            emitter.Emit(stmt);
        return _writer.GetCode();
    }

    private static SourceSpan L(int line) => new("test.f90", line, 1, line, 1);

    // Pomoćne metode prave čvor i odmah upisuju njegov tip u model (ugovor #6), kao SemanticAnalyzer.

    private Expr Int(long value)
    {
        var e = new IntLiteral(value, value.ToString(), L(2));
        _builder.SetType(e, FortranType.Integer);
        return e;
    }

    private Expr Real(string text)
    {
        var e = new RealLiteral(text, false, L(2));
        _builder.SetType(e, FortranType.Real);
        return e;
    }

    private Expr Dbl(string text)
    {
        var e = new RealLiteral(text, true, L(2));
        _builder.SetType(e, FortranType.Double);
        return e;
    }

    private Expr Bool(bool value)
    {
        var e = new LogicalLiteral(value, L(2));
        _builder.SetType(e, FortranType.Logical);
        return e;
    }

    private Expr Str(string value)
    {
        var e = new StringLiteral(value, L(2));
        _builder.SetType(e, FortranType.Character(value.Length));
        return e;
    }

    private Expr Bin(BinaryOp op, Expr left, Expr right, FortranType type)
    {
        var e = new BinaryExpr(op, left, right, L(2));
        _builder.SetType(e, type);
        return e;
    }

    /// <summary>Deklariše promenljivu (ako već nije) i vraća NameExpr vezan za nju, sa njenim tipom.</summary>
    private NameExpr Var(string name, FortranType type)
    {
        var symbol = _program.Lookup(name)
                     ?? _builder.DeclareVariable(_program, name, type, declaredAt: L(1));
        var e = new NameExpr(name, L(2));
        _builder.Bind(e, symbol).SetType(e, symbol.Type);
        return e;
    }

    /// <summary>Element niza <c>a(1)</c>: NameOrCall vrste ArrayElement, sa tipom elementa.</summary>
    private NameOrCall Element(string name, FortranType elementType)
    {
        var arrayType = elementType.WithDims(new ArrayDim(Int(1), Int(10)));
        var symbol = _program.Lookup(name)
                     ?? _builder.DeclareVariable(_program, name, arrayType, declaredAt: L(1));
        var e = new NameOrCall(name, [Int(1)], L(2));
        _builder.Bind(e, symbol).SetType(e, elementType).SetKind(e, NameOrCallKind.ArrayElement);
        return e;
    }

    private static FortranType TypeOf(BaseType baseType) => baseType switch
    {
        BaseType.Integer => FortranType.Integer,
        BaseType.Real => FortranType.Real,
        BaseType.DoublePrecision => FortranType.Double,
        BaseType.Logical => FortranType.Logical,
        BaseType.Character => FortranType.Character(5),
        _ => throw new ArgumentOutOfRangeException(nameof(baseType)),
    };

    /// <summary>Literal datog osnovnog tipa, za Theory testove koji idu kroz celu tabelu konverzija.</summary>
    private Expr LiteralOf(BaseType baseType) => baseType switch
    {
        BaseType.Integer => Int(2),
        BaseType.Real => Real("2.5"),
        BaseType.DoublePrecision => Dbl("2.5d0"),
        BaseType.Logical => Bool(true),
        BaseType.Character => Str("x"),
        _ => throw new ArgumentOutOfRangeException(nameof(baseType)),
    };

    private void ShouldReportSingleCodeGenUnsupported(SourceSpan span)
    {
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        diagnostic.Severity.ShouldBe(Severity.Unsupported);
        diagnostic.Span.ShouldBe(span);
    }

    // ---------------------------------------------------------------------
    // PRINT
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// print *, 'Zdravo, svete'
    /// </code>
    /// Literal ide kao <c>"..."</c>: runtime ima overload za <c>const char*</c> (napomene za CodeGen).
    /// </summary>
    [Fact]
    public void EmitPrint_StringLiteral_ShouldStreamQuotedLiteral()
    {
        // Arrange
        var stmt = new PrintStmt([Str("Zdravo, svete")], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("Print() << \"Zdravo, svete\";\n");
    }

    /// <summary>
    /// <code>
    /// print *, n, x, y
    /// </code>
    /// Jedan privremeni Print po naredbi, stavke redom kao u izvoru (odluke o runtime-u #7).
    /// </summary>
    [Fact]
    public void EmitPrint_SeveralItems_ShouldStreamEachInSourceOrder()
    {
        // Arrange
        var stmt = new PrintStmt(
            [Var("n", FortranType.Integer), Var("x", FortranType.Double), Var("y", FortranType.Double)], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("Print() << n << x << y;\n");
    }

    /// <summary>
    /// <code>
    /// print *, 'povrsina =', a * b
    /// </code>
    /// Stavka može biti izraz; prevodi ga ExprEmitter.
    /// </summary>
    [Fact]
    public void EmitPrint_ExpressionItem_ShouldStreamTranslatedExpression()
    {
        // Arrange
        var product = Bin(BinaryOp.Mul, Var("a", FortranType.Real), Var("b", FortranType.Real), FortranType.Real);
        var stmt = new PrintStmt([Str("povrsina ="), product], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("Print() << \"povrsina =\" << a * b;\n");
    }

    /// <summary>
    /// <code>
    /// print *
    /// </code>
    /// gfortran ispisuje praznu liniju. Print bez stavki je i dalje naredba: destruktor završava liniju.
    /// </summary>
    [Fact]
    public void EmitPrint_NoItems_ShouldEmitEmptyPrint()
    {
        // Arrange
        var stmt = new PrintStmt([], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("Print();\n");
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// print *, a(1)
    /// </code>
    /// </summary>
    [Fact]
    public void EmitPrint_ArrayElementItem_ShouldStreamElement()
    {
        // Arrange
        var stmt = new PrintStmt([Element("a", FortranType.Integer)], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("Print() << a(1);\n");
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer :: v(10)
    /// print *, v
    /// </code>
    /// Ceo niz ispisuje runtime (<c>Print::operator&lt;&lt;</c> za <c>Array</c>).
    /// </summary>
    [Fact]
    public void EmitPrint_WholeArray_ShouldStreamArray()
    {
        // Arrange
        var stmt = new PrintStmt([ArrayVar("v")], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("Print() << v;\n");
        _diagnostics.ShouldBeEmpty();
    }

    // ---------------------------------------------------------------------
    // READ
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// read *, a
    /// </code>
    /// </summary>
    [Fact]
    public void EmitRead_SingleTarget_ShouldReadIntoVariable()
    {
        // Arrange
        var stmt = new ReadStmt([Var("a", FortranType.Real)], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("Read() >> a;\n");
    }

    /// <summary>
    /// <code>
    /// read *, a, b
    /// </code>
    /// Jedan Read po naredbi: svaki READ počinje od nove linije ulaza (odluke o runtime-u #7),
    /// pa se ciljevi iste naredbe ne smeju razbiti na više Read objekata.
    /// </summary>
    [Fact]
    public void EmitRead_SeveralTargets_ShouldUseSingleReadInSourceOrder()
    {
        // Arrange
        var stmt = new ReadStmt([Var("a", FortranType.Real), Var("b", FortranType.Real)], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("Read() >> a >> b;\n");
    }

    /// <summary>
    /// <code>
    /// read *, a(1)
    /// </code>
    /// </summary>
    [Fact]
    public void EmitRead_ArrayElementTarget_ShouldReadIntoElement()
    {
        // Arrange
        var stmt = new ReadStmt([Element("a", FortranType.Integer)], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("Read() >> a(1);\n");
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer :: v(10)
    /// read *, v
    /// </code>
    /// </summary>
    [Fact]
    public void EmitRead_WholeArray_ShouldReadIntoArray()
    {
        // Arrange
        var stmt = new ReadStmt([ArrayVar("v")], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("Read() >> v;\n");
        _diagnostics.ShouldBeEmpty();
    }

    // ---------------------------------------------------------------------
    // Dodela
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// integer :: a
    /// a = 2
    /// real :: a
    /// a = 2.5
    /// double precision :: a
    /// a = 2.5d0
    /// logical :: a
    /// a = .true.
    /// </code>
    /// Isti tip: bez cast-a i bez dijagnostika.
    /// </summary>
    [Theory]
    [InlineData(BaseType.Integer, "a = 2;\n")]
    [InlineData(BaseType.Real, "a = 2.5f;\n")]
    [InlineData(BaseType.DoublePrecision, "a = 2.5e0;\n")]
    [InlineData(BaseType.Logical, "a = true;\n")]
    public void EmitAssignment_SameType_ShouldAssignWithoutCast(BaseType baseType, string expected)
    {
        // Arrange
        var stmt = new Assignment(Var("a", TypeOf(baseType)), LiteralOf(baseType), L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe(expected);
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer :: a, b, c
    /// c = a / b
    /// </code>
    /// Desna strana je izraz; prevodi ga ExprEmitter (celobrojno deljenje ostaje <c>/</c> nad <c>int</c>).
    /// </summary>
    [Fact]
    public void EmitAssignment_ExpressionValue_ShouldAssignTranslatedExpression()
    {
        // Arrange
        var quotient = Bin(BinaryOp.Div, Var("a", FortranType.Integer), Var("b", FortranType.Integer),
            FortranType.Integer);
        var stmt = new Assignment(Var("c", FortranType.Integer), quotient, L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("c = a / b;\n");
    }

    /// <summary>
    /// <code>
    /// character(len=20) :: ime
    /// ime = 'Anja'
    /// </code>
    /// Različita dužina nije konverzija (TypeConversions: Same): FixedString sam dopunjava razmacima.
    /// </summary>
    [Fact]
    public void EmitAssignment_CharacterOfDifferentLength_ShouldAssignWithoutCast()
    {
        // Arrange
        var stmt = new Assignment(Var("ime", FortranType.Character(20)), Str("Anja"), L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("ime = \"Anja\";\n");
        _diagnostics.ShouldBeEmpty();
    }

    public static TheoryData<BaseType, BaseType, string> CastAssignments => new()
    {
        // real :: a; a = 2
        { BaseType.Real, BaseType.Integer, "a = static_cast<float>(2);\n" },
        // double precision :: a; a = 2
        { BaseType.DoublePrecision, BaseType.Integer, "a = static_cast<double>(2);\n" },
        // real :: a; a = 2.5d0
        { BaseType.Real, BaseType.DoublePrecision, "a = static_cast<float>(2.5e0);\n" },
        // double precision :: a; a = 2.5 (literal ostaje REAL(4), kao u gfortranu)
        { BaseType.DoublePrecision, BaseType.Real, "a = static_cast<double>(2.5f);\n" },
        // integer :: a; a = 2.5
        { BaseType.Integer, BaseType.Real, "a = static_cast<int>(2.5f);\n" },
        // integer :: a; a = 2.5d0
        { BaseType.Integer, BaseType.DoublePrecision, "a = static_cast<int>(2.5e0);\n" },
    };

    /// <summary>
    /// <code>
    /// real :: a
    /// a = 2
    /// double precision :: a
    /// a = 2
    /// real :: a
    /// a = 2.5d0
    /// double precision :: a
    /// a = 2.5
    /// integer :: a
    /// a = 2.5
    /// integer :: a
    /// a = 2.5d0
    /// </code>
    /// TypeConversions daje Cast ili LossyCast: <c>static_cast</c> u tip leve strane (ugovor #11).
    /// </summary>
    [Theory]
    [MemberData(nameof(CastAssignments))]
    public void EmitAssignment_DifferentNumericType_ShouldCastToTargetType(BaseType target, BaseType value, string expected)
    {
        // Arrange
        var stmt = new Assignment(Var("a", TypeOf(target)), LiteralOf(value), L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>
    /// integer :: n
    /// real :: x
    /// x = n * 2
    /// </code>
    /// Fortran prvo računa <c>n * 2</c> celobrojno, pa tek onda konvertuje: cast obuhvata ceo izraz.
    /// </summary>
    [Fact]
    public void EmitAssignment_CompositeValueOfDifferentType_ShouldCastWholeExpression()
    {
        // Arrange
        var product = Bin(BinaryOp.Mul, Var("n", FortranType.Integer), Int(2), FortranType.Integer);
        var stmt = new Assignment(Var("x", FortranType.Real), product, L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("x = static_cast<float>(n * 2);\n");
    }

    public static TheoryData<BaseType, BaseType, string> IntegerLogicalAssignments => new()
    {
        // logical :: a; a = 2
        { BaseType.Logical, BaseType.Integer, "a = 2;\n" },
        // integer :: a; a = .true.
        { BaseType.Integer, BaseType.Logical, "a = true;\n" },
    };

    /// <summary>
    /// <code>
    /// logical :: a
    /// a = 2
    /// integer :: a
    /// a = .true.
    /// </code>
    /// gfortranovo proširenje: TypeConversions daje Implicit, pa ide bez cast-a i bez upozorenja
    /// (odluka od 2026-12-02 #8).
    /// </summary>
    [Theory]
    [MemberData(nameof(IntegerLogicalAssignments))]
    public void EmitAssignment_IntegerLogical_ShouldAssignWithoutCast(BaseType target, BaseType value, string expected)
    {
        // Arrange
        var stmt = new Assignment(Var("a", TypeOf(target)), LiteralOf(value), L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe(expected);
        _diagnostics.ShouldBeEmpty();
    }

    public static TheoryData<BaseType, BaseType> InvalidAssignments => new()
    {
        { BaseType.Real, BaseType.Logical },
        { BaseType.DoublePrecision, BaseType.Logical },
        { BaseType.Integer, BaseType.Character },
        { BaseType.Real, BaseType.Character },
        { BaseType.Logical, BaseType.Real },
        { BaseType.Logical, BaseType.DoublePrecision },
        { BaseType.Logical, BaseType.Character },
        { BaseType.Character, BaseType.Integer },
        { BaseType.Character, BaseType.Logical },
        { BaseType.Character, BaseType.Real },
    };

    /// <summary>
    /// <code>
    /// real :: a
    /// a = .true.
    /// integer :: a
    /// a = 'x'
    /// character(len=5) :: a
    /// a = 2
    /// ...
    /// </code>
    /// gfortran ove parove odbija, pa ih odbija SemanticAnalyzer (F2C2006). Ako ipak stignu do CodeGen-a,
    /// to je bug u alatu: izuzetak, a ne tiho pogrešan C++ (odluka od 2026-12-02 #6).
    /// </summary>
    [Theory]
    [MemberData(nameof(InvalidAssignments))]
    public void EmitAssignment_IncompatibleType_ShouldThrow(BaseType target, BaseType value)
    {
        // Arrange
        var stmt = new Assignment(Var("a", TypeOf(target)), LiteralOf(value), L(2));

        // Act
        var act = () => Emit(stmt);

        // Assert
        act.ShouldThrow<NotSupportedException>();
    }

    /// <summary>
    /// <code>
    /// integer :: a(10)
    /// a(1) = 2
    /// </code>
    /// </summary>
    [Fact]
    public void EmitAssignment_ArrayElementTarget_ShouldAssignElement()
    {
        // Arrange
        var stmt = new Assignment(Element("a", FortranType.Integer), Int(2), L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("a(1) = 2;\n");
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// real :: a(10)
    /// a(1) = 2
    /// </code>
    /// Konverzija ide u tip elementa (ugovor #11).
    /// </summary>
    [Fact]
    public void EmitAssignment_ArrayElementOfDifferentType_ShouldCastToElementType()
    {
        // Arrange
        var stmt = new Assignment(Element("a", FortranType.Real), Int(2), L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("a(1) = static_cast<float>(2);\n");
    }

    // ---------------------------------------------------------------------
    // Operacije nad celim nizom (odluka „Nizovi u CodeGen-u” #3)
    // ---------------------------------------------------------------------

    private static FortranType IntegerArray => FortranType.Integer.WithDims(
        new ArrayDim(new IntLiteral(1, "1", L(1)), new IntLiteral(10, "10", L(1))));

    /// <summary>Ime celog niza <c>integer :: v(10)</c>.</summary>
    private NameExpr ArrayVar(string name) => Var(name, IntegerArray);

    /// <summary>
    /// <code>
    /// integer :: v(10), w(10)
    /// v = 0
    /// v = w
    /// </code>
    /// <c>v = w</c> bi u C++-u kopirao i granice od <c>w</c>, pa se ne piše ništa.
    /// </summary>
    [Theory]
    [InlineData("scalar")]
    [InlineData("array")]
    public void EmitAssignment_WholeArrayTarget_ShouldReportCodeGenUnsupported(string value)
    {
        // Arrange
        var stmt = new Assignment(ArrayVar("v"), value == "scalar" ? Int(0) : ArrayVar("w"), L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        ShouldReportSingleCodeGenUnsupported(stmt.Span);
        cpp.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer :: v(10)
    /// v = [1, 2, 3]
    /// </code>
    /// Konstruktor se prevodi samo kao inicijalizator u deklaraciji; ovo je dodela celom nizu.
    /// </summary>
    [Fact]
    public void EmitAssignment_ArrayConstructorIntoArray_ShouldReportCodeGenUnsupported()
    {
        // Arrange
        var constructor = new ArrayConstructor([Int(1), Int(2), Int(3)], L(2));
        _builder.SetType(constructor, IntegerArray);
        var stmt = new Assignment(ArrayVar("v"), constructor, L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        ShouldReportSingleCodeGenUnsupported(stmt.Span);
        cpp.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer :: v(10)
    /// print *, v + 1
    /// print *, -v
    /// print *, mod(v, 2)
    /// </code>
    /// </summary>
    [Theory]
    [InlineData("binary")]
    [InlineData("unary")]
    [InlineData("intrinsic")]
    public void EmitPrint_ArrayAsOperand_ShouldReportCodeGenUnsupported(string kind)
    {
        // Arrange
        var v = ArrayVar("v");
        Expr item = kind switch
        {
            "binary" => Bin(BinaryOp.Add, v, Int(1), IntegerArray),
            "unary" => new UnaryExpr(UnaryOp.Minus, v, L(2)),
            "intrinsic" => new NameOrCall("mod", [v, Int(2)], L(2)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        _builder.SetType(item, IntegerArray);
        if (item is NameOrCall call)
            _builder.SetKind(call, NameOrCallKind.IntrinsicCall);

        // Act
        var cpp = Emit(new PrintStmt([item], L(2)));

        // Assert
        ShouldReportSingleCodeGenUnsupported(v.Span);
        cpp.ShouldContain("/* unsupported */");
    }

    // ---------------------------------------------------------------------
    // Dijagnostike dodele (odluka od 2026-12-02 #7)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// integer :: a
    /// a = 2.5
    /// integer :: a
    /// a = 2.5d0
    /// </code>
    /// Odsecanje decimala menja vrednost: F2C4001 Warning, na mestu naredbe. Upozorenje ne blokira
    /// generisanje, pa se dodela i dalje piše.
    /// </summary>
    [Theory]
    [InlineData(BaseType.Real)]
    [InlineData(BaseType.DoublePrecision)]
    public void EmitAssignment_RealIntoInteger_ShouldWarnLossyConversion(BaseType value)
    {
        // Arrange
        var stmt = new Assignment(Var("a", FortranType.Integer), LiteralOf(value), L(7));

        // Act
        var cpp = Emit(stmt);

        // Assert
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.LossyConversion);
        diagnostic.Severity.ShouldBe(Severity.Warning);
        diagnostic.Span.ShouldBe(L(7));
        cpp.ShouldNotBeEmpty();
    }

    public static TheoryData<BaseType, BaseType> NonTruncatingAssignments => new()
    {
        { BaseType.Real, BaseType.Integer },
        { BaseType.DoublePrecision, BaseType.Integer },
        { BaseType.DoublePrecision, BaseType.Real },
        // double → real gubi samo preciznost (odluka #7)
        { BaseType.Real, BaseType.DoublePrecision },
        { BaseType.Integer, BaseType.Integer },
    };

    /// <summary>
    /// <code>
    /// real :: a
    /// a = 2
    /// double precision :: a
    /// a = 2
    /// double precision :: a
    /// a = 2.5
    /// real :: a
    /// a = 2.5d0
    /// integer :: a
    /// a = 2
    /// </code>
    /// </summary>
    [Theory]
    [MemberData(nameof(NonTruncatingAssignments))]
    public void EmitAssignment_NonTruncatingConversion_ShouldNotWarn(BaseType target, BaseType value)
    {
        // Arrange
        var stmt = new Assignment(Var("a", TypeOf(target)), LiteralOf(value), L(2));

        // Act
        Emit(stmt);

        // Assert
        _diagnostics.ShouldBeEmpty();
    }

    // ---------------------------------------------------------------------
    // Naredbe van opsega #14 (F2C4002, odluke za CodeGen 2026-12-01 #1 i #2)
    // ---------------------------------------------------------------------

    /// <summary>Naredbe koje StmtEmitter prevodi posle issue-a #14, #15 i #17. Ostale moraju da daju F2C4002.</summary>
    private static readonly Type[] SupportedStatements =
    [
        typeof(PrintStmt), typeof(ReadStmt), typeof(Assignment),
        typeof(IfStmt), typeof(DoLoop), typeof(DoWhile), typeof(DoInfinite),
        typeof(ExitStmt), typeof(CycleStmt), typeof(ContinueStmt),
        typeof(CallStmt), typeof(ReturnStmt), typeof(StopStmt),
    ];

    /// <summary>Svaki konkretan Stmt record koji StmtEmitter još ne prevodi, otkriven preko reflection-a.</summary>
    public static TheoryData<Type> UnsupportedStatementTypes()
    {
        var data = new TheoryData<Type>();
        foreach (var type in ConcreteStatementTypes().Except(SupportedStatements))
            data.Add(type);
        return data;
    }

    private static IEnumerable<Type> ConcreteStatementTypes() =>
        typeof(Stmt).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(Stmt)) && !t.IsAbstract)
            .OrderBy(t => t.Name, StringComparer.Ordinal);

    /// <summary>
    /// Reflection test iz issue-a #14 (ugovor #15: <c>switch</c> ne proverava potpunost). Za svaki
    /// konkretan Stmt koji nije u <see cref="SupportedStatements"/> (UnsupportedStmt
    /// i svaki novi record koji se doda u AST) emiter mora da prijavi F2C4002 Unsupported na mestu
    /// naredbe, a ne da je tiho preskoči. Čvor se pravi bez konstruktora: emiter za nepodržanu naredbu
    /// sme da pročita samo tip i Span.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnsupportedStatementTypes))]
    public void Emit_StatementOutsideIssueScope_ShouldReportCodeGenUnsupported(Type statementType)
    {
        // Arrange
        var stmt = (Stmt)RuntimeHelpers.GetUninitializedObject(statementType);
        typeof(Node).GetProperty(nameof(Node.Span))!.SetValue(stmt, L(5));

        // Act
        Emit(stmt);

        // Assert
        ShouldReportSingleCodeGenUnsupported(L(5));
    }

    /// <summary>
    /// Čuva reflection test od toga da prođe naprazno: ako bi ConcreteStatementTypes vratio samo
    /// podržane naredbe (npr. pogrešan assembly), Theory iznad ne bi imao nijedan slučaj.
    /// </summary>
    [Fact]
    public void ConcreteStatementTypes_ShouldIncludeSupportedAndOutOfScopeStatements()
    {
        // Arrange
        var all = ConcreteStatementTypes().ToList();

        // Act
        var outOfScope = all.Except(SupportedStatements).ToList();

        // Assert
        SupportedStatements.ShouldBeSubsetOf(all);
        outOfScope.ShouldContain(typeof(UnsupportedStmt));
    }

    /// <summary>
    /// <code>
    /// goto 10
    /// common /c/ x
    /// print *, 2
    /// </code>
    /// Jedan prolaz prijavljuje sve nepodržane naredbe, a emitovanje se nastavlja posle njih
    /// (odluke za CodeGen 2026-12-01 #2).
    /// </summary>
    [Fact]
    public void Emit_SeveralUnsupportedStatements_ShouldReportEachAndContinue()
    {
        // Arrange
        var first = new UnsupportedStmt("goto", "goto 10", L(3));
        var second = new UnsupportedStmt("common", "common /c/ x", L(4));
        var print = new PrintStmt([Int(2)], L(5));

        // Act
        var cpp = Emit(first, second, print);

        // Assert
        _diagnostics.Select(d => (d.Code, d.Severity, d.Span)).ShouldBe(
        [
            (DiagnosticCodes.CodeGenUnsupportedNode, Severity.Unsupported, L(3)),
            (DiagnosticCodes.CodeGenUnsupportedNode, Severity.Unsupported, L(4)),
        ]);
        cpp.ShouldContain("Print() << 2;");
    }

    // ---------------------------------------------------------------------
    // Format
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// a = 1
    /// print *, a
    /// </code>
    /// unutar <c>int main()</c>. Uvlačenje je posao CppWriter-a; emiter piše jednu naredbu po liniji.
    /// </summary>
    [Fact]
    public void Emit_InsideOpenBlock_ShouldWriteOneIndentedLinePerStatement()
    {
        // Arrange
        var assignment = new Assignment(Var("a", FortranType.Integer), Int(1), L(2));
        var print = new PrintStmt([Var("a", FortranType.Integer)], L(3));
        _writer.OpenBlock("int main()");

        // Act
        var cpp = Emit(assignment, print);

        // Assert
        cpp.ShouldBe("int main()\n{\n\ta = 1;\n\tPrint() << a;\n");
    }
}
