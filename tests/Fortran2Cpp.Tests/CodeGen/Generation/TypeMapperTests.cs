using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Generation;

public class TypeMapperTests
{
    private static SourceSpan L(int line) => new("test.f90", line, 1, line, 1);

    /// <summary>Jedna dimenzija 1:upper.</summary>
    private static ArrayDim Dim(int upper, int line = 1) =>
        new(new IntLiteral(1, "1", L(line)), new IntLiteral(upper, upper.ToString(), L(line)));

    [Theory]
    [InlineData(BaseType.Integer, "int")]
    [InlineData(BaseType.Real, "float")]
    [InlineData(BaseType.DoublePrecision, "double")]
    [InlineData(BaseType.Logical, "bool")]
    public void ToCppType_ScalarType_ShouldMapToCppType(BaseType baseType, string expected)
    {
        // Arrange
        var type = new FortranType(baseType, []);

        // Act
        var cpp = TypeMapper.ToCppType(type);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>character(len=5) :: s</code>
    /// </summary>
    [Fact]
    public void ToCppType_CharacterWithLength_ShouldBeFixedString()
    {
        // Arrange
        var type = FortranType.Character(5);

        // Act
        var cpp = TypeMapper.ToCppType(type);

        // Assert
        cpp.ShouldBe("FixedString");
    }

    /// <summary>
    /// <code>character(len=*) :: s</code>
    /// </summary>
    [Fact]
    public void ToCppType_CharacterAssumedLength_ShouldBeFixedString()
    {
        // Arrange
        var type = FortranType.Character(null);

        // Act
        var cpp = TypeMapper.ToCppType(type);

        // Assert
        cpp.ShouldBe("FixedString");
    }

    [Theory]
    [InlineData(BaseType.Integer)]
    [InlineData(BaseType.Real)]
    [InlineData(BaseType.DoublePrecision)]
    [InlineData(BaseType.Logical)]
    public void ToCppType_NonCharacterWithCharLength_ShouldIgnoreLength(BaseType baseType)
    {
        // Arrange
        var withLength = new FortranType(baseType, [], CharLength: 5);
        var withoutLength = new FortranType(baseType, []);

        // Act
        var cpp = TypeMapper.ToCppType(withLength);

        // Assert
        cpp.ShouldNotBe("FixedString");
        cpp.ShouldBe(TypeMapper.ToCppType(withoutLength));
    }

    [Theory]
    [InlineData(BaseType.Integer, "Array<int, 1>")]
    [InlineData(BaseType.Real, "Array<float, 1>")]
    [InlineData(BaseType.DoublePrecision, "Array<double, 1>")]
    [InlineData(BaseType.Logical, "Array<bool, 1>")]
    public void ToCppType_OneDimensionalArray_ShouldBeArrayWithRankOne(BaseType baseType, string expected)
    {
        // Arrange
        var type = new FortranType(baseType, []).WithDims(Dim(3));

        // Act
        var cpp = TypeMapper.ToCppType(type);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>real :: m(2, 3)</code>
    /// </summary>
    [Fact]
    public void ToCppType_TwoDimensionalArray_ShouldBeArrayWithRankTwo()
    {
        // Arrange
        var type = FortranType.Real.WithDims(Dim(2), Dim(3));

        // Act
        var cpp = TypeMapper.ToCppType(type);

        // Assert
        cpp.ShouldBe("Array<float, 2>");
    }

    /// <summary>
    /// <code>real :: a(3)</code> i <code>real :: b(100)</code>
    /// </summary>
    [Fact]
    public void ToCppType_ArraysOfDifferentSizeAndSameRank_ShouldMapEqually()
    {
        // Arrange
        var small = FortranType.Real.WithDims(Dim(3));
        var large = FortranType.Real.WithDims(Dim(100));

        // Act
        var smallCpp = TypeMapper.ToCppType(small);
        var largeCpp = TypeMapper.ToCppType(large);

        // Assert
        smallCpp.ShouldBe(largeCpp);
    }

    /// <summary>
    /// <code>character(len=3) :: names(2)</code>
    /// </summary>
    [Fact]
    public void ToCppType_CharacterArray_ShouldBeArrayOfFixedString()
    {
        // Arrange
        var type = FortranType.Character(3).WithDims(Dim(2));

        // Act
        var cpp = TypeMapper.ToCppType(type);

        // Assert
        cpp.ShouldBe("Array<FixedString, 1>");
    }

    /// <summary>
    /// <code>character(len=*) :: names(2)</code>
    /// </summary>
    [Fact]
    public void ToCppType_AssumedLengthCharacterArray_ShouldBeArrayOfFixedString()
    {
        // Arrange
        var type = FortranType.Character(null).WithDims(Dim(2));

        // Act
        var cpp = TypeMapper.ToCppType(type);

        // Assert
        cpp.ShouldBe("Array<FixedString, 1>");
    }

    [Fact]
    public void ToCppType_ElementTypeOfArray_ShouldMapToScalarType()
    {
        // Arrange
        var array = FortranType.Integer.WithDims(Dim(3), Dim(3));

        // Act
        var cpp = TypeMapper.ToCppType(array.ElementType);

        // Assert
        cpp.ShouldBe("int");
    }

    [Theory]
    [InlineData(BaseType.Integer)]
    [InlineData(BaseType.Real)]
    [InlineData(BaseType.DoublePrecision)]
    [InlineData(BaseType.Logical)]
    [InlineData(BaseType.Character)]
    public void ToCppType_AnyArray_ShouldNotLeakDimensionsObjectIntoOutput(BaseType baseType)
    {
        // Arrange
        var type = new FortranType(baseType, [], baseType == BaseType.Character ? 3 : null).WithDims(Dim(4));

        // Act
        var cpp = TypeMapper.ToCppType(type);

        // Assert
        cpp.ShouldNotContain("ImmutableArray");
        cpp.ShouldNotContain("ArrayDim");
    }

    [Fact]
    public void ToCppType_UndefinedBaseType_ShouldThrowInsteadOfEmittingWrongCode()
    {
        // Arrange
        var type = new FortranType((BaseType)999, []);

        // Act
        var act = () => TypeMapper.ToCppType(type);

        // Assert
        Should.Throw<NotSupportedException>(act);
    }
}
