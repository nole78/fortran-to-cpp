using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Declarations;

// Arrays and an array constructor as an initializer (#16).
public partial class DeclEmitterTests
{
    // ---------------------------------------------------------------------
    // Arrays (#16, decision "Arrays in CodeGen" #1)
    // ---------------------------------------------------------------------

    /// <summary>A bound as in the SemanticAnalyzer: a literal, or a unary minus over a literal, with a type and a value.</summary>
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

    /// <summary>The name of a PARAMETER used in an array bound.</summary>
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
    /// All lower bounds are 1, so the short form is used. The SemanticAnalyzer passes <c>real(8)</c> as DOUBLE PRECISION.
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
    /// One lower bound is not 1, so all dimensions go as <c>Bounds</c>.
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
    /// The bound is an expression from the model and is translated like any expression, so the constant name stays.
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
    /// integer, parameter :: n = 0        ! or n = 1
    /// integer :: a(n:5)
    /// </code>
    /// Whether the lower bound is 1 is decided by its value, not by the form of the expression.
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
    /// Every element must know its length, so a string array always has the <c>Bounds</c> form and an initial value.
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
    /// The scalar is the initial value of all elements and is converted as for a scalar.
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
    // An array constructor as an initializer (#16). [ ] and (/ /) give the same AST node, so both forms
    // are checked by TranspilerTests and E2E.
    // ---------------------------------------------------------------------

    /// <summary>An array constructor as the SemanticAnalyzer passes it: the type of every value and an array of rank 1.</summary>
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
        // logical :: a(2) = [2, 0]   (int → bool is "narrowing" in a C++ list, so a cast is needed)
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
    /// Every value is converted to the element type as for a scalar.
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
    /// The element gets the array's length (3), not the literal's length (2).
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
    /// The analyzer rejects this (different rank), and CodeGen must not translate it silently even if it arrives.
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
    /// Fortran flattens a nested array, and CodeGen does not.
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
    /// An initializer that is an array but not a constructor is an operation on the whole array.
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
