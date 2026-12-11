using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Declarations;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Declarations;

/// <summary>
/// Tests for DeclEmitter: one variable (<see cref="VariableSymbol"/>) gives one C++ declaration
/// (decision from 2026-12-02, #2). The type comes from the model (contract #5 and #6), a variable without an initializer
/// starts at zero (notes for CodeGen, 2026-11-27), a PARAMETER becomes <c>constexpr</c>/<c>const</c> (issue #14),
/// and an array becomes <c>Array&lt;T, Rank&gt;</c> (decision "Arrays in CodeGen", issue #16).
/// Where the declaration ends up (namespace or function body) and filtering by Kind are tested by CodeGeneratorTests.
/// </summary>
public partial class DeclEmitterTests
{
    // xUnit creates a new class instance for every test, so the writer, bag and builder are not shared between tests.
    private readonly DiagnosticBag _diagnostics = new();
    private readonly CppWriter _writer = new();
    private readonly SemanticModelBuilder _builder = new();
    private readonly UnitSymbol _program;

    public DeclEmitterTests()
    {
        _program = _builder.DeclareUnit(new MainProgram("p", [], [], [], L(1)));
    }

    /// <summary>
    /// The emitter is created only after Arrange: <c>SemanticModelBuilder.Build()</c> copies the dictionaries,
    /// so a model built in the constructor would not see variables or types the test adds later.
    /// </summary>
    private DeclEmitter CreateEmitter()
    {
        var model = _builder.Build();
        return new DeclEmitter(_writer, new ExprEmitter(_diagnostics, model), _diagnostics, model);
    }

    private static SourceSpan L(int line) => new("test.f90", line, 1, line, 1);

    private static Expr Int(long value) => new IntLiteral(value, value.ToString(), L(2));
    private static Expr Real(string text) => new RealLiteral(text, false, L(2));
    private static Expr Dbl(string text) => new RealLiteral(text, true, L(2));
    private static Expr Bool(bool value) => new LogicalLiteral(value, L(2));
    private static Expr Str(string value) => new StringLiteral(value, L(2));

    private static FortranType TypeOf(BaseType baseType) => baseType switch
    {
        BaseType.Integer => FortranType.Integer,
        BaseType.Real => FortranType.Real,
        BaseType.DoublePrecision => FortranType.Double,
        BaseType.Logical => FortranType.Logical,
        BaseType.Character => FortranType.Character(5),
        _ => throw new ArgumentOutOfRangeException(nameof(baseType)),
    };

    /// <summary>The literal's type as the SemanticAnalyzer would record it; null for an expression that is not a literal.</summary>
    private static FortranType? LiteralType(Expr expr) => expr switch
    {
        IntLiteral => FortranType.Integer,
        RealLiteral { IsDouble: true } => FortranType.Double,
        RealLiteral => FortranType.Real,
        LogicalLiteral => FortranType.Logical,
        StringLiteral s => FortranType.Character(s.Value.Length),
        _ => null,
    };

    /// <summary>
    /// Every expression CodeGen reads must have a type in the model (contract #6). A literal gets it here;
    /// a compound expression (e.g. <c>n * 2</c>) is typed by the test itself, node by node.
    /// </summary>
    private void TypeLiteral(Expr? initializer)
    {
        if (initializer is not null && LiteralType(initializer) is { } type)
            _builder.SetType(initializer, type);
    }

    private VariableSymbol Local(string name, FortranType type, Expr? initializer = null, bool implicitlyTyped = false)
    {
        TypeLiteral(initializer);
        return _builder.DeclareVariable(_program, name, type, initializer: initializer, isImplicitlyTyped: implicitlyTyped, declaredAt: L(2));
    }

    private VariableSymbol Constant(string name, FortranType type, Expr initializer, object value)
    {
        TypeLiteral(initializer);
        return _builder.DeclareVariable(_program, name, type, VariableKind.NamedConstant,
            initializer: initializer, constantValue: value, declaredAt: L(2));
    }

    /// <summary>Emits the variables in order, with one emitter, and returns everything that was written.</summary>
    private string Emit(params VariableSymbol[] variables)
    {
        var emitter = CreateEmitter();
        foreach (var variable in variables)
            emitter.Emit(variable);
        return _writer.GetCode();
    }

