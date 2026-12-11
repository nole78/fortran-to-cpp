using Antlr4.Runtime;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Grammar;
using Fortran2Cpp.Core.Parsing;
using Xunit;

namespace Fortran2Cpp.Tests.Parsing;

public class AstBuilderUnitTests
{
    /// <summary>
    /// <c>PROGRAM Demo ... END PROGRAM Demo</c>
    /// </summary>
    [Fact]
    public void Build_NamedMainProgram_ShouldPreserveNameDeclarationsAndBody()
    {
        // Arrange
        var source = "program Demo\n implicit none\n integer :: x = 1\n x = x + 1\n end program Demo\n";
        var ctx = (FortranParser.MainProgramContext)TestParser.ParseOk(source, p => p.mainProgram());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<MainProgram>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("demo", ast.Name);
        Assert.Equal(2, ast.Decls.Length);
        Assert.Single(ast.Body);
        Assert.Empty(ast.Contains);
        Assert.IsType<ImplicitNone>(ast.Decls[0]);
        Assert.IsType<TypeDecl>(ast.Decls[1]);
    }

    /// <summary>
    /// <c>END</c>
    /// </summary>
    [Fact]
    public void Build_UnnamedMainProgram_ShouldUseDefaultName()
    {
        // Arrange
        var ctx = (FortranParser.MainProgramContext)TestParser.ParseOk("end\n", p => p.mainProgram());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<MainProgram>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("main", ast.Name);
        Assert.Empty(ast.Decls);
        Assert.Empty(ast.Body);
        Assert.Empty(ast.Contains);
    }

    /// <summary>
    /// <c>SUBROUTINE Swap(A, B) ... END SUBROUTINE Swap</c>
    /// </summary>
    [Fact]
    public void Build_Subroutine_ShouldPreserveLowercaseNameParametersDeclarationsAndBody()
    {
        // Arrange
        var source = "subroutine Swap(A, B)\n integer :: A, B\n a = b\n end subroutine Swap\n";
        var ctx = (FortranParser.SubroutineDefContext)TestParser.ParseOk(source, p => p.subroutineDef());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<Subroutine>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("swap", ast.Name);
        Assert.Equal(2, ast.Params.Length);
        Assert.Equal("a", ast.Params[0]);
        Assert.Equal("b", ast.Params[1]);
        Assert.Single(ast.Decls);
        Assert.Single(ast.Body);
        Assert.Empty(ast.Contains);
    }

    /// <summary>
    /// <c>SUBROUTINE Reset ... END SUBROUTINE Reset</c>
    /// </summary>
    [Fact]
    public void Build_SubroutineWithoutParameters_ShouldHaveEmptyParameterList()
    {
        // Arrange
        var source = "subroutine Reset\n end subroutine Reset\n";
        var ctx = (FortranParser.SubroutineDefContext)TestParser.ParseOk(source, p => p.subroutineDef());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<Subroutine>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("reset", ast.Name);
        Assert.Empty(ast.Params);
        Assert.Empty(ast.Decls);
        Assert.Empty(ast.Body);
    }

    /// <summary>
    /// <c>REAL FUNCTION Square(X) RESULT(R) ... END FUNCTION Square</c>
    /// </summary>
    [Fact]
    public void Build_FunctionWithPrefixAndResult_ShouldPreservePrefixParametersAndResultName()
    {
        // Arrange
        var source = "real function Square(X) result(R)\n real :: x\n r = x * x\n end function Square\n";
        var ctx = (FortranParser.FunctionDefContext)TestParser.ParseOk(source, p => p.functionDef());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<Function>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("square", ast.Name);
        Assert.Single(ast.Params);
        Assert.Equal("x", ast.Params[0]);
        Assert.Equal("r", ast.ResultName);
        Assert.NotNull(ast.Prefix);
        Assert.Equal(BaseType.Real, ast.Prefix!.Base);
        Assert.Single(ast.Decls);
        Assert.Single(ast.Body);
    }

