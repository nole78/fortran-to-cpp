using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Statements;

// Control flow without a counted DO loop (#15).
public partial class StmtEmitterTests
{
    // ---------------------------------------------------------------------
    // PRINT of logical expressions and comparisons (#15)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// print *, a .and. b
    /// print *, x > 3
    /// </code>
    /// In C++ <c>&amp;&amp;</c>, <c>||</c>, <c>==</c>, <c>!=</c> and comparisons bind weaker than <c>&lt;&lt;</c>, so
    /// <c>Print() &lt;&lt; a &amp;&amp; b</c> would mean <c>(Print() &lt;&lt; a) &amp;&amp; b</c>. The item must stay
    /// one value, in parentheses.
    /// </summary>
    [Theory]
    [InlineData(BinaryOp.And, BaseType.Logical, "a && b")]
    [InlineData(BinaryOp.Or, BaseType.Logical, "a || b")]
    [InlineData(BinaryOp.Eqv, BaseType.Logical, "a == b")]
    [InlineData(BinaryOp.Neqv, BaseType.Logical, "a != b")]
    [InlineData(BinaryOp.Eq, BaseType.Integer, "a == b")]
    [InlineData(BinaryOp.Ne, BaseType.Integer, "a != b")]
    [InlineData(BinaryOp.Lt, BaseType.Integer, "a < b")]
    [InlineData(BinaryOp.Le, BaseType.Integer, "a <= b")]
    [InlineData(BinaryOp.Gt, BaseType.Integer, "a > b")]
    [InlineData(BinaryOp.Ge, BaseType.Integer, "a >= b")]
    public void EmitPrint_LogicalOrComparisonItem_ShouldParenthesizeItem(BinaryOp op, BaseType operands, string expected)
    {
        // Arrange
        var item = Bin(op, Var("a", TypeOf(operands)), Var("b", TypeOf(operands)), FortranType.Logical);
        var stmt = new PrintStmt([item], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe($"Print() << ({expected});\n");
    }

    // ---------------------------------------------------------------------
    // IF / ELSE IF / ELSE (#15)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// if (x > 10) print *, x
    /// </code>
    /// A one-line IF is an IfStmt with one branch; CppWriter opens the block (decision from 2026-12-01).
    /// </summary>
    [Fact]
    public void EmitIf_SingleBranch_ShouldEmitIfBlock()
    {
        // Arrange
        var condition = Bin(BinaryOp.Gt, Var("x", FortranType.Integer), Int(10), FortranType.Logical);
        var stmt = new IfStmt([new IfBranch(condition, [new PrintStmt([Var("x", FortranType.Integer)], L(2))], L(2))],
            null, L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("if (x > 10)\n{\n\tPrint() << x;\n}\n");
    }

    /// <summary>
    /// <code>
    /// if (x > 10) then
    ///     print *, 1
    /// else if (x > 3) then
    ///     print *, 2
    /// else
    ///     print *, 3
    /// end if
    /// </code>
    /// The branches go in source order, as one <c>if / else if / else</c> chain.
    /// </summary>
    [Fact]
    public void EmitIf_ElseIfAndElse_ShouldEmitChainInSourceOrder()
    {
        // Arrange
        var x = FortranType.Integer;
        var stmt = new IfStmt(
            [
                new IfBranch(Bin(BinaryOp.Gt, Var("x", x), Int(10), FortranType.Logical),
                    [new PrintStmt([Int(1)], L(3))], L(2)),
                new IfBranch(Bin(BinaryOp.Gt, Var("x", x), Int(3), FortranType.Logical),
                    [new PrintStmt([Int(2)], L(5))], L(4)),
            ],
            [new PrintStmt([Int(3)], L(7))],
            L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe(
            "if (x > 10)\n{\n\tPrint() << 1;\n}\n" +
            "else if (x > 3)\n{\n\tPrint() << 2;\n}\n" +
            "else\n{\n\tPrint() << 3;\n}\n");
    }

    /// <summary>
    /// <code>
    /// if (ok) then
    ///     print *, 1
    /// else
    ///     print *, 2
    /// end if
    /// </code>
    /// ELSE without ELSE IF; the condition is a logical variable.
    /// </summary>
    [Fact]
    public void EmitIf_ElseWithoutElseIf_ShouldEmitIfAndElse()
    {
        // Arrange
        var stmt = new IfStmt(
            [new IfBranch(Var("ok", FortranType.Logical), [new PrintStmt([Int(1)], L(3))], L(2))],
            [new PrintStmt([Int(2)], L(5))],
            L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("if (ok)\n{\n\tPrint() << 1;\n}\nelse\n{\n\tPrint() << 2;\n}\n");
    }

    /// <summary>
    /// <code>
    /// if (ok) then
    /// end if
    /// </code>
    /// An empty body is valid Fortran and gives an empty block.
    /// </summary>
    [Fact]
    public void EmitIf_EmptyBody_ShouldEmitEmptyBlock()
    {
        // Arrange
        var stmt = new IfStmt([new IfBranch(Var("ok", FortranType.Logical), [], L(2))], null, L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("if (ok)\n{\n}\n");
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// if (p) then
    ///     if (q) then
    ///         a = 1
    ///     end if
    ///     a = 2
    /// end if
    /// </code>
    /// A nested block is indented one more level, and the statement after it returns to the level of the outer body.
    /// </summary>
    [Fact]
    public void EmitIf_NestedIf_ShouldIndentInnerBlock()
    {
        // Arrange
        var a = FortranType.Integer;
        var inner = new IfStmt(
            [new IfBranch(Var("q", FortranType.Logical), [new Assignment(Var("a", a), Int(1), L(4))], L(3))],
            null, L(3));
        var outer = new IfStmt(
            [new IfBranch(Var("p", FortranType.Logical), [inner, new Assignment(Var("a", a), Int(2), L(6))], L(2))],
            null, L(2));

        // Act
        var cpp = Emit(outer);

        // Assert
        cpp.ShouldBe("if (p)\n{\n\tif (q)\n\t{\n\t\ta = 1;\n\t}\n\ta = 2;\n}\n");
    }

    /// <summary>
    /// <code>
    /// if (ok) then
    ///     goto 10
    /// end if
    /// print *, 1
    /// </code>
    /// An unsupported statement in the body is reported where it is, but the block is still closed and emitting
    /// continues (decision from 2026-12-02 #2).
    /// </summary>
    [Fact]
    public void EmitIf_UnsupportedStatementInBody_ShouldReportItAndCloseBlock()
    {
        // Arrange
        var stmt = new IfStmt([new IfBranch(Var("ok", FortranType.Logical), [new UnsupportedStmt("goto", "goto 10", L(3))], L(2))],
            null, L(2));
        var print = new PrintStmt([Int(1)], L(5));

        // Act
        var cpp = Emit(stmt, print);

        // Assert
        ShouldReportSingleCodeGenUnsupported(L(3));
        cpp.ShouldStartWith("if (ok)\n{\n");
        cpp.ShouldEndWith("}\nPrint() << 1;\n");
    }

    // ---------------------------------------------------------------------
    // DO WHILE and DO without control (#15)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// do while (n /= 1)
    ///     n = n / 2
    /// end do
    /// </code>
    /// </summary>
    [Fact]
    public void EmitDoWhile_Condition_ShouldEmitWhileLoop()
    {
        // Arrange
        var n = FortranType.Integer;
        var stmt = new DoWhile(null, Bin(BinaryOp.Ne, Var("n", n), Int(1), FortranType.Logical),
            [new Assignment(Var("n", n), Bin(BinaryOp.Div, Var("n", n), Int(2), n), L(3))], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("while (n != 1)\n{\n\tn = n / 2;\n}\n");
    }

    /// <summary>
    /// <code>
    /// do while (ok)
    /// end do
    /// </code>
    /// </summary>
    [Fact]
    public void EmitDoWhile_EmptyBody_ShouldEmitEmptyBlock()
    {
        // Arrange
        var stmt = new DoWhile(null, Var("ok", FortranType.Logical), [], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("while (ok)\n{\n}\n");
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// do
    ///     print *, 1
    ///     exit
    /// end do
    /// </code>
    /// <c>DO</c> without control is a separate DoInfinite node (contract #13) and is translated to <c>while (true)</c>.
    /// </summary>
    [Fact]
    public void EmitDoInfinite_WithExit_ShouldEmitWhileTrueWithBreak()
    {
        // Arrange
        var stmt = new DoInfinite(null, [new PrintStmt([Int(1)], L(3)), new ExitStmt(null, L(4))], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("while (true)\n{\n\tPrint() << 1;\n\tbreak;\n}\n");
    }

    // ---------------------------------------------------------------------
    // EXIT, CYCLE, CONTINUE (#15)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// do while (ok)
    ///     cycle
    /// end do
    /// </code>
    /// </summary>
    [Fact]
    public void EmitCycle_InsideDoWhile_ShouldEmitContinue()
    {
        // Arrange
        var stmt = new DoWhile(null, Var("ok", FortranType.Logical), [new CycleStmt(null, L(3))], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("while (ok)\n{\n\tcontinue;\n}\n");
    }

    /// <summary>
    /// <code>
    /// do while (ok)
    ///     exit
    /// end do
    /// </code>
    /// </summary>
    [Fact]
    public void EmitExit_InsideDoWhile_ShouldEmitBreak()
    {
        // Arrange
        var stmt = new DoWhile(null, Var("ok", FortranType.Logical), [new ExitStmt(null, L(3))], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("while (ok)\n{\n\tbreak;\n}\n");
    }

    /// <summary>
    /// <code>
    /// do while (ok)
    ///     continue
    ///     print *, 1
    /// end do
    /// </code>
    /// Fortran CONTINUE does nothing. It must not become C++ <c>continue</c>, which would skip the rest of the body.
    /// </summary>
    [Fact]
    public void EmitContinue_InsideLoop_ShouldNotSkipRestOfBody()
    {
        // Arrange
        var stmt = new DoWhile(null, Var("ok", FortranType.Logical),
            [new ContinueStmt(L(3)), new PrintStmt([Int(1)], L(4))], L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotContain("continue");
        cpp.ShouldContain("Print() << 1;");
    }
}