    // ---------------------------------------------------------------------
    // A variable without an initializer starts at zero
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// integer :: a
    /// real :: a
    /// double precision :: a
    /// logical :: a
    /// </code>
    /// gfortran main program variables start at zero, and the same declaration also goes into a function
    /// body, where C++ does not zero local variables.
    /// </summary>
    [Theory]
    [InlineData(BaseType.Integer, "int a = 0;\n")]
    [InlineData(BaseType.Real, "float a = 0;\n")]
    [InlineData(BaseType.DoublePrecision, "double a = 0;\n")]
    [InlineData(BaseType.Logical, "bool a = false;\n")]
    public void Emit_ScalarWithoutInitializer_ShouldInitializeToZero(BaseType baseType, string expected)
    {
        // Arrange
        var variable = Local("a", TypeOf(baseType));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>
    /// character(len=20) :: ime
    /// </code>
    /// FixedString has no default constructor: the length is passed, and the content is blanks.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Emit_CharacterWithoutInitializer_ShouldPassLengthOnly(long length)
    {
        // Arrange
        var variable = Local("ime", FortranType.Character(length));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe($"FixedString ime({length});\n");
    }

    /// <summary>
    /// <code>
    /// program p
    ///   i = 1
    ///   x = 2.0
    /// end program p
    /// </code>
    /// Implicit variables have no TypeDecl node, but they are in UnitSymbol.Variables with a type from the
    /// first letter (I–N → INTEGER, otherwise REAL), so they are declared like declared ones (contract #5).
    /// </summary>
    [Theory]
    [InlineData("i", BaseType.Integer, "int i = 0;\n")]
    [InlineData("x", BaseType.Real, "float x = 0;\n")]
    public void Emit_ImplicitlyTypedVariable_ShouldDeclareWithModelType(string name, BaseType baseType, string expected)
    {
        // Arrange
        var variable = Local(name, TypeOf(baseType), implicitlyTyped: true);

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe(expected);
    }

    // ---------------------------------------------------------------------
    // A variable with an initializer
    // ---------------------------------------------------------------------

    public static TheoryData<FortranType, Expr, string> InitializedScalars => new()
    {
        // integer :: a = 5
        { FortranType.Integer, Int(5), "int a = 5;\n" },
        // real :: a = 1.5
        { FortranType.Real, Real("1.5"), "float a = 1.5f;\n" },
        // double precision :: a = 1.5d0
        { FortranType.Double, Dbl("1.5d0"), "double a = 1.5e0;\n" },
        // logical :: a = .true.
        { FortranType.Logical, Bool(true), "bool a = true;\n" },
    };

    /// <summary>
    /// <code>
    /// integer :: a = 5
    /// real :: a = 1.5
    /// double precision :: a = 1.5d0
    /// logical :: a = .true.
    /// </code>
    /// The initializer is an AST expression and is translated like any other expression (ExprEmitter), instead of zero.
    /// </summary>
    [Theory]
    [MemberData(nameof(InitializedScalars))]
    public void Emit_ScalarWithInitializer_ShouldUseInitializerExpression(FortranType type, Expr initializer, string expected)
    {
        // Arrange
        var variable = Local("a", type, initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>
    /// character(len=20) :: ime = 'Ana'
    /// </code>
    /// Runtime: <c>FixedString(length, initial)</c>; the length stays 20, the rest is blanks.
    /// </summary>
    [Fact]
    public void Emit_CharacterWithInitializer_ShouldPassLengthAndInitialValue()
    {
        // Arrange
        var variable = Local("ime", FortranType.Character(20), Str("Ana"));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe("FixedString ime(20, \"Ana\");\n");
    }

    // ---------------------------------------------------------------------
    // PARAMETER konstante (VariableKind.NamedConstant)
    // ---------------------------------------------------------------------

    public static TheoryData<FortranType, Expr, object, string> ScalarConstants => new()
    {
        // integer, parameter :: c = 3
        { FortranType.Integer, Int(3), 3L, "constexpr int c = 3;\n" },
        // real, parameter :: c = 3.14
        { FortranType.Real, Real("3.14"), 3.14, "constexpr float c = 3.14f;\n" },
        // double precision, parameter :: c = 3.14d0
        { FortranType.Double, Dbl("3.14d0"), 3.14, "constexpr double c = 3.14e0;\n" },
        // logical, parameter :: c = .false.
        { FortranType.Logical, Bool(false), false, "constexpr bool c = false;\n" },
    };

    /// <summary>
    /// <code>
    /// integer, parameter :: c = 3
    /// real, parameter :: c = 3.14
    /// double precision, parameter :: c = 3.14d0
    /// logical, parameter :: c = .false.
    /// </code>
    /// A real constant keeps the original text of the literal (contract #9).
    /// </summary>
    [Theory]
    [MemberData(nameof(ScalarConstants))]
    public void Emit_ScalarParameter_ShouldBeConstexpr(FortranType type, Expr initializer, object value, string expected)
    {
        // Arrange
        var constant = Constant("c", type, initializer, value);

        // Act
        var cpp = Emit(constant);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>
    /// character(len=3), parameter :: oznaka = 'abc'
    /// </code>
    /// FixedString is not a literal type, so <c>constexpr</c> would not compile; <c>const</c> is used.
    /// </summary>
    [Fact]
    public void Emit_CharacterParameter_ShouldBeConst()
    {
        // Arrange
        var constant = Constant("oznaka", FortranType.Character(3), Str("abc"), "abc");

        // Act
        var cpp = Emit(constant);

        // Assert
        cpp.ShouldBe("const FixedString oznaka(3, \"abc\");\n");
    }

    /// <summary>
    /// <code>
    /// integer, parameter :: n = 3
    /// integer, parameter :: m = n * 2
    /// </code>
    /// A constant that depends on another keeps the expression (not just the computed value 6).
    /// </summary>
    [Fact]
    public void Emit_ParameterReferencingOtherParameter_ShouldKeepExpression()
    {
        // Arrange
        var n = Constant("n", FortranType.Integer, Int(3), 3L);
        var nRef = new NameExpr("n", L(3));
        var two = Int(2);
        var initializer = new BinaryExpr(BinaryOp.Mul, nRef, two, L(3));
        _builder.Bind(nRef, n)
            .SetType(nRef, FortranType.Integer)
            .SetType(two, FortranType.Integer)
            .SetType(initializer, FortranType.Integer);
        var constant = Constant("m", FortranType.Integer, initializer, 6L);

        // Act
        var cpp = Emit(constant);

        // Assert
        cpp.ShouldBe("constexpr int m = n * 2;\n");
    }

    // ---------------------------------------------------------------------
    // Initializer conversion (contract #11, decision from 2026-12-02 #6 and #7)
    // ---------------------------------------------------------------------

    public static TheoryData<FortranType, Expr, string> ConvertedInitializers => new()
    {
        // real :: a = 1
        { FortranType.Real, Int(1), "float a = static_cast<float>(1);\n" },
        // double precision :: a = 2
        { FortranType.Double, Int(2), "double a = static_cast<double>(2);\n" },
        // real :: a = 1.5d0
        { FortranType.Real, Dbl("1.5d0"), "float a = static_cast<float>(1.5e0);\n" },
        // integer :: a = 2.7
        { FortranType.Integer, Real("2.7"), "int a = static_cast<int>(2.7f);\n" },
        // integer :: a = 2.7d0
        { FortranType.Integer, Dbl("2.7d0"), "int a = static_cast<int>(2.7e0);\n" },
    };

    /// <summary>
    /// <code>
    /// real :: a = 1
    /// double precision :: a = 2
    /// real :: a = 1.5d0
    /// integer :: a = 2.7
    /// integer :: a = 2.7d0
    /// </code>
    /// The initializer type (GetType) differs from the variable type, so a static_cast to the variable type is used.
    /// </summary>
    [Theory]
    [MemberData(nameof(ConvertedInitializers))]
    public void Emit_InitializerOfDifferentNumericType_ShouldCastToVariableType(FortranType type, Expr initializer, string expected)
    {
        // Arrange
        var variable = Local("a", type, initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>
    /// double precision :: d = 0.1
    /// </code>
    /// <c>0.1</c> is REAL(4), so gfortran stores 0.100000001490116..., not 0.1. The literal must stay
    /// <c>0.1f</c> and only then be widened, otherwise the output differs from gfortran's.
    /// </summary>
    [Fact]
    public void Emit_RealLiteralIntoDouble_ShouldKeepSinglePrecisionLiteral()
    {
        // Arrange
        var variable = Local("d", FortranType.Double, Real("0.1"));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe("double d = static_cast<double>(0.1f);\n");
    }

    /// <summary>
    /// <code>
    /// integer :: n
    /// real :: x = n * 2
    /// </code>
    /// Fortran first computes <c>n * 2</c> as an integer and only then converts, so the cast covers the whole expression.
    /// </summary>
    [Fact]
    public void Emit_CompositeInitializerOfDifferentType_ShouldCastWholeExpression()
    {
        // Arrange
        var n = Local("n", FortranType.Integer);
        var nRef = new NameExpr("n", L(3));
        var two = Int(2);
        var initializer = new BinaryExpr(BinaryOp.Mul, nRef, two, L(3));
        _builder.Bind(nRef, n)
            .SetType(nRef, FortranType.Integer)
            .SetType(two, FortranType.Integer)
            .SetType(initializer, FortranType.Integer);
        var x = Local("x", FortranType.Real, initializer);

        // Act
        var cpp = Emit(x);

        // Assert
        cpp.ShouldBe("float x = static_cast<float>(n * 2);\n");
    }

    /// <summary>
    /// <code>
    /// real, parameter :: c = 3
    /// </code>
    /// static_cast is allowed in constexpr, so the constant stays constexpr.
    /// </summary>
    [Fact]
    public void Emit_ParameterWithInitializerOfDifferentType_ShouldBeConstexprWithCast()
    {
        // Arrange
        var constant = Constant("c", FortranType.Real, Int(3), 3L);

        // Act
        var cpp = Emit(constant);

        // Assert
        cpp.ShouldBe("constexpr float c = static_cast<float>(3);\n");
    }

    /// <summary>
    /// <code>
    /// character(len=3) :: s = 'abcdef'
    /// </code>
    /// A different string length is not a type conversion: FixedString truncates to 3 characters itself.
    /// </summary>
    [Fact]
    public void Emit_CharacterInitializerOfDifferentLength_ShouldNotCast()
    {
        // Arrange
        var variable = Local("s", FortranType.Character(3), Str("abcdef"));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe("FixedString s(3, \"abcdef\");\n");
    }

    public static TheoryData<FortranType, Expr, string> IntegerLogicalInitializers => new()
    {
        // logical :: a = 2
        { FortranType.Logical, Int(2), "bool a = 2;\n" },
        // logical :: a = 0
        { FortranType.Logical, Int(0), "bool a = 0;\n" },
        // integer :: a = .true.
        { FortranType.Integer, Bool(true), "int a = true;\n" },
    };

    /// <summary>
    /// <code>
    /// logical :: a = 2
    /// logical :: a = 0
    /// integer :: a = .true.
    /// </code>
    /// gfortran's extension: a number ≠ 0 is .true., and .true. is 1. C++ converts int ↔ bool the same way,
    /// so no static_cast is needed (TypeConversions: Implicit, decision from 2026-12-02 #8).
    /// </summary>
    [Theory]
    [MemberData(nameof(IntegerLogicalInitializers))]
    public void Emit_IntegerLogicalInitializer_ShouldNotCast(FortranType type, Expr initializer, string expected)
    {
        // Arrange
        var variable = Local("a", type, initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe(expected);
        _diagnostics.Count.ShouldBe(0);
    }

    public static TheoryData<FortranType, Expr> InvalidInitializers => new()
    {
        // real :: a = .true.
        { FortranType.Real, Bool(true) },
        // double precision :: a = .false.
        { FortranType.Double, Bool(false) },
        // integer :: a = 'x'
        { FortranType.Integer, Str("x") },
        // real :: a = 'x'
        { FortranType.Real, Str("x") },
        // logical :: a = 2.5
        { FortranType.Logical, Real("2.5") },
        // logical :: a = 2.5d0
        { FortranType.Logical, Dbl("2.5d0") },
        // logical :: a = 'x'
        { FortranType.Logical, Str("x") },
        // character(len=5) :: a = 5
        { FortranType.Character(5), Int(5) },
        // character(len=5) :: a = .true.
        { FortranType.Character(5), Bool(true) },
        // character(len=5) :: a = 2.5
        { FortranType.Character(5), Real("2.5") },
    };

    /// <summary>
    /// <code>
    /// real :: a = .true.
    /// double precision :: a = .false.
    /// integer :: a = 'x'
    /// real :: a = 'x'
    /// logical :: a = 2.5
    /// logical :: a = 2.5d0
    /// logical :: a = 'x'
    /// character(len=5) :: a = 5
    /// character(len=5) :: a = .true.
    /// character(len=5) :: a = 2.5
    /// </code>
    /// gfortran rejects these pairs ("Cannot convert ..."), so the SemanticAnalyzer must reject them (F2C2006)
    /// and CodeGen never sees them. If they arrive anyway, it is a bug in the tool: an exception, not silently wrong
    /// C++ (e.g. <c>static_cast&lt;int&gt;("x")</c> or <c>float a = ;</c>).
    /// </summary>
    [Theory]
    [MemberData(nameof(InvalidInitializers))]
    public void Emit_InitializerOfIncompatibleType_ShouldThrow(FortranType type, Expr initializer)
    {
        // Arrange
        var variable = Local("a", type, initializer);

        // Act
        var act = () => Emit(variable);

        // Assert
        act.ShouldThrow<NotSupportedException>();
    }

    // ---------------------------------------------------------------------
    // Dijagnostike
    // ---------------------------------------------------------------------

    public static TheoryData<Expr> RealInitializers => new()
    {
        // integer :: a = 2.7
        Real("2.7"),
        // integer :: a = 2.7d0
        Dbl("2.7d0"),
    };

    /// <summary>
    /// <code>
    /// integer :: a = 2.7
    /// integer :: a = 2.7d0
    /// </code>
    /// Truncating the decimals changes the value, so warning F2C4001 is reported (decision from 2026-12-02 #7).
    /// The warning does not block generation, so the declaration is still written.
    /// </summary>
    [Theory]
    [MemberData(nameof(RealInitializers))]
    public void Emit_RealInitializerIntoInteger_ShouldWarnLossyConversion(Expr initializer)
    {
        // Arrange
        var variable = Local("a", FortranType.Integer, initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.LossyConversion);
        diagnostic.Severity.ShouldBe(Severity.Warning);
        cpp.ShouldNotBeEmpty();
    }

    public static TheoryData<FortranType, Expr> NonLossyInitializers => new()
    {
        // real :: a = 1
        { FortranType.Real, Int(1) },
        // double precision :: a = 1
        { FortranType.Double, Int(1) },
        // double precision :: a = 0.1
        { FortranType.Double, Real("0.1") },
        // real :: a = 1.5d0 (only precision is lost, decision #7)
        { FortranType.Real, Dbl("1.5d0") },
        // integer :: a = 5
        { FortranType.Integer, Int(5) },
    };

    /// <summary>
    /// <code>
    /// real :: a = 1
    /// double precision :: a = 1
    /// double precision :: a = 0.1
    /// real :: a = 1.5d0
    /// integer :: a = 5
    /// </code>
    /// </summary>
    [Theory]
    [MemberData(nameof(NonLossyInitializers))]
    public void Emit_NonTruncatingInitializer_ShouldNotWarn(FortranType type, Expr initializer)
    {
        // Arrange
        var variable = Local("a", type, initializer);

        // Act
        Emit(variable);

        // Assert
        _diagnostics.Count.ShouldBe(0);
    }

    public static TheoryData<FortranType> SupportedScalars => new()
    {
        FortranType.Integer,
        FortranType.Real,
        FortranType.Double,
        FortranType.Logical,
        FortranType.Character(10),
    };

    /// <summary>
    /// <code>
    /// integer :: a
    /// real :: a
    /// double precision :: a
    /// logical :: a
    /// character(len=10) :: a
    /// </code>
    /// </summary>
    [Theory]
    [MemberData(nameof(SupportedScalars))]
    public void Emit_SupportedScalar_ShouldNotReportDiagnostics(FortranType type)
    {
        // Arrange
        var variable = Local("a", type);

        // Act
        Emit(variable);

        // Assert
        _diagnostics.Count.ShouldBe(0);
    }

    // ---------------------------------------------------------------------
    // Format
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// integer :: a
    /// </code>
    /// inside <c>int main()</c>. Indentation is CppWriter's job (one tab per level,
    /// decision from 2026-12-01), so the emitter adds no spaces or blank lines of its own.
    /// </summary>
    [Fact]
    public void Emit_InsideOpenBlock_ShouldUseWriterIndentation()
    {
        // Arrange
        var variable = Local("a", FortranType.Integer);
        _writer.OpenBlock("namespace");

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe("namespace\n{\n\tint a = 0;\n");
    }

    /// <summary>
    /// Declarations from the sample <c>samples/free-form/07_tipovi.f90</c>:
    /// <code>
    /// integer, parameter :: n = 3
    /// real(8) :: x, y
    /// real :: r
    /// double precision :: d
    /// character(len=20) :: ime
    /// logical :: ok
    /// </code>
    /// The SemanticAnalyzer passes <c>real(8)</c> as DOUBLE PRECISION (FortranType has no kind).
    /// </summary>
    [Fact]
    public Task Emit_Sample07Declarations_ShouldMatchSnapshot()
    {
        // Arrange
        VariableSymbol[] variables =
        [
            Constant("n", FortranType.Integer, Int(3), 3L),
            Local("x", FortranType.Double),
            Local("y", FortranType.Double),
            Local("r", FortranType.Real),
            Local("d", FortranType.Double),
            Local("ime", FortranType.Character(20)),
            Local("ok", FortranType.Logical),
        ];

        // Act
        var cpp = Emit(variables);

        // Assert
        _diagnostics.Count.ShouldBe(0);
        cpp.ShouldContain("constexpr int n = 3;");
        cpp.ShouldContain("double x = 0;");
        cpp.ShouldContain("FixedString ime(20);");
        return Verify(cpp);
    }
}