    /// <summary>
    /// <c>INTEGER FUNCTION Answer() ... END FUNCTION Answer</c>
    /// </summary>
    [Fact]
    public void Build_FunctionWithoutParametersOrResult_ShouldUseEmptyAndDefaultResult()
    {
        // Arrange
        var source = "integer function Answer()\n answer = 42\n end function Answer\n";
        var ctx = (FortranParser.FunctionDefContext)TestParser.ParseOk(source, p => p.functionDef());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<Function>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("answer", ast.Name);
        Assert.Empty(ast.Params);
        Assert.Null(ast.ResultName);
        Assert.Equal(BaseType.Integer, ast.Prefix!.Base);
        Assert.Empty(ast.Decls);
        Assert.Single(ast.Body);
    }

    /// <summary>
    /// <c>FUNCTION Add(X, Y) ... END FUNCTION Add</c>
    /// </summary>
    [Fact]
    public void Build_FunctionWithoutPrefix_ShouldHaveNullPrefix()
    {
        // Arrange
        var source = "function Add(X, Y)\n add = x + y\n end function Add\n";
        var ctx = (FortranParser.FunctionDefContext)TestParser.ParseOk(source, p => p.functionDef());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<Function>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("add", ast.Name);
        Assert.Equal(2, ast.Params.Length);
        Assert.Equal("x", ast.Params[0]);
        Assert.Equal("y", ast.Params[1]);
        Assert.Null(ast.Prefix);
        Assert.Null(ast.ResultName);
        Assert.Single(ast.Body);
    }

    /// <summary>
    /// <c>PROGRAM Host ... CONTAINS ... SUBROUTINE Inner ... END SUBROUTINE Inner ... END PROGRAM Host</c>
    /// </summary>
    [Fact]
    public void Build_MainProgramWithContains_ShouldBuildInternalProcedures()
    {
        // Arrange
        var source = "program Host\n implicit none\n contains\n subroutine Inner(A)\n integer :: a\n a = a + 1\n end subroutine Inner\n function Twice(X)\n integer :: x\n twice = x * 2\n end function Twice\n end program Host\n";
        var ctx = (FortranParser.MainProgramContext)TestParser.ParseOk(source, p => p.mainProgram());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<MainProgram>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal(2, ast.Contains.Length);

        var subroutine = Assert.IsType<Subroutine>(ast.Contains[0]);
        Assert.Equal("inner", subroutine.Name);
        Assert.Single(subroutine.Params);
        Assert.Equal("a", subroutine.Params[0]);

        var function = Assert.IsType<Function>(ast.Contains[1]);
        Assert.Equal("twice", function.Name);
        Assert.Single(function.Params);
        Assert.Equal("x", function.Params[0]);
    }

    /// <summary>
    /// <c>PROGRAM First ... END PROGRAM First\nSUBROUTINE Second ... END SUBROUTINE Second</c>
    /// </summary>
    [Fact]
    public void Build_CompilationUnit_ShouldPreserveMultipleProgramUnits()
    {
        // Arrange
        var source = "program First\n end program First\n subroutine Second(A)\n integer :: a\n end subroutine Second\n";
        var ctx = (FortranParser.CompilationUnitContext)TestParser.ParseOk(source, p => p.compilationUnit());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<CompilationUnit>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("test.f90", ast.File);
        Assert.Equal(2, ast.Units.Length);
        Assert.Equal("first", Assert.IsType<MainProgram>(ast.Units[0]).Name);
        Assert.Equal("second", Assert.IsType<Subroutine>(ast.Units[1]).Name);
    }

    /// <summary>
    /// <c>SUBROUTINE Compute ... END SUBROUTINE WrongName</c>
    /// </summary>
    [Fact]
    public void Build_SubroutineEndNameMismatch_ShouldReportEndNameMismatchWarning()
    {
        // Arrange
        var source = "subroutine Compute\n end subroutine WrongName\n";
        var ctx = (FortranParser.SubroutineDefContext)TestParser.ParseOk(source, p => p.subroutineDef());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<Subroutine>(ctx);

        // Assert
        Assert.Equal("compute", ast.Name);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Equal(DiagnosticCodes.EndNameMismatch, diagnostic.Code);
    }

