using FortranTranspiler = Fortran2Cpp.Core.Transpiler;
using Fortran2Cpp.Core.Diagnostics;
using Shouldly;

namespace Fortran2Cpp.Tests.Semantics;

/// <summary>Dužina <c>CHARACTER</c>-a zadata konstantnim izrazom, a ne samo brojem.</summary>
public class SemanticAnalyzerCharLengthTests
{
    [Theory]
    [InlineData("character(len=n) :: s", 5)]
    [InlineData("character(n) :: s", 5)]
    [InlineData("character(len=n*2+1) :: s", 11)]
    [InlineData("character(len=(n)) :: s", 5)]
    [InlineData("character(len=n-8) :: s", 0)] // negativna dužina je 0, kao u gfortranu
    public void Analyze_ConstantCharacterLength_ShouldStoreValue(string declaration, long expected)
    {
        // Arrange
        var source = $"program p\ninteger, parameter :: n = 5\n{declaration}\nend program p";

        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        result.Model!.Units[0].Lookup("s")!.Type.CharLength.ShouldBe(expected);
    }

    [Fact]
    public void Analyze_HostConstantAsLength_ShouldStoreValue()
    {
        // Arrange
        var source = "program p\ninteger, parameter :: n = 3\ncontains\n"
            + "subroutine q\ncharacter(len=n) :: s\ns = 'a'\nend subroutine q\nend program p";

        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        result.Model!.Units[0].Internal[0].Lookup("s")!.Type.CharLength.ShouldBe(3);
    }

    /// <summary>Dužina poznata tek u toku rada je ispravan Fortran koji alat ne podržava.</summary>
    [Theory]
    [InlineData("integer :: n\ncharacter(len=n) :: s")]
    [InlineData("character(len=m) :: s")]
    public void Analyze_NonConstantCharacterLength_ShouldReportUnsupported(string declarations)
    {
        // Arrange
        var source = $"program p\ncontains\nsubroutine q(m)\ninteger :: m\n{declarations}\nend subroutine q\nend program p";

        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        var diagnostic = result.Diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.UnsupportedKind);
        diagnostic.Severity.ShouldBe(Severity.Unsupported);
    }

    [Fact]
    public void Analyze_NonIntegerCharacterLength_ShouldReportTypeMismatch()
    {
        // Arrange
        var source = "program p\ncharacter(len=2.5) :: s\nend program p";

        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        var diagnostic = result.Diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.TypeMismatch);
        diagnostic.Severity.ShouldBe(Severity.Error);
    }
}
