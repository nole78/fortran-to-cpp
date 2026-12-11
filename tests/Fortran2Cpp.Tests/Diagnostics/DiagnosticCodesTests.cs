using System.Reflection;
using Fortran2Cpp.Core.Diagnostics;
using Shouldly;

namespace Fortran2Cpp.Tests.Diagnostics;

/// <summary>
/// A code's title is the <c>[Description]</c> on the constant in <c>DiagnosticCodes</c> (issue #79,
/// <c>docs/decisions.md</c>, "Readable output and <c>explain</c>"). A new code without a title fails the test.
/// </summary>
public sealed class DiagnosticCodesTests
{
    private static readonly string[] ConstantCodes = typeof(DiagnosticCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToArray();

    public static TheoryData<string> ConstantNames() =>
        new(typeof(DiagnosticCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .Select(f => f.Name));

    [Theory]
    [MemberData(nameof(ConstantNames))]
    public void Description_EveryConstant_ShouldNotBeBlank(string constantName)
    {
        // Arrange
        var field = typeof(DiagnosticCodes).GetField(constantName)!;

        // Act
        var description = field.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description;

        // Assert
        description.ShouldNotBeNullOrWhiteSpace($"{constantName} nema [Description]");
    }

    [Fact]
    public void All_Always_ShouldContainEveryConstantExactlyOnce()
    {
        // Act
        var codes = DiagnosticCodes.All().Select(e => e.Code).ToArray();

        // Assert
        codes.ShouldBe(ConstantCodes.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void All_Always_ShouldBeSortedByCode()
    {
        // Act
        var codes = DiagnosticCodes.All().Select(e => e.Code).ToArray();

        // Assert
        codes.ShouldBe(codes.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void All_Always_ShouldNotHaveBlankTitles()
    {
        // Act
        var all = DiagnosticCodes.All();

        // Assert
        all.ShouldAllBe(e => !string.IsNullOrWhiteSpace(e.Title));
    }

    [Theory]
    [InlineData("F2C3003", "Unsupported array shape or section")]
    [InlineData("f2c3003", "Unsupported array shape or section")]
    public void TryGetTitle_KnownCode_ShouldReturnTitleRegardlessOfCase(string code, string expected)
    {
        // Act
        var found = DiagnosticCodes.TryGetTitle(code, out var title);

        // Assert
        found.ShouldBeTrue();
        title.ShouldBe(expected);
    }

    [Fact]
    public void TryGetTitle_UnknownCode_ShouldReturnFalse()
    {
        // Act
        var found = DiagnosticCodes.TryGetTitle("F2C0000", out var title);

        // Assert
        found.ShouldBeFalse();
        title.ShouldBeEmpty();
    }
}
