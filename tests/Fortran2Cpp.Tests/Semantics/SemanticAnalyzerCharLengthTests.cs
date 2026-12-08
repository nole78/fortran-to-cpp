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

    /// <summary>
    /// Vrednost string <c>PARAMETER</c>-a je dopunjena razmacima ili odsečena na dužinu, a za <c>len=*</c>
    /// dužina je dužina vrednosti (u bajtovima, kao gfortran).
    /// </summary>
    [Theory]
    [InlineData("character(len=2), parameter :: t = 'ab'", "ab", 2)]
    [InlineData("character(len=4), parameter :: t = 'ab'", "ab  ", 4)]
    [InlineData("character(len=1), parameter :: t = 'ab'", "a", 1)]
    [InlineData("character(len=*), parameter :: t = 'abc'", "abc", 3)]
    [InlineData("character(len=*), parameter :: t = ''", "", 0)]
    [InlineData("character(len=*), parameter :: t = 'ab' // 'cd'", "abcd", 4)]
    [InlineData("character(len=*), parameter :: t = 'č'", "č", 2)]
    public void Analyze_StringParameter_ShouldStoreValueAndLength(string declaration, string value, long length)
    {
        // Arrange
        var source = $"program p\n{declaration}\nend program p";

        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        var symbol = result.Model!.Units[0].Lookup("t")!;
        symbol.ConstantValue.ShouldBe(value);
        symbol.Type.CharLength.ShouldBe(length);
    }

    /// <summary>Konstanta u drugoj konstanti nosi razmake do svoje dužine.</summary>
    [Fact]
    public void Analyze_ConcatOfStringParameters_ShouldKeepPadding()
    {
        // Arrange
        var source = "program p\ncharacter(len=3), parameter :: a = 'x'\n"
            + "character(len=*), parameter :: b = a // '|'\nend program p";

        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        result.Diagnostics.ShouldBeEmpty();
        result.Model!.Units[0].Lookup("b")!.ConstantValue.ShouldBe("x  |");
    }

    /// <summary>Konstanta pogrešnog tipa ostaje greška i kad analizator ume da je izračuna.</summary>
    [Theory]
    [InlineData("integer, parameter :: t = 'ab'")]
    [InlineData("character(len=2), parameter :: t = 5")]
    [InlineData("character(len=*), parameter :: t = 5")]
    public void Analyze_ParameterOfWrongType_ShouldReportTypeMismatch(string declaration)
    {
        // Arrange
        var source = $"program p\n{declaration}\nend program p";

        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        var diagnostic = result.Diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.TypeMismatch);
        diagnostic.Severity.ShouldBe(Severity.Error);
    }

    /// <summary>
    /// <c>len=*</c> smeju dummy argument i <c>PARAMETER</c>. Na lokalnoj promenljivoj je to greška korisnika,
    /// a ne interna greška alata.
    /// </summary>
    [Theory]
    [InlineData("program p\ncharacter(len=*) :: s\nend program p")]
    [InlineData("program p\ncharacter(*) :: s(3)\nend program p")]
    [InlineData("program p\ncontains\nsubroutine q\ncharacter(len=*) :: s\nend subroutine q\nend program p")]
    public void Analyze_AssumedLengthLocal_ShouldReportError(string source)
    {
        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        var diagnostic = result.Diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.TypeMismatch);
        diagnostic.Severity.ShouldBe(Severity.Error);
    }

    [Fact]
    public void Analyze_AssumedLengthDummy_ShouldNotReport()
    {
        // Arrange
        var source = "program p\ncontains\nsubroutine q(s)\ncharacter(len=*) :: s\nend subroutine q\nend program p";

        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        result.Diagnostics.ShouldBeEmpty();
    }
}
