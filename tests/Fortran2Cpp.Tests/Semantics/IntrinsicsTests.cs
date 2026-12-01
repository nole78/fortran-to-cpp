using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Semantics;

public class IntrinsicsAndChecksTests
{
    private static DiagnosticBag Analyze(string source)
    {
        var tree = TestParser.ParseOk(source, p => p.compilationUnit());
        var diag = new DiagnosticBag();
        var ast = (CompilationUnit)new AstBuilder("<test>", diag).Visit(tree);
        new SemanticAnalyzer(diag).Analyze(ast);
        return diag;
    }

    private static bool Has(DiagnosticBag d, string code) => d.Any(x => x.Code == code);

    [Theory]
    [InlineData("mod", 2, BaseType.Integer)]
    //[InlineData("abs", 1, BaseType.Integer)]
    //[InlineData("max", 3, BaseType.Integer)]
    public void Resolve_IntegerArguments_ReturnsExpectedBase(string name, int count, BaseType expected)
    {
        // Arrange
        var args = Enumerable.Repeat(FortranType.Integer, count).ToList();

        // Act
        var result = Intrinsics.Resolve(name, args);

        // Assert
        result.Error.ShouldBeNull();
        result.Type!.Base.ShouldBe(expected);
    }

    /*[Fact]
    public void Resolve_SqrtOfInteger_ReturnsError()
    {
        // Arrange + Act
        var result = Intrinsics.Resolve("sqrt", [FortranType.Integer]);

        // Assert
        result.Error.ShouldNotBeNull();
    }

    [Fact]
    public void Resolve_MixedMax_PromotesToWidest()
    {
        // Arrange + Act
        var result = Intrinsics.Resolve("max", [FortranType.Integer, FortranType.Double]);

        // Assert
        result.Type!.Base.ShouldBe(BaseType.DoublePrecision);
    }*/

    [Fact]
    public void Resolve_WrongArgCount_IsCountError()
    {
        // Arrange + Act
        var result = Intrinsics.Resolve("mod", [FortranType.Integer]);

        // Assert
        result.IsCountError.ShouldBeTrue();
    }

    /*[Fact]
    public void Analyze_SqrtOfInteger_ReportsF2C2006()
    {
        // Arrange
        const string src = "program p\ninteger :: k\nx = sqrt(k)\nend program p";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.TypeMismatch).ShouldBeTrue();
    }*/

    /// <summary><c>x = 1</c> za dummy sa intent(in).</summary>
    [Fact]
    public void Analyze_AssignToIntentIn_ReportsF2C2008()
    {
        // Arrange
        const string src = "subroutine s(a)\ninteger, intent(in) :: a\na = 1\nend subroutine s";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.AssignToIntentIn).ShouldBeTrue();
    }

    [Fact]
    public void Analyze_AssignToIntentOut_IsAllowed()
    {
        // Arrange
        const string src = "subroutine s(a)\ninteger, intent(out) :: a\na = 1\nend subroutine s";

        // Act + Assert
        Analyze(src).HasErrors.ShouldBeFalse();
    }

    [Fact]
    public void Analyze_ReadIntoParameter_ReportsF2C2004()
    {
        // Arrange
        const string src = "program p\ninteger, parameter :: n = 1\nread *, n\nend program p";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.AssignToParameter).ShouldBeTrue();
    }

    [Fact]
    public void Analyze_DoVariableIsIntentIn_ReportsF2C2008()
    {
        // Arrange
        const string src = "subroutine s(i)\ninteger, intent(in) :: i\ndo i = 1, 3\nend do\nend subroutine s";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.AssignToIntentIn).ShouldBeTrue();
    }

    [Fact]
    public void Analyze_ExitOutsideLoop_ReportsF2C2009()
    {
        // Arrange
        const string src = "program p\nexit\nend program p";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.ExitOutsideLoop).ShouldBeTrue();
    }

    [Fact]
    public void Analyze_ExitInsideLoopNestedInIf_IsAllowed()
    {
        // Arrange
        const string src = "program p\ndo\nif (.true.) then\nexit\nend if\nend do\nend program p";

        // Act + Assert
        Analyze(src).HasErrors.ShouldBeFalse();
    }

    [Fact]
    public void Analyze_StopWithRealCode_ReportsF2C2006()
    {
        // Arrange
        const string src = "program p\nstop 1.5\nend program p";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.TypeMismatch).ShouldBeTrue();
    }

    [Fact]
    public void Analyze_ArraysOfDifferentRank_ReportsF2C2006()
    {
        // Arrange
        const string src = "program p\nreal :: a(3), b(3, 3), c(3)\nc = a + b\nend program p";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.TypeMismatch).ShouldBeTrue();
    }
}
