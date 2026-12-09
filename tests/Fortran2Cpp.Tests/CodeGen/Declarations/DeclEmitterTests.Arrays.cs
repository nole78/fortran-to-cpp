using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Declarations;

// Nizovi i konstruktor niza kao inicijalizator (#16).
public partial class DeclEmitterTests
{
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
}
