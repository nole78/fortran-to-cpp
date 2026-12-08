using FortranTranspiler = Fortran2Cpp.Core.Transpiler;
using Fortran2Cpp.Core.Diagnostics;
using Shouldly;

namespace Fortran2Cpp.Tests.Semantics;

/// <summary>Issue #17: šta front-end odbija kod procedura, da ne bi stiglo do CodeGen-a.</summary>
public class SemanticAnalyzerProcedureTests
{
    /// <summary>
    /// CONTAINS u potprogramu i funkciji (eksternoj i internoj) je nepodržan (ugovor #12), a ne sintaksna
    /// greška i ne tiho odbačen.
    /// </summary>
    [Theory]
    [InlineData("program p\nend program p\nsubroutine s\ncontains\nsubroutine t\nend subroutine t\nend subroutine s")]
    [InlineData("program p\nend program p\nfunction f()\nf = 1\ncontains\nsubroutine t\nend subroutine t\nend function f")]
    [InlineData("program p\ncontains\nsubroutine s\ncontains\nsubroutine t\nend subroutine t\nend subroutine s\nend program p")]
    public void Analyze_ContainsInProcedure_ShouldReportUnsupported(string source)
    {
        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        var diagnostic = result.Diagnostics.Where(d => d.Severity != Severity.Info).ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.UnsupportedStatement);
        diagnostic.Severity.ShouldBe(Severity.Unsupported);
    }

    /// <summary>
    /// Nepodržan konstrukt u internoj proceduri se prijavljuje kao i u programu. Atribut <c>save</c> bi se
    /// inače tiho izgubio, a promenljiva ne bi čuvala vrednost.
    /// </summary>
    [Theory]
    [InlineData("integer, save :: n")]
    [InlineData("integer :: n\nsave n")]
    public void Analyze_SaveInInternalProcedure_ShouldReportUnsupported(string declaration)
    {
        // Arrange
        var source = $"program p\ncontains\nsubroutine s\n{declaration}\nn = 1\nend subroutine s\nend program p";

        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        result.Diagnostics.ShouldContain(d =>
            d.Code == DiagnosticCodes.UnsupportedStatement && d.Severity == Severity.Unsupported);
    }

    /// <summary>
    /// <c>f = n * f(n - 1)</c> unutar funkcije <c>f</c> bez <c>result(...)</c> nije ispravan Fortran (ime je
    /// promenljiva rezultata), a generisani C++ se ne bi kompajlirao.
    /// </summary>
    [Fact]
    public void Analyze_DirectRecursionWithoutResult_ShouldReportError()
    {
        // Arrange
        var source = "program p\ncontains\nrecursive integer function f(n)\ninteger :: n\n"
            + "f = 1\nif (n > 1) f = n * f(n - 1)\nend function f\nend program p";

        // Act
        var result = FortranTranspiler.Analyze(source, "test.f90");

        // Assert
        var diagnostic = result.Diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.TypeMismatch);
        diagnostic.Severity.ShouldBe(Severity.Error);
    }
}
