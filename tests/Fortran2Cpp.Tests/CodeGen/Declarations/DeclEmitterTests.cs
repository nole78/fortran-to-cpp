using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Declarations;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Declarations;

/// <summary>
/// Testovi za DeclEmitter: jedna promenljiva (<see cref="VariableSymbol"/>) daje jednu C++ deklaraciju
/// (odluka od 2026-12-02, #2). Tip dolazi iz modela (ugovor #5 i #6), promenljiva bez inicijalizatora
/// kreće od nule (napomene za CodeGen, 2026-11-27), PARAMETER postaje <c>constexpr</c>/<c>const</c> (issue #14),
/// a niz postaje <c>Array&lt;T, Rank&gt;</c> (odluka „Nizovi u CodeGen-u”, issue #16).
/// Gde deklaracija završava (namespace ili telo funkcije) i filtriranje po Kind testira CodeGeneratorTests.
/// </summary>
public partial class DeclEmitterTests
{
    // xUnit pravi novu instancu klase za svaki test, pa writer, bag i builder nisu deljeni između testova.
    private readonly DiagnosticBag _diagnostics = new();
    private readonly CppWriter _writer = new();
    private readonly SemanticModelBuilder _builder = new();
    private readonly UnitSymbol _program;

    public DeclEmitterTests()
    {
        _program = _builder.DeclareUnit(new MainProgram("p", [], [], [], L(1)));
    }

    /// <summary>
    /// Emiter se pravi tek posle Arrange-a: <c>SemanticModelBuilder.Build()</c> kopira rečnike,
    /// pa model napravljen u konstruktoru ne bi video promenljive ni tipove koje test kasnije doda.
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

    /// <summary>Tip literala onako kako bi ga zapisao SemanticAnalyzer; null za izraz koji nije literal.</summary>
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
    /// Svaki izraz koji CodeGen čita mora da ima tip u modelu (ugovor #6). Literalu ga dodeljuje ovde;
    /// složen izraz (npr. <c>n * 2</c>) test tipizuje sam, čvor po čvor.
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

    /// <summary>Emituje promenljive redom, jednim emiterom, i vraća sve što je napisano.</summary>
    private string Emit(params VariableSymbol[] variables)
    {
        var emitter = CreateEmitter();
        foreach (var variable in variables)
            emitter.Emit(variable);
        return _writer.GetCode();
    }

    // ---------------------------------------------------------------------
    // Promenljiva bez inicijalizatora kreće od nule
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// integer :: a
    /// real :: a
    /// double precision :: a
    /// logical :: a
    /// </code>
    /// gfortran promenljive glavnog programa kreću od nule, a ista deklaracija ide i u telo
    /// funkcije, gde C++ ne nulira lokalne promenljive.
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
    /// FixedString nema podrazumevani konstruktor: dužina se prosleđuje, a sadržaj su razmaci.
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
    /// Implicitne promenljive nemaju TypeDecl čvor, ali su u UnitSymbol.Variables sa tipom po
    /// prvom slovu (I–N → INTEGER, ostalo REAL), pa se deklarišu isto kao deklarisane (ugovor #5).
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
    // Promenljiva sa inicijalizatorom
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
    /// Inicijalizator je AST izraz i prevodi se kao svaki drugi izraz (ExprEmitter), umesto nule.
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
    /// Runtime: <c>FixedString(length, initial)</c>; dužina ostaje 20, ostatak su razmaci.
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
    /// Realna konstanta zadržava originalni tekst literala (ugovor #9).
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
    /// FixedString nije literal tip, pa <c>constexpr</c> ne bi kompajlirao; ide <c>const</c>.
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
    /// Konstanta koja zavisi od druge zadržava izraz (ne samo izračunatu vrednost 6).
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
    // Konverzija inicijalizatora (ugovor #11, odluka od 2026-12-02 #6 i #7)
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
    /// Tip inicijalizatora (GetType) se razlikuje od tipa promenljive, pa ide static_cast u tip promenljive.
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
    /// <c>0.1</c> je REAL(4), pa gfortran upisuje 0.100000001490116..., ne 0.1. Literal mora da ostane
    /// <c>0.1f</c> i tek onda da se proširi, inače se izlaz razlikuje od gfortranovog.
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
    /// Fortran prvo računa <c>n * 2</c> celobrojno, pa tek onda konvertuje, pa cast obuhvata ceo izraz.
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
    /// static_cast je dozvoljen u constexpr, pa konstanta ostaje constexpr.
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
    /// Različita dužina stringa nije konverzija tipa: FixedString sam odseca na 3 znaka.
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
    /// gfortranovo proširenje: broj ≠ 0 je .true., a .true. je 1. C++ konvertuje int ↔ bool isto,
    /// pa ide bez static_cast (TypeConversions: Implicit, odluka od 2026-12-02 #8).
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
    /// gfortran ove parove odbija ("Cannot convert ..."), pa ih mora odbiti SemanticAnalyzer (F2C2006)
    /// i CodeGen ih nikad ne vidi. Ako ipak stignu, to je bug u alatu: izuzetak, a ne tiho pogrešan
    /// C++ (npr. <c>static_cast&lt;int&gt;("x")</c> ili <c>float a = ;</c>).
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
    /// Odsecanje decimala menja vrednost, pa ide upozorenje F2C4001 (odluka od 2026-12-02 #7).
    /// Upozorenje ne blokira generisanje, pa se deklaracija i dalje piše.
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
        // real :: a = 1.5d0 (gubi se samo preciznost, odluka #7)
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
    // Nizovi (#16, odluka „Nizovi u CodeGen-u” #1)
    // ---------------------------------------------------------------------