    /// <summary>
    /// <c>RECURSIVE SUBROUTINE s</c> and <c>RECURSIVE</c> before or after the function type. The AST is the same as without that
    /// word, and the name and the <c>END</c> name do not shift.
    /// </summary>
    [Theory]
    [InlineData("recursive subroutine s(n)\nend subroutine s")]
    [InlineData("RECURSIVE SUBROUTINE S(N)\nEND SUBROUTINE S")]
    [InlineData("recursive function s(n) result(r)\nend function s")]
    [InlineData("recursive integer function s(n) result(r)\nend function s")]
    [InlineData("integer recursive function s(n) result(r)\nend function s")]
    public void Build_RecursiveProcedure_ShouldBuildProcedureWithoutDiagnostics(string source)
    {
        // Arrange
        var diagnostics = new DiagnosticBag();
        var tree = (FortranParser.CompilationUnitContext)TestParser.Parse(source, diagnostics, p => p.compilationUnit());
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<CompilationUnit>(tree);

        // Assert
        Assert.Empty(diagnostics);
        var procedure = Assert.IsAssignableFrom<Procedure>(Assert.Single(ast.Units));
        Assert.Equal("s", procedure.Name);
        Assert.Equal("n", Assert.Single(procedure.Params));
    }

    /// <summary>
    /// After the program: an external <c>RECURSIVE SUBROUTINE</c> that ends with a bare <c>END</c> is a subroutine,
    /// not a new program without a header.
    /// </summary>
    [Fact]
    public void Build_RecursiveSubroutineEndingWithBareEnd_ShouldBeSubroutine()
    {
        // Arrange
        var source = "program p\nend program p\nrecursive subroutine s\nend";
        var diagnostics = new DiagnosticBag();
        var tree = (FortranParser.CompilationUnitContext)TestParser.Parse(source, diagnostics, p => p.compilationUnit());

        // Act
        var ast = new AstBuilder("test.f90", diagnostics).Build<CompilationUnit>(tree);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal(2, ast.Units.Length);
        Assert.IsType<Subroutine>(ast.Units[1]);
    }

    /// <summary><c>recursive</c> is not a reserved word: <c>integer :: recursive</c> is valid Fortran.</summary>
    [Fact]
    public void Build_VariableNamedRecursive_ShouldParse()
    {
        // Arrange
        var source = "program p\ninteger :: recursive\nrecursive = 1\nend program p";
        var diagnostics = new DiagnosticBag();
        var tree = (FortranParser.CompilationUnitContext)TestParser.Parse(source, diagnostics, p => p.compilationUnit());

        // Act
        var ast = new AstBuilder("test.f90", diagnostics).Build<CompilationUnit>(tree);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Single(Assert.IsType<MainProgram>(Assert.Single(ast.Units)).Body);
    }

    /// <summary>Other prefixes (<c>PURE</c>, <c>ELEMENTAL</c>) are not accepted silently.</summary>
    [Theory]
    [InlineData("pure function s(n) result(r)\nend function s")]
    [InlineData("elemental subroutine s(n)\nend subroutine s")]
    public void Build_UnknownProcedurePrefix_ShouldReportSyntaxError(string source)
    {
        // Arrange
        var diagnostics = new DiagnosticBag();
        var tree = (FortranParser.CompilationUnitContext)TestParser.Parse(source, diagnostics, p => p.compilationUnit());

        // Act
        new AstBuilder("test.f90", diagnostics).Build<CompilationUnit>(tree);

        // Assert
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.SyntaxError, diagnostic.Code);
        Assert.Equal(Severity.Error, diagnostic.Severity);
    }
}
