using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Xunit;

namespace Fortran2Cpp.Tests.Parsing;

public class AstBuilderStatementTests
{
    /// <summary>
    /// <c>x = 1 + 2</c>
    /// </summary>
    [Fact]
    public void Build_AssignmentStatement_ShouldCreateAssignment()
    {
        // Arrange
        var ctx = TestParser.ParseOk("x = 1 + 2\n", p => p.assignmentStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<Assignment>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("x", Assert.IsType<NameExpr>(ast.Target).Name);
        Assert.IsType<BinaryExpr>(ast.Value);
        Assert.Equal(BinaryOp.Add, ((BinaryExpr)ast.Value).Op);
    }

    /// <summary>
    /// <c>CALL Compute(A, B)</c>
    /// </summary>
    [Fact]
    public void Build_CallStatement_ShouldLowerNameAndPreserveArguments()
    {
        // Arrange
        var ctx = TestParser.ParseOk("call Compute(A, B)\n", p => p.callStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<CallStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("compute", ast.Name);
        Assert.Equal(2, ast.Args.Length);
        Assert.Equal("a", ((NameExpr)ast.Args[0]).Name);
        Assert.Equal("b", ((NameExpr)ast.Args[1]).Name);
    }

    /// <summary>
    /// <c>PRINT *, X, Y</c>
    /// </summary>
    [Fact]
    public void Build_PrintStatement_ShouldCreatePrintWithItems()
    {
        // Arrange
        var ctx = TestParser.ParseOk("print *, x, y\n", p => p.printStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<PrintStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal(2, ast.Items.Length);
    }

    /// <summary>
    /// <c>PRINT *, 'OK'</c>
    /// </summary>
    [Fact]
    public void Build_EmptyPrintItemList_ShouldCreateEmptyPrint()
    {
        // Arrange
        var ctx = TestParser.ParseOk("print *\n", p => p.printStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<PrintStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Empty(ast.Items);
    }

    /// <summary>
    /// <c>WRITE(*,*) X, Y</c>
    /// </summary>
    [Fact]
    public void Build_ListDirectedWrite_ShouldCreatePrintStatement()
    {
        // Arrange
        var ctx = TestParser.ParseOk("write(*, *) x, y\n", p => p.writeStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<PrintStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal(2, ast.Items.Length);
    }

    /// <summary>
    /// <c>WRITE(10,*) X</c>
    /// </summary>
    [Fact]
    public void Build_UnsupportedWriteUnit_ShouldAddUnsupportedIoDiagnostic()
    {
        // Arrange
        var ctx = TestParser.ParseOk("write(10, *) x\n", p => p.writeStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<PrintStmt>(ctx);

        // Assert
        Assert.IsType<PrintStmt>(ast);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(Severity.Unsupported, diagnostic.Severity);
        Assert.Equal(DiagnosticCodes.UnsupportedIo, diagnostic.Code);
    }

    /// <summary>
    /// <c>READ(*,*) X, Y</c>
    /// </summary>
    [Fact]
    public void Build_ListDirectedRead_ShouldCreateReadStatement()
    {
        // Arrange
        var ctx = TestParser.ParseOk("read(*, *) x, y\n", p => p.readStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<ReadStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal(2, ast.Targets.Length);
    }

    /// <summary>
    /// <c>EXIT LOOP1</c>
    /// </summary>
    [Fact]
    public void Build_ExitStatement_ShouldLowerConstructName()
    {
        // Arrange
        var ctx = TestParser.ParseOk("exit LOOP1\n", p => p.exitStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<ExitStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("loop1", ast.ConstructName);
    }

    /// <summary>
    /// <c>EXIT</c>
    /// </summary>
    [Fact]
    public void Build_ExitWithoutName_ShouldHaveNullConstructName()
    {
        // Arrange
        var ctx = TestParser.ParseOk("exit\n", p => p.exitStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<ExitStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Null(ast.ConstructName);
    }

    /// <summary>
    /// <c>CYCLE LOOP1</c>
    /// </summary>
    [Fact]
    public void Build_CycleStatement_ShouldLowerConstructName()
    {
        // Arrange
        var ctx = TestParser.ParseOk("cycle LOOP1\n", p => p.cycleStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<CycleStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("loop1", ast.ConstructName);
    }

    /// <summary>
    /// <c>STOP 3</c>
    /// </summary>
    [Fact]
    public void Build_StopWithIntegerCode_ShouldPreserveCode()
    {
        // Arrange
        var ctx = TestParser.ParseOk("stop 3\n", p => p.stopStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<StopStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal(3L, Assert.IsType<IntLiteral>(ast.Code).Value);
    }

    /// <summary>
    /// <c>STOP</c>
    /// </summary>
    [Fact]
    public void Build_StopWithoutCode_ShouldHaveNullCode()
    {
        // Arrange
        var ctx = TestParser.ParseOk("stop\n", p => p.stopStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<StopStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Null(ast.Code);
    }

    /// <summary>
    /// <c>RETURN</c>
    /// </summary>
    [Fact]
    public void Build_ReturnStatement_ShouldCreateReturn()
    {
        // Arrange
        var ctx = TestParser.ParseOk("return\n", p => p.returnStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<ReturnStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.IsType<ReturnStmt>(ast);
    }

    /// <summary>
    /// <c>CONTINUE</c>
    /// </summary>
    [Fact]
    public void Build_ContinueStatement_ShouldCreateContinue()
    {
        // Arrange
        var ctx = TestParser.ParseOk("continue\n", p => p.continueStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<ContinueStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.IsType<ContinueStmt>(ast);
    }

    /// <summary>
    /// <c>IF (FLAG) X = 42</c>
    /// </summary>
    [Fact]
    public void Build_SingleLineLogicalIf_ShouldCreateOneBranch()
    {
        // Arrange
        var ctx = TestParser.ParseOk("if (flag) x = 42\n", p => p.logicalIfStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<IfStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        var branch = Assert.Single(ast.Branches);
        Assert.IsType<NameExpr>(branch.Condition);
        Assert.IsType<Assignment>(Assert.Single(branch.Body));
        Assert.Null(ast.Else);
    }

    /// <summary>
    /// <c>IF (X &gt; 0) THEN ... ELSE IF ... ELSE ... END IF</c>
    /// </summary>
    [Fact]
    public void Build_IfConstruct_ShouldPreserveBranchesAndElse()
    {
        // Arrange
        var source = "if (x > 0) then\n y = 1\n else if (x < 0) then\n y = -1\n else\n y = 0\n end if\n";
        var ctx = TestParser.ParseOk(source, p => p.ifConstruct());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<IfStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal(2, ast.Branches.Length);
        Assert.Single(ast.Branches[0].Body);
        Assert.Single(ast.Branches[1].Body);
        Assert.NotNull(ast.Else);
        Assert.Single(ast.Else.Value);
    }

    /// <summary>
    /// <c>DO I = 1, 10, 2 ... END DO</c>
    /// </summary>
    [Fact]
    public void Build_DoLoopWithStep_ShouldPreserveBoundsAndStep()
    {
        // Arrange
        var source = "do i = 1, 10, 2\n sum = sum + i\n end do\n";
        var ctx = TestParser.ParseOk(source, p => p.doConstruct());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<DoLoop>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("i", ast.Var);
        Assert.Equal(1L, Assert.IsType<IntLiteral>(ast.Start).Value);
        Assert.Equal(10L, Assert.IsType<IntLiteral>(ast.End).Value);
        Assert.Equal(2L, Assert.IsType<IntLiteral>(ast.Step).Value);
        Assert.Single(ast.Body);
        Assert.Null(ast.ConstructName);
    }

    /// <summary>
    /// <c>DO I = 1, 10 ... END DO</c>
    /// </summary>
    [Fact]
    public void Build_DoLoopWithoutStep_ShouldHaveNullStep()
    {
        // Arrange
        var source = "do i = 1, 10\n sum = sum + i\n end do\n";
        var ctx = TestParser.ParseOk(source, p => p.doConstruct());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<DoLoop>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Null(ast.Step);
        Assert.Single(ast.Body);
    }

    /// <summary>
    /// <c>DO WHILE (FLAG) ... END DO</c>
    /// </summary>
    [Fact]
    public void Build_DoWhile_ShouldCreateDoWhileWithBody()
    {
        // Arrange
        var source = "do while (flag)\n x = x + 1\n end do\n";
        var ctx = TestParser.ParseOk(source, p => p.doWhileConstruct());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<DoWhile>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.IsType<NameExpr>(ast.Condition);
        Assert.Single(ast.Body);
        Assert.Null(ast.ConstructName);
    }

    /// <summary>
    /// <c>DO ... END DO</c>
    /// </summary>
    [Fact]
    public void Build_InfiniteDo_ShouldCreateDoInfiniteWithBody()
    {
        // Arrange
        var source = "do\n x = x + 1\n exit\n end do\n";
        var ctx = TestParser.ParseOk(source, p => p.doInfiniteConstruct());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<DoInfinite>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal(2, ast.Body.Length);
        Assert.Null(ast.ConstructName);
    }

    /// <summary>
    /// <c>GOTO 100</c>
    /// </summary>
    [Fact]
    public void Build_UnsupportedStatement_ShouldCreateUnsupportedStmt()
    {
        // Arrange
        var ctx = TestParser.ParseOk("goto 100\n", p => p.unsupportedStmt());
        var diagnostics = new DiagnosticBag();
        var builder = new AstBuilder("test.f90", diagnostics);

        // Act
        var ast = builder.Build<UnsupportedStmt>(ctx);

        // Assert
        Assert.Empty(diagnostics);
        Assert.Equal("goto", ast.Keyword);
        Assert.Contains("goto 100", ast.Text, StringComparison.OrdinalIgnoreCase);
    }
}
