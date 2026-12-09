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
    // PRINT logičkih izraza i poređenja (#15)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// print *, a .and. b
    /// print *, x > 3
    /// </code>
    /// U C++-u su <c>&amp;&amp;</c>, <c>||</c>, <c>==</c>, <c>!=</c> i poređenja slabiji od <c>&lt;&lt;</c>, pa bi
    /// <c>Print() &lt;&lt; a &amp;&amp; b</c> značio <c>(Print() &lt;&lt; a) &amp;&amp; b</c>. Stavka mora da ostane
    /// jedna vrednost, u zagradama.
    /// </summary>
    [Theory]
    [InlineData(BinaryOp.And, BaseType.Logical, "a && b")]
    [InlineData(BinaryOp.Or, BaseType.Logical, "a || b")]
    [InlineData(BinaryOp.Eqv, BaseType.Logical, "a == b")]
    [InlineData(BinaryOp.Neqv, BaseType.Logical, "a != b")]
    [InlineData(BinaryOp.Eq, BaseType.Integer, "a == b")]
    [InlineData(BinaryOp.Ne, BaseType.Integer, "a != b")]
    [InlineData(BinaryOp.Lt, BaseType.Integer, "a < b")]
    [InlineData(BinaryOp.Le, BaseType.Integer, "a <= b")]
    [InlineData(BinaryOp.Gt, BaseType.Integer, "a > b")]
    [InlineData(BinaryOp.Ge, BaseType.Integer, "a >= b")]
    public void EmitPrint_LogicalOrComparisonItem_ShouldParenthesizeItem(BinaryOp op, BaseType operands, string expected)
    {
        // Arrange
        var item = Bin(op, Var("a", TypeOf(operands)), Var("b", TypeOf(operands)), FortranType.Logical);
        var stmt = new PrintStmt([item], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe($"Print() << ({expected});\n");
    }

    // ---------------------------------------------------------------------
    // IF / ELSE IF / ELSE (#15)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// if (x > 10) print *, x
    /// </code>
    /// Jednolinijski IF je IfStmt sa jednom granom; blok otvara CppWriter (odluka od 2026-12-01).
    /// </summary>
    [Fact]
    public void EmitIf_SingleBranch_ShouldEmitIfBlock()
    {
        // Arrange
        var condition = Bin(BinaryOp.Gt, Var("x", FortranType.Integer), Int(10), FortranType.Logical);
        var stmt = new IfStmt([new IfBranch(condition, [new PrintStmt([Var("x", FortranType.Integer)], L(2))], L(2))],
            null, L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("if (x > 10)\n{\n\tPrint() << x;\n}\n");
    }

    /// <summary>
    /// <code>
    /// if (x > 10) then
    ///     print *, 1
    /// else if (x > 3) then
    ///     print *, 2
    /// else
    ///     print *, 3
    /// end if
    /// </code>
    /// Grane idu redom kao u izvoru, kao jedan lanac <c>if / else if / else</c>.
    /// </summary>
    [Fact]
    public void EmitIf_ElseIfAndElse_ShouldEmitChainInSourceOrder()
    {
        // Arrange
        var x = FortranType.Integer;
        var stmt = new IfStmt(
            [
                new IfBranch(Bin(BinaryOp.Gt, Var("x", x), Int(10), FortranType.Logical),
                    [new PrintStmt([Int(1)], L(3))], L(2)),
                new IfBranch(Bin(BinaryOp.Gt, Var("x", x), Int(3), FortranType.Logical),
                    [new PrintStmt([Int(2)], L(5))], L(4)),
            ],
            [new PrintStmt([Int(3)], L(7))],
            L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe(
            "if (x > 10)\n{\n\tPrint() << 1;\n}\n" +
            "else if (x > 3)\n{\n\tPrint() << 2;\n}\n" +
            "else\n{\n\tPrint() << 3;\n}\n");
    }

    /// <summary>
    /// <code>
    /// if (ok) then
    ///     print *, 1
    /// else
    ///     print *, 2
    /// end if
    /// </code>
    /// ELSE bez ELSE IF; uslov je logička promenljiva.
    /// </summary>
    [Fact]
    public void EmitIf_ElseWithoutElseIf_ShouldEmitIfAndElse()
    {
        // Arrange
        var stmt = new IfStmt(
            [new IfBranch(Var("ok", FortranType.Logical), [new PrintStmt([Int(1)], L(3))], L(2))],
            [new PrintStmt([Int(2)], L(5))],
            L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("if (ok)\n{\n\tPrint() << 1;\n}\nelse\n{\n\tPrint() << 2;\n}\n");
    }

    /// <summary>
    /// <code>
    /// if (ok) then
    /// end if
    /// </code>
    /// Prazno telo je ispravan Fortran i daje prazan blok.
    /// </summary>
    [Fact]
    public void EmitIf_EmptyBody_ShouldEmitEmptyBlock()
    {
        // Arrange
        var stmt = new IfStmt([new IfBranch(Var("ok", FortranType.Logical), [], L(2))], null, L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("if (ok)\n{\n}\n");
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// if (p) then
    ///     if (q) then
    ///         a = 1
    ///     end if
    ///     a = 2
    /// end if
    /// </code>
    /// Ugnježdeni blok je uvučen za još jedan nivo, a naredba posle njega se vraća na nivo spoljnog tela.
    /// </summary>
    [Fact]
    public void EmitIf_NestedIf_ShouldIndentInnerBlock()
    {
        // Arrange
        var a = FortranType.Integer;
        var inner = new IfStmt(
            [new IfBranch(Var("q", FortranType.Logical), [new Assignment(Var("a", a), Int(1), L(4))], L(3))],
            null, L(3));
        var outer = new IfStmt(
            [new IfBranch(Var("p", FortranType.Logical), [inner, new Assignment(Var("a", a), Int(2), L(6))], L(2))],
            null, L(2));

        // Act
        var cpp = Emit(outer);

        // Assert
        cpp.ShouldBe("if (p)\n{\n\tif (q)\n\t{\n\t\ta = 1;\n\t}\n\ta = 2;\n}\n");
    }

    /// <summary>
    /// <code>
    /// if (ok) then
    ///     goto 10
    /// end if
    /// print *, 1
    /// </code>
    /// Nepodržana naredba u telu se prijavljuje na svom mestu, a blok se ipak zatvara i emitovanje
    /// se nastavlja (odluka od 2026-12-02 #2).
    /// </summary>
    [Fact]
    public void EmitIf_UnsupportedStatementInBody_ShouldReportItAndCloseBlock()
    {
        // Arrange
        var stmt = new IfStmt([new IfBranch(Var("ok", FortranType.Logical), [new UnsupportedStmt("goto", "goto 10", L(3))], L(2))],
            null, L(2));
        var print = new PrintStmt([Int(1)], L(5));

        // Act
        var cpp = Emit(stmt, print);

        // Assert
        ShouldReportSingleCodeGenUnsupported(L(3));
        cpp.ShouldStartWith("if (ok)\n{\n");
        cpp.ShouldEndWith("}\nPrint() << 1;\n");
    }

    // ---------------------------------------------------------------------
    // DO WHILE i DO bez kontrole (#15)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// do while (n /= 1)
    ///     n = n / 2
    /// end do
    /// </code>
    /// </summary>
    [Fact]
    public void EmitDoWhile_Condition_ShouldEmitWhileLoop()
    {
        // Arrange
        var n = FortranType.Integer;
        var stmt = new DoWhile(null, Bin(BinaryOp.Ne, Var("n", n), Int(1), FortranType.Logical),
            [new Assignment(Var("n", n), Bin(BinaryOp.Div, Var("n", n), Int(2), n), L(3))], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("while (n != 1)\n{\n\tn = n / 2;\n}\n");
    }

    /// <summary>
    /// <code>
    /// do while (ok)
    /// end do
    /// </code>
    /// </summary>
    [Fact]
    public void EmitDoWhile_EmptyBody_ShouldEmitEmptyBlock()
    {
        // Arrange
        var stmt = new DoWhile(null, Var("ok", FortranType.Logical), [], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("while (ok)\n{\n}\n");
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// do
    ///     print *, 1
    ///     exit
    /// end do
    /// </code>
    /// <c>DO</c> bez kontrole je poseban čvor DoInfinite (ugovor #13) i prevodi se u <c>while (true)</c>.
    /// </summary>
    [Fact]
    public void EmitDoInfinite_WithExit_ShouldEmitWhileTrueWithBreak()
    {
        // Arrange
        var stmt = new DoInfinite(null, [new PrintStmt([Int(1)], L(3)), new ExitStmt(null, L(4))], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("while (true)\n{\n\tPrint() << 1;\n\tbreak;\n}\n");
    }

    // ---------------------------------------------------------------------
    // EXIT, CYCLE, CONTINUE (#15)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// do while (ok)
    ///     cycle
    /// end do
    /// </code>
    /// </summary>
    [Fact]
    public void EmitCycle_InsideDoWhile_ShouldEmitContinue()
    {
        // Arrange
        var stmt = new DoWhile(null, Var("ok", FortranType.Logical), [new CycleStmt(null, L(3))], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("while (ok)\n{\n\tcontinue;\n}\n");
    }

    /// <summary>
    /// <code>
    /// do while (ok)
    ///     exit
    /// end do
    /// </code>
    /// </summary>
    [Fact]
    public void EmitExit_InsideDoWhile_ShouldEmitBreak()
    {
        // Arrange
        var stmt = new DoWhile(null, Var("ok", FortranType.Logical), [new ExitStmt(null, L(3))], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("while (ok)\n{\n\tbreak;\n}\n");
    }

    /// <summary>
    /// <code>
    /// do while (ok)
    ///     continue
    ///     print *, 1
    /// end do
    /// </code>
    /// Fortran CONTINUE ne radi ništa. Ne sme da postane C++ <c>continue</c>, koji bi preskočio ostatak tela.
    /// </summary>
    [Fact]
    public void EmitContinue_InsideLoop_ShouldNotSkipRestOfBody()
    {
        // Arrange
        var stmt = new DoWhile(null, Var("ok", FortranType.Logical),
            [new ContinueStmt(L(3)), new PrintStmt([Int(1)], L(4))], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotContain("continue");
        cpp.ShouldContain("Print() << 1;");
    }

    // ---------------------------------------------------------------------
    // DO (#15). Ponašanje (broj prolaza, negativan korak, prazna petlja, vrednost posle petlje)
    // proveravaju E2E testovi. Oblik for-a propisuje odluka „Čitljiviji generisani kod” #2:
    // privremene promenljive _stop i _step samo kad su potrebne.
    // ---------------------------------------------------------------------

    /// <summary>DO petlja vezana za promenljivu petlje, kao što radi SemanticAnalyzer.</summary>
    private DoLoop Loop(string variable, Expr start, Expr end, Expr? step, params Stmt[] body)
    {
        Var(variable, FortranType.Integer);
        var loop = new DoLoop(null, variable, start, end, step, [.. body], L(2));
        _builder.Bind(loop, _program.Lookup(variable)!);
        return loop;
    }

    private Expr Neg(long value) => Un(UnaryOp.Minus, Int(value));

    private Expr Un(UnaryOp op, Expr operand)
    {
        var e = new UnaryExpr(op, operand, L(2));
        _builder.SetType(e, FortranType.Integer);
        return e;
    }

    /// <summary>
    /// <code>
    /// do i = 1, 10
    /// do i = 10, 1, -3
    /// do i = 5, 1
    /// do i = 1, 5, -1
    /// do i = -2, 2
    /// </code>
    /// sa telom <c>print *, i</c>. Sve su podržane petlje, pa nema dijagnostika, a telo je napisano tačno jednom.
    /// </summary>
    [Theory]
    [InlineData(1L, 10L, null)]
    [InlineData(10L, 1L, -3L)]
    [InlineData(5L, 1L, null)]
    [InlineData(1L, 5L, -1L)]
    [InlineData(-2L, 2L, null)]
    public void EmitDoLoop_SupportedBounds_ShouldEmitBodyOnceWithoutDiagnostics(long start, long end, long? step)
    {
        // Arrange
        Expr Lit(long v) => v < 0 ? Neg(-v) : Int(v);
        var loop = Loop("i", Lit(start), Lit(end), step is { } s ? Lit(s) : null,
            new PrintStmt([Var("i", FortranType.Integer)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.Split("Print() << i;").Length.ShouldBe(2);
    }

    /// <summary>
    /// <code>
    /// do i = 1, 3
    /// end do
    /// print *, 1
    /// </code>
    /// Prazno telo: nema dijagnostika, a naredba posle petlje je na nivou petlje (blok je zatvoren).
    /// </summary>
    [Fact]
    public void EmitDoLoop_EmptyBody_ShouldCloseBlockBeforeNextStatement()
    {
        // Arrange
        var loop = Loop("i", Int(1), Int(3), null);
        var print = new PrintStmt([Int(1)], L(4));

        // Act
        var cpp = Emit(loop, print);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldEndWith("}\nPrint() << 1;\n");
    }

    /// <summary>
    /// <code>
    /// do i = 1, 10
    ///     exit
    /// end do
    /// </code>
    /// EXIT u DO petlji je <c>break</c>.
    /// </summary>
    [Fact]
    public void EmitDoLoop_ExitInBody_ShouldEmitBreak()
    {
        // Arrange
        var loop = Loop("i", Int(1), Int(10), null, new ExitStmt(null, L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldContain("break;");
    }

    /// <summary>
    /// <code>
    /// do i = 1, 3
    ///     goto 10
    /// end do
    /// </code>
    /// Nepodržana naredba u telu petlje se prijavljuje na svom mestu (odluka od 2026-12-02 #1).
    /// </summary>
    [Fact]
    public void EmitDoLoop_UnsupportedStatementInBody_ShouldReportIt()
    {
        // Arrange
        var loop = Loop("i", Int(1), Int(3), null, new UnsupportedStmt("goto", "goto 10", L(3)));

        // Act
        Emit(loop);

        // Assert
        ShouldReportSingleCodeGenUnsupported(L(3));
    }

    /// <summary>
    /// <code>
    /// real :: x
    /// do x = 2.5, 2.5, 2.5
    ///     print *, 1
    /// end do
    /// </code>
    /// i isto sa <c>double precision :: x</c>. Promenljiva petlje koja nije INTEGER se podržava preko broja
    /// prolaza (#51, odluka od 2026-12-09), pa CodeGen ne prijavljuje dijagnostike.
    /// </summary>
    [Theory]
    [InlineData(BaseType.Real)]
    [InlineData(BaseType.DoublePrecision)]
    public void EmitDoLoop_NonIntegerVariable_ShouldNotReportDiagnostics(BaseType variableType)
    {
        // Arrange
        var type = TypeOf(variableType);
        Var("x", type);
        var loop = new DoLoop(null, "x", LiteralOf(variableType), LiteralOf(variableType), LiteralOf(variableType),
            [new PrintStmt([Int(1)], L(3))], L(2));
        _builder.Bind(loop, _program.Lookup("x")!);

        // Act
        Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
    }

    // DO petlja sa REAL ili DOUBLE PRECISION promenljivom (#51)

    private DoLoop RealLoop(FortranType type, Expr start, Expr end, Expr? step, params Stmt[] body)
    {
        Var("x", type);
        var loop = new DoLoop(null, "x", start, end, step, [.. body], L(2));
        _builder.Bind(loop, _program.Lookup("x")!);
        return loop;
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, 1.0, 0.1
    /// </code>
    /// i isto sa <c>double precision</c>. Broj prolaza računa <c>f2c::tripCount</c> u tipu promenljive.
    /// </summary>
    [Theory]
    [InlineData(BaseType.Real, "float")]
    [InlineData(BaseType.DoublePrecision, "double")]
    public void EmitDoLoop_RealVariable_ShouldCountTripsInVariableType(BaseType variableType, string cppType)
    {
        // Arrange
        var loop = RealLoop(TypeOf(variableType), LiteralOf(variableType), LiteralOf(variableType),
            LiteralOf(variableType), new PrintStmt([Int(1)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldContain($"f2c::tripCount<{cppType}>(x, ");
        cpp.ShouldContain("_n > 0");
        cpp.ShouldContain("_n--, x += ");
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, 1.0, 0.1
    /// </code>
    /// Uslov <c>x &lt;= kraj</c> gomila grešku zaokruživanja i daje drugačiji broj prolaza od gfortrana.
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariable_ShouldNotCompareVariableWithEnd()
    {
        // Arrange
        var loop = RealLoop(FortranType.Real, Real("0.0"), Real("1.0"), Real("0.1"), new PrintStmt([Int(1)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldNotContain("x <=");
        cpp.ShouldNotContain("x >=");
        cpp.ShouldNotContain("_stop");
        cpp.ShouldNotContain("_step");
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, 1.0, 0.1
    ///     cycle
    /// end do
    /// </code>
    /// Brojač i promenljiva se pomeraju u for-increment-u, pa ih <c>continue</c> ne preskače.
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariableWithCycle_ShouldAdvanceInForIncrement()
    {
        // Arrange
        var loop = RealLoop(FortranType.Real, Real("0.0"), Real("1.0"), Real("0.1"), new CycleStmt(null, L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldContain("continue;");
        cpp.ShouldContain("; _n--, x += ");
        var body = cpp[(cpp.IndexOf("continue;", StringComparison.Ordinal))..];
        body.ShouldNotContain("x +=");
        body.ShouldNotContain("_n--");
    }

    /// <summary>
    /// <code>
    /// real :: x
    /// do x = 1, 3, 1.5d0    ! integer start, double korak
    /// </code>
    /// Granice drugog tipa se pretvaraju u tip promenljive kao u dodeli: <c>Cast</c> (integer u real,
    /// real u double) je <c>static_cast</c> bez F2C4001.
    /// </summary>
    [Theory]
    [InlineData(BaseType.Integer, BaseType.Real, "static_cast<float>(")]
    [InlineData(BaseType.DoublePrecision, BaseType.Real, "static_cast<float>(")]
    [InlineData(BaseType.Integer, BaseType.DoublePrecision, "static_cast<double>(")]
    public void EmitDoLoop_RealVariableIntegerBounds_ShouldConvertToVariableType(
        BaseType boundType, BaseType variableType, string expectedCast)
    {
        // Arrange
        var loop = RealLoop(TypeOf(variableType), LiteralOf(boundType), LiteralOf(boundType),
            LiteralOf(boundType), new PrintStmt([Int(1)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldContain(expectedCast);
        _diagnostics.Where(d => d.Code == DiagnosticCodes.LossyConversion).ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, 1.0, s
    ///     s = 1.0
    /// end do
    /// </code>
    /// Telo menja korak, pa se on računa jednom u <c>_step</c>, u bloku oko petlje.
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariableStepModifiedInBody_ShouldUseStepTemporary()
    {
        // Arrange
        var assign = new Assignment(Var("s", FortranType.Real), Real("1.0"), L(3));
        var loop = RealLoop(FortranType.Real, Real("0.0"), Real("1.0"), Var("s", FortranType.Real), assign);

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldContain("float _step = s;");
        cpp.ShouldContain("f2c::tripCount<float>(x, 1.0f, _step)");
        cpp.ShouldContain("x += _step");
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, b, 0.1
    ///     b = 0.0
    /// end do
    /// </code>
    /// Kraj se čita jednom, u <c>tripCount</c> pre prvog prolaza, pa izmena u telu ne utiče na njega:
    /// ide direktno, bez <c>_stop</c> i bez bloka.
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariableEndModifiedInBody_ShouldPassEndDirectly()
    {
        // Arrange
        var assign = new Assignment(Var("b", FortranType.Real), Real("0.0"), L(3));
        var loop = RealLoop(FortranType.Real, Real("0.0"), Var("b", FortranType.Real), Real("0.1"), assign);

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldContain("f2c::tripCount<float>(x, b, 0.1f)");
        cpp.ShouldNotContain("_stop");
        cpp.ShouldNotContain("_step");
        cpp.TrimStart().ShouldStartWith("x = 0.0f;");
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, f(2.0), 0.1
    /// </code>
    /// Poziv funkcije koja ne čita <c>x</c> u kraju takođe ide direktno u <c>tripCount</c>.
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariableEndIsFunctionCall_ShouldPassEndDirectly()
    {
        // Arrange
        var call = new NameOrCall("f", [Real("2.0")], L(2));
        var function = _builder.DeclareUnit(new Function("f", ["y"], null, "r", [], [], [], L(1)));
        _builder.DeclareVariable(function, "y", FortranType.Real, VariableKind.Dummy);
        _builder.Bind(call, function).SetKind(call, NameOrCallKind.FunctionCall).SetType(call, FortranType.Real);
        var loop = RealLoop(FortranType.Real, Real("0.0"), call, Real("0.1"), new PrintStmt([Int(1)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldContain("f2c::tripCount<float>(x, f(");
        cpp.ShouldNotContain("_step");
        cpp.ShouldNotContain("_stop");
    }

    /// <summary>
    /// <code>
    /// do x = 1.0, x + 5.0
    /// </code>
    /// Kraj čita promenljivu petlje: računa se sa starom vrednošću, pre <c>x = start</c>.
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariableBoundReadsLoopVariable_ShouldComputeBeforeSettingVariable()
    {
        // Arrange
        var end = Bin(BinaryOp.Add, Var("x", FortranType.Real), Real("5.0"), FortranType.Real);
        var loop = RealLoop(FortranType.Real, Real("1.0"), end, null, new PrintStmt([Int(1)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        var stopAt = cpp.IndexOf("float _stop = x + 5.0f;", StringComparison.Ordinal);
        var startAt = cpp.IndexOf("x = 1.0f;", StringComparison.Ordinal);
        stopAt.ShouldBeGreaterThanOrEqualTo(0);
        startAt.ShouldBeGreaterThan(stopAt);
        cpp.ShouldContain("f2c::tripCount<float>(x, _stop, 1)");
    }

    /// <summary>
    /// <code>
    /// do i = 1, 10
    ///     print *, i
    /// end do
    /// </code>
    /// Literali za granice: običan for, bez bloka oko petlje i bez privremenih promenljivih
    /// (odluke, Čitljiviji generisani kod #2).
    /// </summary>
    [Fact]
    public void EmitDoLoop_LiteralBounds_ShouldEmitPlainForWithoutTemporaries()
    {
        // Arrange
        var loop = Loop("i", Int(1), Int(10), null, new PrintStmt([Var("i", FortranType.Integer)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldBe("for (i = 1; i <= 10; i++)\n{\n\tPrint() << i;\n}\n");
    }

    /// <summary>
    /// <code>
    /// do i = 1, 10[, korak]
    /// </code>
    /// Korak koji je celobrojni literal ima poznat znak: uslov je <c>&lt;=</c> ili <c>&gt;=</c>, bez provere
    /// u toku rada, a pomeraj je <c>i++</c>, <c>i--</c>, <c>i += k</c> ili <c>i -= k</c>.
    /// </summary>
    [Theory]
    [InlineData(null, "for (i = 1; i <= 10; i++)")]
    [InlineData(1L, "for (i = 1; i <= 10; i++)")]
    [InlineData(2L, "for (i = 1; i <= 10; i += 2)")]
    [InlineData(-1L, "for (i = 1; i >= 10; i--)")]
    [InlineData(-3L, "for (i = 1; i >= 10; i -= 3)")]
    public void EmitDoLoop_LiteralStep_ShouldUseKnownSignWithoutTemporaries(long? step, string expectedHeader)
    {
        // Arrange
        Expr? stepExpr = step switch
        {
            null => null,
            < 0 => Neg(-step.Value),
            _ => Int(step.Value),
        };
        var loop = Loop("i", Int(1), Int(10), stepExpr);

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith(expectedHeader + "\n");
        cpp.ShouldNotContain("_step");
        cpp.ShouldNotContain("_stop");
    }

    /// <summary>
    /// <code>
    /// integer, parameter :: m = 3
    /// do i = 1, 10, m
    /// </code>
    /// Imenovana konstanta kao korak ima poznat znak, a u pomeraju ostaje njeno ime.
    /// </summary>
    [Fact]
    public void EmitDoLoop_ParameterStep_ShouldUseKnownSignAndKeepName()
    {
        // Arrange
        var m = Var("m", FortranType.Integer);
        _builder.SetConstant(m, 3L);
        var loop = Loop("i", Int(1), Int(10), m);

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("for (i = 1; i <= 10; i += m)\n");
    }

    /// <summary>
    /// <code>
    /// do i = 1, n
    ///     print *, i
    /// end do
    /// </code>
    /// Kraj je promenljiva koju telo ne menja, pa ide direktno u uslov.
    /// </summary>
    [Fact]
    public void EmitDoLoop_EndVariableNotModified_ShouldGoDirectlyIntoCondition()
    {
        // Arrange
        var loop = Loop("i", Int(1), Var("n", FortranType.Integer), null,
            new PrintStmt([Var("i", FortranType.Integer)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("for (i = 1; i <= n; i++)\n");
        cpp.ShouldNotContain("_stop");
    }

    /// <summary>
    /// <code>
    /// do i = 1, n
    ///     n = 0                 ! ili: read *, n / if (...) n = 0 / a(1) kao kraj / do n = 1, 2
    /// end do
    /// </code>
    /// Kad telo može da promeni kraj, on se računa jednom, u <c>_stop</c>, pa broj prolaza ostaje isti
    /// (Kontrola toka #1). Promenljiva petlje se postavlja pre for-a, a <c>_stop</c> se deklariše u
    /// for-init, pa blok oko petlje nije potreban.
    /// </summary>
    [Theory]
    [InlineData("assignment")]
    [InlineData("read")]
    [InlineData("nested-if")]
    [InlineData("nested-loop-variable")]
    public void EmitDoLoop_EndModifiedInBody_ShouldUseStopTemporary(string modification)
    {
        // Arrange
        Stmt body = modification switch
        {
            "assignment" => new Assignment(Var("n", FortranType.Integer), Int(0), L(3)),
            "read" => new ReadStmt([Var("n", FortranType.Integer)], L(3)),
            "nested-if" => new IfStmt(
                [new IfBranch(Bool(true), [new Assignment(Var("n", FortranType.Integer), Int(0), L(4))], L(3))],
                null, L(3)),
            "nested-loop-variable" => Loop("n", Int(1), Int(2), null),
            _ => throw new ArgumentOutOfRangeException(nameof(modification)),
        };
        var loop = Loop("i", Int(1), Var("n", FortranType.Integer), null, body);

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("i = 1;\nfor (int _stop = n; i <= _stop; i++)\n{\n");
        cpp.ShouldEndWith("\n}\n");
        cpp.ShouldNotStartWith("{");
    }

    /// <summary>
    /// <code>
    /// do i = 1, a(1)
    /// </code>
    /// Element niza (i poziv funkcije) u kraju se uvek računa u <c>_stop</c>.
    /// </summary>
    [Fact]
    public void EmitDoLoop_EndWithArrayElement_ShouldUseStopTemporary()
    {
        // Arrange
        var loop = Loop("i", Int(1), Element("a", FortranType.Integer), null);

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldStartWith("i = 1;\nfor (int _stop = a(1); i <= _stop; i++)");
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// do i = 6, 1, k
    ///     print *, i
    /// end do
    /// </code>
    /// Znak promenljivog koraka se zna tek u toku rada, pa uslov ima proveru (Kontrola toka #1). Telo ne
    /// menja <c>k</c>, pa privremena promenljiva nije potrebna.
    /// </summary>
    [Fact]
    public void EmitDoLoop_VariableStepNotModified_ShouldCheckSignWithoutTemporary()
    {
        // Arrange
        var loop = Loop("i", Int(6), Int(1), Var("k", FortranType.Integer),
            new PrintStmt([Var("i", FortranType.Integer)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("for (i = 6; k > 0 ? i <= 1 : i >= 1; i += k)\n");
        cpp.ShouldNotContain("_step");
    }

    /// <summary>
    /// <code>
    /// do i = 1, 10, k
    ///     k = 1
    /// end do
    /// </code>
    /// Telo menja korak, pa se on računa jednom, u <c>_step</c> u for-init; kraj je literal i ide direktno.
    /// </summary>
    [Fact]
    public void EmitDoLoop_VariableStepModifiedInBody_ShouldUseStepTemporary()
    {
        // Arrange
        var loop = Loop("i", Int(1), Int(10), Var("k", FortranType.Integer),
            new Assignment(Var("k", FortranType.Integer), Int(1), L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("i = 1;\nfor (int _step = k; _step > 0 ? i <= 10 : i >= 10; i += _step)\n");
        cpp.ShouldNotContain("_stop");
    }

    /// <summary>
    /// <code>
    /// do i = 1, n, k
    ///     n = 0
    ///     k = 1
    /// end do
    /// </code>
    /// Obe privremene promenljive su u istoj deklaraciji u for-init, korak pa kraj.
    /// </summary>
    [Fact]
    public void EmitDoLoop_EndAndStepModifiedInBody_ShouldDeclareBothInForInit()
    {
        // Arrange
        var loop = Loop("i", Int(1), Var("n", FortranType.Integer), Var("k", FortranType.Integer),
            new Assignment(Var("n", FortranType.Integer), Int(0), L(3)),
            new Assignment(Var("k", FortranType.Integer), Int(1), L(4)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("i = 1;\nfor (int _step = k, _stop = n; _step > 0 ? i <= _stop : i >= _stop; i += _step)\n");
    }

    /// <summary>
    /// <code>
    /// do i = 1, i + 5       ! ili korak koji čita i: do i = 1, 10, i
    /// end do
    /// </code>
    /// Fortran računa kraj i korak sa starom vrednošću promenljive petlje, pre nego što postavi
    /// <c>i = 1</c>. Zato se privremena promenljiva računa u bloku pre for-a, a ne posle <c>i = 1</c>
    /// (dopuna odluke Čitljiviji generisani kod #2).
    /// </summary>
    [Theory]
    [InlineData("end")]
    [InlineData("step")]
    public void EmitDoLoop_BoundReadsLoopVariable_ShouldComputeTemporaryBeforeSettingVariable(string bound)
    {
        // Arrange
        var readsI = Bin(BinaryOp.Add, Var("i", FortranType.Integer), Int(5), FortranType.Integer);
        var loop = bound == "end"
            ? Loop("i", Int(1), readsI, null)
            : Loop("i", Int(1), Int(10), Bin(BinaryOp.Add, Var("i", FortranType.Integer), Int(1), FortranType.Integer));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        var temporary = bound == "end" ? "_stop = i + 5;" : "_step = i + 1;";
        cpp.ShouldStartWith("{\n\tint " + temporary + "\n\tfor (i = 1; ");
        cpp.ShouldEndWith("\t}\n}\n");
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