    /// <summary>Granica kao u SemanticAnalyzer-u: literal, ili unarni minus nad literalom, sa tipom i vrednošću.</summary>
    private Expr Bound(long value)
    {
        var literal = Int(Math.Abs(value));
        _builder.SetType(literal, FortranType.Integer).SetConstant(literal, Math.Abs(value));
        if (value >= 0)
            return literal;

        var negated = new UnaryExpr(UnaryOp.Minus, literal, L(2));
        _builder.SetType(negated, FortranType.Integer).SetConstant(negated, value);
        return negated;
    }

    private ArrayDim Range(long lower, long upper) => new(Bound(lower), Bound(upper));

    /// <summary>Ime PARAMETER-a upotrebljeno u granici niza.</summary>
    private Expr ParameterRef(VariableSymbol constant)
    {
        var name = new NameExpr(constant.Name, L(3));
        _builder.Bind(name, constant).SetType(name, constant.Type).SetConstant(name, constant.ConstantValue!);
        return name;
    }

    /// <summary>
    /// <code>
    /// integer :: a(5)
    /// real(8) :: a(2, 3)
    /// real :: a(4)
    /// logical :: a(3)
    /// </code>
    /// Sve donje granice su 1, pa ide kratak oblik. <c>real(8)</c> SemanticAnalyzer predaje kao DOUBLE PRECISION.
    /// </summary>
    [Theory]
    [InlineData(BaseType.Integer, "Array<int, 1> a(5);\n", 5L)]
    [InlineData(BaseType.DoublePrecision, "Array<double, 2> a(2, 3);\n", 2L, 3L)]
    [InlineData(BaseType.Real, "Array<float, 1> a(4);\n", 4L)]
    [InlineData(BaseType.Logical, "Array<bool, 1> a(3);\n", 3L)]
    public void Emit_ArrayWithLowerBoundsOne_ShouldPassUpperBoundsOnly(BaseType baseType, string expected, params long[] uppers)
    {
        // Arrange
        var variable = Local("a", TypeOf(baseType).WithDims([.. uppers.Select(u => Range(1, u))]));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe(expected);
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// real(8) :: a(0:2)
    /// real(8) :: a(-1:1)
    /// </code>
    /// </summary>
    [Theory]
    [InlineData(0L, 2L, "Array<double, 1> a({Bounds(0, 2)});\n")]
    [InlineData(-1L, 1L, "Array<double, 1> a({Bounds(-1, 1)});\n")]
    public void Emit_ArrayWithLowerBoundNotOne_ShouldPassBounds(long lower, long upper, string expected)
    {
        // Arrange
        var variable = Local("a", FortranType.Double.WithDims(Range(lower, upper)));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe(expected);
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer :: a(2, -1:1)
    /// </code>
    /// Jedna donja granica nije 1, pa sve dimenzije idu kao <c>Bounds</c>.
    /// </summary>
    [Fact]
    public void Emit_ArrayWithMixedLowerBounds_ShouldPassBoundsForEveryDimension()
    {
        // Arrange
        var variable = Local("a", FortranType.Integer.WithDims(Range(1, 2), Range(-1, 1)));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe("Array<int, 2> a({Bounds(1, 2), Bounds(-1, 1)});\n");
    }

    /// <summary>
    /// <code>
    /// integer, parameter :: n = 3
    /// integer :: a(n)
    /// </code>
    /// Granica je izraz iz modela i prevodi se kao svaki izraz, pa ostaje ime konstante.
    /// </summary>
    [Fact]
    public void Emit_ArrayUpperBoundFromParameter_ShouldKeepName()
    {
        // Arrange
        var n = Constant("n", FortranType.Integer, Int(3), 3L);
        var variable = Local("a", FortranType.Integer.WithDims(new ArrayDim(Bound(1), ParameterRef(n))));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe("Array<int, 1> a(n);\n");
    }

    /// <summary>
    /// <code>
    /// integer, parameter :: n = 0        ! ili n = 1
    /// integer :: a(n:5)
    /// </code>
    /// Da li je donja granica 1 odlučuje njena vrednost, ne oblik izraza.
    /// </summary>
    [Theory]
    [InlineData(0L, "Array<int, 1> a({Bounds(n, 5)});\n")]
    [InlineData(1L, "Array<int, 1> a(5);\n")]
    public void Emit_ArrayLowerBoundFromParameter_ShouldChooseFormByValue(long value, string expected)
    {
        // Arrange
        var n = Constant("n", FortranType.Integer, Int(value), value);
        var variable = Local("a", FortranType.Integer.WithDims(new ArrayDim(ParameterRef(n), Bound(5))));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>
    /// character(len=3) :: a(2)
    /// character(len=3) :: a(0:1)
    /// </code>
    /// Svaki element mora da zna svoju dužinu, pa niz stringova uvek ima <c>Bounds</c> oblik i početnu vrednost.
    /// </summary>
    [Theory]
    [InlineData(1L, 2L, "Array<FixedString, 1> a({Bounds(1, 2)}, FixedString(3));\n")]
    [InlineData(0L, 1L, "Array<FixedString, 1> a({Bounds(0, 1)}, FixedString(3));\n")]
    public void Emit_CharacterArray_ShouldPassBoundsAndElementLength(long lower, long upper, string expected)
    {
        // Arrange
        var variable = Local("a", FortranType.Character(3).WithDims(Range(lower, upper)));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>
    /// character(len=3) :: a(2) = 'ab'
    /// </code>
    /// </summary>
    [Fact]
    public void Emit_CharacterArrayWithScalarInitializer_ShouldPassItToEveryElement()
    {
        // Arrange
        var variable = Local("a", FortranType.Character(3).WithDims(Range(1, 2)), Str("ab"));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe("Array<FixedString, 1> a({Bounds(1, 2)}, FixedString(3, \"ab\"));\n");
    }

    public static TheoryData<FortranType, Expr, string> InitializedArrays => new()
    {
        // integer :: a(3) = 0
        { FortranType.Integer, Int(0), "Array<int, 1> a({Bounds(1, 3)}, 0);\n" },
        // real :: a(3) = 1
        { FortranType.Real, Int(1), "Array<float, 1> a({Bounds(1, 3)}, static_cast<float>(1));\n" },
        // double precision :: a(3) = 0.1
        { FortranType.Double, Real("0.1"), "Array<double, 1> a({Bounds(1, 3)}, static_cast<double>(0.1f));\n" },
        // logical :: a(3) = .true.
        { FortranType.Logical, Bool(true), "Array<bool, 1> a({Bounds(1, 3)}, true);\n" },
    };

    /// <summary>
    /// <code>
    /// integer :: a(3) = 0
    /// real :: a(3) = 1
    /// double precision :: a(3) = 0.1
    /// logical :: a(3) = .true.
    /// </code>
    /// Skalar je početna vrednost svih elemenata i konvertuje se kao kod skalara.
    /// </summary>
    [Theory]
    [MemberData(nameof(InitializedArrays))]
    public void Emit_ArrayWithScalarInitializer_ShouldPassConvertedInitialValue(FortranType elementType, Expr initializer, string expected)
    {
        // Arrange
        var variable = Local("a", elementType.WithDims(Range(1, 3)), initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe(expected);
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer :: a(3) = 2.7
    /// </code>
    /// </summary>
    [Fact]
    public void Emit_ArrayWithTruncatingInitializer_ShouldWarnLossyConversion()
    {
        // Arrange
        var variable = Local("a", FortranType.Integer.WithDims(Range(1, 3)), Real("2.7"));

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe("Array<int, 1> a({Bounds(1, 3)}, static_cast<int>(2.7f));\n");
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.LossyConversion);
        diagnostic.Severity.ShouldBe(Severity.Warning);
    }

    // ---------------------------------------------------------------------
    // Konstruktor niza kao inicijalizator (#16). [ ] i (/ /) daju isti AST čvor, pa oba zapisa
    // proveravaju TranspilerTests i E2E.
    // ---------------------------------------------------------------------

    /// <summary>Konstruktor niza kako ga predaje SemanticAnalyzer: tip svake vrednosti i niz ranga 1.</summary>
    private ArrayConstructor Constructor(FortranType elementType, params Expr[] items)
    {
        foreach (var item in items)
            TypeLiteral(item);
        var constructor = new ArrayConstructor([.. items], L(2));
        _builder.SetType(constructor, elementType.WithDims(Range(1, items.Length)));
        return constructor;
    }

    public static TheoryData<FortranType, FortranType, Expr[], string> ConstructorInitializers => new()
    {
        // integer :: a(3) = [1, 2, 3]
        { FortranType.Integer, FortranType.Integer, [Int(1), Int(2), Int(3)], "Array<int, 1> a({Bounds(1, 3)}, {1, 2, 3});\n" },
        // integer :: a(1) = [7]
        { FortranType.Integer, FortranType.Integer, [Int(7)], "Array<int, 1> a({Bounds(1, 1)}, {7});\n" },
        // real :: a(2) = [1, 2]
        { FortranType.Real, FortranType.Integer, [Int(1), Int(2)], "Array<float, 1> a({Bounds(1, 2)}, {static_cast<float>(1), static_cast<float>(2)});\n" },
        // double precision :: a(2) = [1.5d0, 2.5d0]
        { FortranType.Double, FortranType.Double, [Dbl("1.5d0"), Dbl("2.5d0")], "Array<double, 1> a({Bounds(1, 2)}, {1.5e0, 2.5e0});\n" },
        // logical :: a(2) = [.true., .false.]
        { FortranType.Logical, FortranType.Logical, [Bool(true), Bool(false)], "Array<bool, 1> a({Bounds(1, 2)}, {true, false});\n" },
        // integer :: a(1) = [.true.]
        { FortranType.Integer, FortranType.Logical, [Bool(true)], "Array<int, 1> a({Bounds(1, 1)}, {true});\n" },
        // logical :: a(2) = [2, 0]   (int → bool je u C++ listi "narrowing", pa mora cast)
        { FortranType.Logical, FortranType.Integer, [Int(2), Int(0)], "Array<bool, 1> a({Bounds(1, 2)}, {static_cast<bool>(2), static_cast<bool>(0)});\n" },
    };

    /// <summary>
    /// <code>
    /// integer :: a(3) = [1, 2, 3]
    /// real :: a(2) = [1, 2]
    /// double precision :: a(2) = [1.5d0, 2.5d0]
    /// logical :: a(2) = [.true., .false.]
    /// logical :: a(2) = [2, 0]
    /// </code>
    /// Svaka vrednost se konvertuje u tip elementa kao kod skalara.
    /// </summary>
    [Theory]
    [MemberData(nameof(ConstructorInitializers))]
    public void Emit_ArrayWithConstructorInitializer_ShouldPassConvertedValues(
        FortranType elementType, FortranType valueType, Expr[] items, string expected)
    {
        // Arrange
        var initializer = Constructor(valueType, items);
        var variable = Local("a", elementType.WithDims(Range(1, items.Length)), initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe(expected);
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer :: a(0:2) = [1, 2, 3]
    /// </code>
    /// </summary>
    [Fact]
    public void Emit_ArrayWithLowerBoundAndConstructor_ShouldKeepBounds()
    {
        // Arrange
        var initializer = Constructor(FortranType.Integer, Int(1), Int(2), Int(3));
        var variable = Local("a", FortranType.Integer.WithDims(Range(0, 2)), initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe("Array<int, 1> a({Bounds(0, 2)}, {1, 2, 3});\n");
    }

    /// <summary>
    /// <code>
    /// character(len=3) :: a(2) = ['ab', 'cd']
    /// </code>
    /// Element dobija dužinu niza (3), a ne dužinu literala (2).
    /// </summary>
    [Fact]
    public void Emit_CharacterArrayWithConstructor_ShouldGiveEveryElementArrayLength()
    {
        // Arrange
        var initializer = Constructor(FortranType.Character(2), Str("ab"), Str("cd"));
        var variable = Local("a", FortranType.Character(3).WithDims(Range(1, 2)), initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe("Array<FixedString, 1> a({Bounds(1, 2)}, {FixedString(3, \"ab\"), FixedString(3, \"cd\")});\n");
    }

    /// <summary>
    /// <code>
    /// integer :: a(2) = [2.7, 3.7]
    /// </code>
    /// </summary>
    [Fact]
    public void Emit_ArrayWithTruncatingConstructorValues_ShouldWarnForEachValue()
    {
        // Arrange
        var initializer = Constructor(FortranType.Real, Real("2.7"), Real("3.7"));
        var variable = Local("a", FortranType.Integer.WithDims(Range(1, 2)), initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        cpp.ShouldBe("Array<int, 1> a({Bounds(1, 2)}, {static_cast<int>(2.7f), static_cast<int>(3.7f)});\n");
        _diagnostics.Select(d => (d.Code, d.Severity)).ShouldBe(
        [
            (DiagnosticCodes.LossyConversion, Severity.Warning),
            (DiagnosticCodes.LossyConversion, Severity.Warning),
        ]);
    }

    /// <summary>
    /// <code>
    /// integer :: a(2, 1) = [1, 2]
    /// </code>
    /// Analizator ovo odbija (različit rang), a CodeGen ga ne sme tiho prevesti ni ako stigne.
    /// </summary>
    [Fact]
    public void Emit_Rank2ArrayWithConstructor_ShouldReportCodeGenUnsupported()
    {
        // Arrange
        var initializer = Constructor(FortranType.Integer, Int(1), Int(2));
        var variable = Local("a", FortranType.Integer.WithDims(Range(1, 2), Range(1, 1)), initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        diagnostic.Severity.ShouldBe(Severity.Unsupported);
        cpp.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer, parameter :: a(2) = [1, 2]
    /// </code>
    /// </summary>
    [Fact]
    public void Emit_ArrayParameterWithConstructor_ShouldReportCodeGenUnsupported()
    {
        // Arrange
        var initializer = Constructor(FortranType.Integer, Int(1), Int(2));
        var constant = Constant("a", FortranType.Integer.WithDims(Range(1, 2)), initializer, 0L);

        // Act
        var cpp = Emit(constant);

        // Assert
        _diagnostics.ShouldHaveSingleItem().Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        cpp.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer :: a(3) = [[1, 2], 3]
    /// </code>
    /// Ugnežđen niz Fortran razmotava, a CodeGen to ne radi.
    /// </summary>
    [Fact]
    public void Emit_ConstructorWithArrayValue_ShouldReportCodeGenUnsupportedAtValue()
    {
        // Arrange
        var inner = new ArrayConstructor([Int(1), Int(2)], L(3));
        _builder.SetType(inner, FortranType.Integer.WithDims(Range(1, 2)));
        var initializer = Constructor(FortranType.Integer, inner, Int(3));
        var variable = Local("a", FortranType.Integer.WithDims(Range(1, 3)), initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        diagnostic.Span.ShouldBe(inner.Span);
        cpp.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer :: a(2) = [1, 2] + 1
    /// </code>
    /// Inicijalizator koji je niz, a nije konstruktor, je operacija nad celim nizom.
    /// </summary>
    [Fact]
    public void Emit_ArrayWithArrayExpressionInitializer_ShouldReportCodeGenUnsupported()
    {
        // Arrange
        var constructor = Constructor(FortranType.Integer, Int(1), Int(2));
        var one = Int(1);
        var initializer = new BinaryExpr(BinaryOp.Add, constructor, one, L(2));
        _builder.SetType(one, FortranType.Integer)
            .SetType(initializer, FortranType.Integer.WithDims(Range(1, 2)));
        var variable = Local("a", FortranType.Integer.WithDims(Range(1, 2)), initializer);

        // Act
        var cpp = Emit(variable);

        // Assert
        _diagnostics.ShouldHaveSingleItem().Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        cpp.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// integer, parameter :: a(3) = 0
    /// </code>
    /// </summary>
    [Fact]
    public void Emit_ArrayParameter_ShouldReportCodeGenUnsupported()
    {
        // Arrange
        var constant = Constant("a", FortranType.Integer.WithDims(Range(1, 3)), Int(0), 0L);

        // Act
        Emit(constant);

        // Assert
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        diagnostic.Severity.ShouldBe(Severity.Unsupported);
    }

    // ---------------------------------------------------------------------
    // Format
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// integer :: a
    /// </code>
    /// unutar <c>int main()</c>. Uvlačenje je posao CppWriter-a (jedan tab po nivou,
    /// odluka od 2026-12-01), pa emiter ne dodaje svoje razmake ni prazne linije.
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
    /// Deklaracije iz uzorka <c>samples/free-form/07_tipovi.f90</c>:
    /// <code>
    /// integer, parameter :: n = 3
    /// real(8) :: x, y
    /// real :: r
    /// double precision :: d
    /// character(len=20) :: ime
    /// logical :: ok
    /// </code>
    /// <c>real(8)</c> SemanticAnalyzer predaje kao DOUBLE PRECISION (FortranType nema kind).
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
