using FortranTranspiler = Fortran2Cpp.Core.Transpiler;
using Fortran2Cpp.Core.Diagnostics;
using Shouldly;

namespace Fortran2Cpp.Tests.Semantics;

/// <summary>Issue #17: what the front end rejects for procedures, so it does not reach CodeGen.</summary>
public class SemanticAnalyzerProcedureTests
{
    /// <summary>
    /// CONTAINS in a subroutine or function (external or internal) is unsupported (contract #12), not a syntax
    /// error and not silently dropped.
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
    /// An unsupported construct in an internal procedure is reported just as in the program. Otherwise the <c>save</c>
    /// attribute would be silently lost, and the variable would not keep its value.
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
    /// <c>f = n * f(n - 1)</c> inside function <c>f</c> without <c>result(...)</c> is not valid Fortran (the name is
    /// the result variable), and the generated C++ would not compile.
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
