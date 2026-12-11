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
/// Tests for StmtEmitter in the scope of issue #14: <c>PRINT</c> → <c>Print() &lt;&lt; a &lt;&lt; b;</c>,
/// <c>READ</c> → <c>Read() &gt;&gt; a &gt;&gt; b;</c> (runtime decisions #7, names without <c>f2c::</c> per the decision
/// on <c>using namespace f2c;</c>) and assignment with type conversion (contract #11, TypeConversions, decision from
/// 2026-12-02 #6–#8), and in the scope of issue #15: IF / ELSE IF / ELSE, DO, DO WHILE, DO without control,
/// EXIT → <c>break</c>, CYCLE → <c>continue</c>, CONTINUE without effect, and in the scope of issue #17 CALL, RETURN and
/// STOP (in <c>StmtEmitterTests.Procedures.cs</c>). Other statements are out of scope and give F2C4002 with severity <c>Unsupported</c> (decision from 2026-12-02 #1 and #2).
/// The behavior of the DO loop (trip count, value of the variable after the loop) is checked by the E2E tests
/// in <c>EndToEnd/Phase1SamplesTests</c>, because it depends on execution, not on the shape of the code.
/// </summary>
public partial class StmtEmitterTests
{
    // xUnit creates a new class instance for every test, so the writer, bag and builder are not shared between tests.
    private readonly DiagnosticBag _diagnostics = new();
    private readonly CppWriter _writer = new();
    private readonly SemanticModelBuilder _builder = new();
    private readonly UnitSymbol _program;

    public StmtEmitterTests()
    {
        _program = _builder.DeclareUnit(new MainProgram("p", [], [], [], L(1)));
    }

    /// <summary>
    /// The emitter is created only after Arrange: <c>SemanticModelBuilder.Build()</c> copies the dictionaries,
    /// so a model built earlier would not see types the test adds later.
    /// </summary>
    private StmtEmitter CreateEmitter()
    {
        var model = _builder.Build();
        return new StmtEmitter(_writer, new ExprEmitter(_diagnostics, model), _diagnostics, model);
    }

    /// <summary>Emits the statements in order, with one emitter, and returns everything that was written.</summary>
    private string Emit(params Stmt[] statements)
    {
        var emitter = CreateEmitter();
        foreach (var stmt in statements)
            emitter.Emit(stmt);
        return _writer.GetCode();
    }

    private static SourceSpan L(int line) => new("test.f90", line, 1, line, 1);

    // Helper methods create a node and immediately record its type in the model (contract #6), like the SemanticAnalyzer.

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

    /// <summary>Declares the variable (if not already declared) and returns a NameExpr bound to it, with its type.</summary>
    private NameExpr Var(string name, FortranType type)
    {
        var symbol = _program.Lookup(name)
                     ?? _builder.DeclareVariable(_program, name, type, declaredAt: L(1));
        var e = new NameExpr(name, L(2));
        _builder.Bind(e, symbol).SetType(e, symbol.Type);
        return e;
    }

    /// <summary>An array element <c>a(1)</c>: a NameOrCall of kind ArrayElement, with the element type.</summary>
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

    /// <summary>A literal of the given base type, for Theory tests that go through the whole conversion table.</summary>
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
    /// The literal goes as <c>"..."</c>: the runtime has an overload for <c>const char*</c> (notes for CodeGen).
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
    /// One temporary Print per statement, items in source order (runtime decisions #7).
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
    /// An item can be an expression; ExprEmitter translates it.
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
    /// gfortran prints an empty line. A Print without items is still a statement: the destructor ends the line.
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
    /// The runtime prints the whole array (<c>Print::operator&lt;&lt;</c> for <c>Array</c>).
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
    /// One Read per statement: every READ starts from a new input line (runtime decisions #7),
    /// so the targets of one statement must not be split across several Read objects.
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
    /// The same type: no cast and no diagnostics.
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
    /// The right-hand side is an expression; ExprEmitter translates it (integer division stays <c>/</c> on <c>int</c>).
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
    /// A different length is not a conversion (TypeConversions: Same): FixedString pads with blanks itself.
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
        // double precision :: a; a = 2.5 (the literal stays REAL(4), as in gfortran)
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
    /// TypeConversions gives Cast or LossyCast: a <c>static_cast</c> to the type of the left-hand side (contract #11).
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
    /// Fortran first computes <c>n * 2</c> as an integer and only then converts: the cast covers the whole expression.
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
    /// gfortran's extension: TypeConversions gives Implicit, so there is no cast and no warning
    /// (decision from 2026-12-02 #8).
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
    /// gfortran rejects these pairs, so the SemanticAnalyzer rejects them (F2C2006). If they reach CodeGen anyway,
    /// it is a bug in the tool: an exception, not silently wrong C++ (decision from 2026-12-02 #6).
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
    /// The conversion goes to the element type (contract #11).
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
    // Whole-array operations (decision "Arrays in CodeGen" #3)
    // ---------------------------------------------------------------------

    private static FortranType IntegerArray => FortranType.Integer.WithDims(
        new ArrayDim(new IntLiteral(1, "1", L(1)), new IntLiteral(10, "10", L(1))));

    /// <summary>The name of a whole array <c>integer :: v(10)</c>.</summary>
    private NameExpr ArrayVar(string name) => Var(name, IntegerArray);

    /// <summary>
    /// <code>
    /// integer :: v(10), w(10)
    /// v = 0
    /// v = w
    /// </code>
    /// In C++ <c>v = w</c> would also copy the bounds of <c>w</c>, so nothing is written.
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
    /// A constructor is translated only as an initializer in a declaration; this is an assignment to the whole array.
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
    // Assignment diagnostics (decision from 2026-12-02 #7)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// integer :: a
    /// a = 2.5
    /// integer :: a
    /// a = 2.5d0
    /// </code>
    /// Truncating the decimals changes the value: F2C4001 Warning, at the statement. The warning does not block
    /// generation, so the assignment is still written.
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
        // double → real loses only precision (decision #7)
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
    // Statements outside the scope of #14 (F2C4002, CodeGen decisions 2026-12-01 #1 and #2)
    // ---------------------------------------------------------------------

    /// <summary>The statements StmtEmitter translates after issues #14, #15 and #17. The others must give F2C4002.</summary>
    private static readonly Type[] SupportedStatements =
    [
        typeof(PrintStmt), typeof(ReadStmt), typeof(Assignment),
        typeof(IfStmt), typeof(DoLoop), typeof(DoWhile), typeof(DoInfinite),
        typeof(ExitStmt), typeof(CycleStmt), typeof(ContinueStmt),
        typeof(CallStmt), typeof(ReturnStmt), typeof(StopStmt),
    ];

    /// <summary>Every concrete Stmt record that StmtEmitter does not translate yet, found through reflection.</summary>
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
    /// Reflection test from issue #14 (contract #15: <c>switch</c> does not check exhaustiveness). For every
    /// concrete Stmt that is not in <see cref="SupportedStatements"/> (UnsupportedStmt
    /// and every new record added to the AST) the emitter must report F2C4002 Unsupported at the
    /// statement, not silently skip it. The node is created without a constructor: the emitter for an unsupported statement
    /// may read only the type and Span.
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
    /// Keeps the reflection test from passing vacuously: if ConcreteStatementTypes returned only
    /// supported statements (e.g. the wrong assembly), the Theory above would have no cases.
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
    /// One pass reports all unsupported statements, and emitting continues after them
    /// (CodeGen decisions 2026-12-01 #2).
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
    /// inside <c>int main()</c>. Indentation is CppWriter's job; the emitter writes one statement per line.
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
