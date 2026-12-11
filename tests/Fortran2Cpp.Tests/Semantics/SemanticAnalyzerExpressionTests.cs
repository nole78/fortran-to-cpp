using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Semantics;

public class SemanticAnalyzerExpressionTests
{
    private static (SemanticModel Model, DiagnosticBag Diag, CompilationUnit Ast) Analyze(string source)
    {
        var tree = TestParser.ParseOk(source, p => p.compilationUnit());
        var diag = new DiagnosticBag();
        var ast = (CompilationUnit)new AstBuilder("<test>", diag).Visit(tree);
        var model = new SemanticAnalyzer(diag).Analyze(ast);
        return (model, diag, ast);
    }

    /// <summary>The right-hand side of the first assignment in the main program.</summary>
    private static Expr FirstValue(CompilationUnit ast) =>
        ast.Units[0].Body.OfType<Assignment>().First().Value;

    private static bool Has(DiagnosticBag d, string code) => d.Any(x => x.Code == code);

    /// <summary>Literali: 1 → integer, 1.0 → real, 1.0d0 → double, .true. → logical, 'ab' → character(2).</summary>
    [Theory]
    [InlineData("1", BaseType.Integer)]
    [InlineData("1.5", BaseType.Real)]
    [InlineData("1.5d0", BaseType.DoublePrecision)]
    [InlineData(".true.", BaseType.Logical)]
    [InlineData("'ab'", BaseType.Character)]
    public void Analyze_Literal_HasExpectedType(string literal, BaseType expected)
    {
        // Arrange
        var src = $"program p\nx = {literal}\nend program p";

        // Act
        var (model, _, ast) = Analyze(src);

        // Assert
        model.GetType(FirstValue(ast)).Base.ShouldBe(expected);
    }

    /// <summary>Promocija: integer + real → real; real + double → double; integer * integer → integer.</summary>
    [Theory]
    [InlineData("1 + 2.5", BaseType.Real)]
    [InlineData("1.5 + 2.5d0", BaseType.DoublePrecision)]
    [InlineData("2 * 3", BaseType.Integer)]
    [InlineData("2 ** 3", BaseType.Integer)]
    [InlineData("2.0 / 4", BaseType.Real)]
    public void Analyze_ArithmeticPromotion_PicksWiderType(string expr, BaseType expected)
    {
        // Arrange
        var src = $"program p\nx = {expr}\nend program p";

        // Act
        var (model, diag, ast) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        model.GetType(FirstValue(ast)).Base.ShouldBe(expected);
    }

    /// <summary>Relational and logical operators give logical.</summary>
    [Theory]
    [InlineData("1 < 2")]
    [InlineData("1.0 >= 2")]
    [InlineData(".true. .and. .false.")]
    [InlineData(".not. (1 == 1)")]
    public void Analyze_RelationalAndLogical_AreLogical(string expr)
    {
        // Arrange
        var src = $"program p\nlogical :: t\nt = {expr}\nend program p";

        // Act
        var (model, diag, ast) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        model.GetType(FirstValue(ast)).Base.ShouldBe(BaseType.Logical);
    }

    /// <summary>Every subexpression has a type, including parentheses and operands.</summary>
    [Fact]
    public void Analyze_NestedExpression_EverySubexpressionHasType()
    {
        // Arrange
        const string src = "program p\nreal :: x\nx = (1 + 2) * 3.0\nend program p";

        // Act
        var (model, _, ast) = Analyze(src);

        // Assert
        var mul = (BinaryExpr)FirstValue(ast);
        var paren = (ParenExpr)mul.Left;
        model.GetType(mul).Base.ShouldBe(BaseType.Real);
        model.GetType(paren).Base.ShouldBe(BaseType.Integer);
        model.GetType(paren.Inner).Base.ShouldBe(BaseType.Integer);
        model.GetType(mul.Right).Base.ShouldBe(BaseType.Real);
    }

