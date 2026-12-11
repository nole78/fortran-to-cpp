using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.Semantics;

/// <summary>
/// Tests for TypeConversions: the base type conversion table must follow gfortran 14.2
/// (decision from 2026-12-02, CodeGen declarations, #6–#8). Every row was checked with gfortran:
/// Invalid is "Cannot convert ...", and integer ↔ logical passes with "Extension: ConversionKind ...".
/// </summary>
public class TypeConversionsTests
{
    /// <summary>
    /// <code>
    /// integer :: i = 2.7          ! LossyCast
    /// real :: x = 1               ! Cast
    /// logical :: ok = 2           ! Implicit
    /// real :: x = .true.          ! Invalid
    /// </code>
    /// and the other pairs, one row for each cell of the 5 × 5 table.
    /// </summary>
    [Theory]
    // variable INTEGER
    [InlineData(BaseType.Integer, BaseType.Integer, ConversionKind.Same)]
    [InlineData(BaseType.Integer, BaseType.Real, ConversionKind.LossyCast)]
    [InlineData(BaseType.Integer, BaseType.DoublePrecision, ConversionKind.LossyCast)]
    [InlineData(BaseType.Integer, BaseType.Logical, ConversionKind.Implicit)]
    [InlineData(BaseType.Integer, BaseType.Character, ConversionKind.Invalid)]
    // variable REAL
    [InlineData(BaseType.Real, BaseType.Integer, ConversionKind.Cast)]
    [InlineData(BaseType.Real, BaseType.Real, ConversionKind.Same)]
    [InlineData(BaseType.Real, BaseType.DoublePrecision, ConversionKind.Cast)]
    [InlineData(BaseType.Real, BaseType.Logical, ConversionKind.Invalid)]
    [InlineData(BaseType.Real, BaseType.Character, ConversionKind.Invalid)]
    // variable DOUBLE PRECISION
    [InlineData(BaseType.DoublePrecision, BaseType.Integer, ConversionKind.Cast)]
    [InlineData(BaseType.DoublePrecision, BaseType.Real, ConversionKind.Cast)]
    [InlineData(BaseType.DoublePrecision, BaseType.DoublePrecision, ConversionKind.Same)]
    [InlineData(BaseType.DoublePrecision, BaseType.Logical, ConversionKind.Invalid)]
    [InlineData(BaseType.DoublePrecision, BaseType.Character, ConversionKind.Invalid)]
    // variable LOGICAL
    [InlineData(BaseType.Logical, BaseType.Integer, ConversionKind.Implicit)]
    [InlineData(BaseType.Logical, BaseType.Real, ConversionKind.Invalid)]
    [InlineData(BaseType.Logical, BaseType.DoublePrecision, ConversionKind.Invalid)]
    [InlineData(BaseType.Logical, BaseType.Logical, ConversionKind.Same)]
    [InlineData(BaseType.Logical, BaseType.Character, ConversionKind.Invalid)]
    // variable CHARACTER
    [InlineData(BaseType.Character, BaseType.Integer, ConversionKind.Invalid)]
    [InlineData(BaseType.Character, BaseType.Real, ConversionKind.Invalid)]
    [InlineData(BaseType.Character, BaseType.DoublePrecision, ConversionKind.Invalid)]
    [InlineData(BaseType.Character, BaseType.Logical, ConversionKind.Invalid)]
    [InlineData(BaseType.Character, BaseType.Character, ConversionKind.Same)]
    public void Get_TypePair_ShouldMatchGfortran(BaseType target, BaseType source, ConversionKind expected)
    {
        // Arrange

        // Act
        var conversion = TypeConversions.Get(target, source);

        // Assert
        conversion.ShouldBe(expected);
    }

    public static TheoryData<BaseType, BaseType> AllPairs()
    {
        var data = new TheoryData<BaseType, BaseType>();
        foreach (var target in Enum.GetValues<BaseType>())
            foreach (var source in Enum.GetValues<BaseType>())
                data.Add(target, source);
        return data;
    }

    /// <summary>
    /// Goes through every enum value, so it fails as soon as <see cref="BaseType"/> is extended
    /// (e.g. <c>Complex</c>) and the table is not.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllPairs))]
    public void Get_AnyBaseTypePair_ShouldBeDefined(BaseType target, BaseType source)
    {
        // Arrange

        // Act
        var act = () => TypeConversions.Get(target, source);

        // Assert
        act.ShouldNotThrow();
    }

    /// <summary>
    /// <code>
    /// real :: x = .true.      ! not allowed
    /// logical :: ok = 2       ! allowed (extension)
    /// integer :: i = 2.7      ! allowed, with a warning
    /// </code>
    /// </summary>
    [Theory]
    [InlineData(BaseType.Real, BaseType.Logical, false)]
    [InlineData(BaseType.Character, BaseType.Integer, false)]
    [InlineData(BaseType.Logical, BaseType.Integer, true)]
    [InlineData(BaseType.Integer, BaseType.Real, true)]
    [InlineData(BaseType.Character, BaseType.Character, true)]
    public void IsAllowed_TypePair_ShouldBeFalseOnlyForInvalid(BaseType target, BaseType source, bool expected)
    {
        // Arrange

        // Act
        var allowed = TypeConversions.IsAllowed(target, source);

        // Assert
        allowed.ShouldBe(expected);
    }
}