    /// <summary>An array in an expression keeps its rank: array + scalar is an array.</summary>
    [Fact]
    public void Analyze_ArrayPlusScalar_IsArray()
    {
        // Arrange
        const string src = "program p\nreal :: a(3), b(3)\nb = a + 1.0\nend program p";

        // Act
        var (model, diag, ast) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        model.GetType(FirstValue(ast)).Rank.ShouldBe(1);
    }

    /// <summary>a(i) where a is an array → ArrayElement, the element type.</summary>
    [Fact]
    public void Analyze_ArrayAccess_IsArrayElement()
    {
        // Arrange
        const string src = "program p\nreal :: a(5)\ninteger :: i\nx = a(i)\nend program p";

        // Act
        var (model, diag, ast) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        var call = (NameOrCall)FirstValue(ast);
        model.GetNameOrCallKind(call).ShouldBe(NameOrCallKind.ArrayElement);
        model.GetType(call).IsArray.ShouldBeFalse();
        model.GetType(call).Base.ShouldBe(BaseType.Real);
    }

    /// <summary>f(x) where f is a function from the file → FunctionCall, the type is the result type.</summary>
    [Fact]
    public void Analyze_FunctionCall_IsFunctionCallWithResultType()
    {
        // Arrange
        const string src =
            "program p\nreal(8) :: y\ny = f(2.0d0)\ncontains\nreal(8) function f(x)\nreal(8) :: x\nf = x * 2\nend function f\nend program p";

        // Act
        var (model, diag, ast) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        var call = (NameOrCall)FirstValue(ast);
        model.GetNameOrCallKind(call).ShouldBe(NameOrCallKind.FunctionCall);
        model.GetType(call).Base.ShouldBe(BaseType.DoublePrecision);
        model.GetSymbol(call).ShouldBeOfType<UnitSymbol>();
    }

    /// <summary>The intrinsic mod(i, 2) is a call without a symbol, and the type is integer.</summary>
    [Fact]
    public void Analyze_IntrinsicMod_IsFunctionCallWithoutSymbol()
    {
        // Arrange
        const string src = "program p\ninteger :: i\nk = mod(i, 2)\nend program p";

        // Act
        var (model, diag, ast) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        diag.HasUnsupported.ShouldBeFalse();
        var call = (NameOrCall)FirstValue(ast);
        model.GetNameOrCallKind(call).ShouldBe(NameOrCallKind.IntrinsicCall);
        model.GetSymbol(call).ShouldBeNull();
        model.GetType(call).Base.ShouldBe(BaseType.Integer);
    }

    /// <summary>An unknown function is not an error that breaks the analysis: it is reported as unsupported.</summary>
    [Fact]
    public void Analyze_UnknownFunction_ReportsUnsupported()
    {
        // Arrange
        const string src = "program p\nx = zzz(1.0)\nend program p";

        // Act
        var (_, diag, _) = Analyze(src);

        // Assert
        diag.HasUnsupported.ShouldBeTrue();
        diag.HasErrors.ShouldBeFalse();
    }

    /// <summary>F2C2005: wrong number of function arguments.</summary>
    [Fact]
    public void Analyze_FunctionWithWrongArgCount_ReportsF2C2005()
    {
        // Arrange
        const string src =
            "program p\nx = f(1.0, 2.0)\ncontains\nreal function f(a)\nreal :: a\nf = a\nend function f\nend program p";

        // Act
        var (_, diag, _) = Analyze(src);

        // Assert
        Has(diag, DiagnosticCodes.ArgumentCountMismatch).ShouldBeTrue();
    }

    /// <summary>F2C2005: indexing an array with the wrong number of indices.</summary>
    [Fact]
    public void Analyze_ArrayWithWrongRank_ReportsF2C2005()
    {
        // Arrange
        const string src = "program p\nreal :: a(3, 3)\nx = a(1)\nend program p";

        // Act
        var (_, diag, _) = Analyze(src);

        // Assert
        Has(diag, DiagnosticCodes.ArgumentCountMismatch).ShouldBeTrue();
    }

    /// <summary>F2C2006: an argument of the wrong type (integer instead of real).</summary>
    [Fact]
    public void Analyze_ArgumentOfWrongType_ReportsF2C2006()
    {
        // Arrange
        const string src =
            "program p\nx = f(1)\ncontains\nreal function f(a)\nreal :: a\nf = a\nend function f\nend program p";

        // Act
        var (_, diag, _) = Analyze(src);

        // Assert
        Has(diag, DiagnosticCodes.TypeMismatch).ShouldBeTrue();
    }

    /// <summary>F2C2006: character + integer, a condition that is not logical.</summary>
    [Theory]
    [InlineData("program p\ncharacter(len=3) :: s\ns = 'a' + 1\nend program p")]
    [InlineData("program p\nif (1) then\nend if\nend program p")]
    [InlineData("program p\nreal :: x\nx = .not. 1\nend program p")]
    public void Analyze_TypeErrors_ReportF2C2006(string src)
    {
        // Arrange + Act
        var (_, diag, _) = Analyze(src);

        // Assert
        Has(diag, DiagnosticCodes.TypeMismatch).ShouldBeTrue();
    }

    /// <summary>Integer to logical assignment is permitted by the conversion contract.</summary>
    [Fact]
    public void Analyze_IntegerToLogicalAssignment_IsAllowed()
    {
        // Arrange
        const string src = "program p\nlogical :: t\nt = 1\nend program p";

        // Act
        var (_, diag, _) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
    }

    /// <summary>F2C2004: assignment to a constant.</summary>
    [Fact]
    public void Analyze_AssignToParameter_ReportsF2C2004()
    {
        // Arrange
        const string src = "program p\ninteger, parameter :: n = 5\nn = 6\nend program p";

        // Act
        var (_, diag, _) = Analyze(src);

        // Assert
        Has(diag, DiagnosticCodes.AssignToParameter).ShouldBeTrue();
    }

    /// <summary>Array bounds (<c>a(n)</c> with parameter n) get a type, and a constant expression gets a value.</summary>
    [Fact]
    public void Analyze_ArrayBounds_HaveTypesAndConstantValues()
    {
        // Arrange
        const string src = "program p\ninteger, parameter :: n = 4\nreal :: a(n * 2)\nend program p";

        // Act
        var (model, diag, _) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        var upper = model.Units[0].Lookup("a")!.Type.Dims[0].Upper;
        model.GetType(upper).Base.ShouldBe(BaseType.Integer);
        model.GetConstantValue(upper).ShouldBe(8L);
    }

    /// <summary>Declaration order must not matter: the bound is a dummy declared later.</summary>
    [Fact]
    public void Analyze_DimensionUsesLaterDeclaredDummy_NoImplicitNone()
    {
        // Arrange
        const string src =
            "subroutine s(a, n)\nreal :: a(n)\ninteger :: n\nend subroutine s";

        // Act
        var (model, diag, _) = Analyze(src);

        // Assert
        diag.Any(d => d.Code == DiagnosticCodes.ImplicitlyTyped).ShouldBeFalse();
        model.Units[0].Lookup("n")!.IsImplicitlyTyped.ShouldBeFalse();
    }

    /// <summary>A call to a subroutine from the file: binds to the unit and checks the number of arguments.</summary>
    [Fact]
    public void Analyze_CallStatement_BindsSubroutineAndChecksCount()
    {
        // Arrange
        const string src =
            "program p\nreal :: x\ncall s(x, x)\ncontains\nsubroutine s(a)\nreal :: a\nend subroutine s\nend program p";

        // Act
        var (_, diag, _) = Analyze(src);

        // Assert
        Has(diag, DiagnosticCodes.ArgumentCountMismatch).ShouldBeTrue();
    }
}
