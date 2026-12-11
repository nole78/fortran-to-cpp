using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Statements;

// Counted DO loop (#15, #51).
public partial class StmtEmitterTests
{
    // ---------------------------------------------------------------------
    // DO (#15). The behavior (trip count, negative step, empty loop, value after the loop)
    // is checked by E2E tests. The shape of the for loop is set by the decision "More readable generated code" #2:
    // temporary variables only when needed. The names (i_stop, i_step, x_n) come from CppNameMap (#75).
    // ---------------------------------------------------------------------

    /// <summary>A DO loop bound to the loop variable, as the SemanticAnalyzer does.</summary>
    private DoLoop Loop(string variable, Expr start, Expr end, Expr? step, params Stmt[] body)
    {
        Var(variable, FortranType.Integer);
        var loop = new DoLoop(null, variable, start, end, step, [.. body], L(2));
        _builder.Bind(loop, _program.Lookup(variable)!);
        return loop;
    }

    private Expr Neg(long value) => Un(UnaryOp.Minus, Int(value));

    private Expr Un(UnaryOp op, Expr operand)
    {
        var e = new UnaryExpr(op, operand, L(2));
        _builder.SetType(e, FortranType.Integer);
        return e;
    }

    /// <summary>
    /// <code>
    /// do i = 1, 10
    /// do i = 10, 1, -3
    /// do i = 5, 1
    /// do i = 1, 5, -1
    /// do i = -2, 2
    /// </code>
    /// with the body <c>print *, i</c>. All are supported loops, so there are no diagnostics, and the body is written exactly once.
    /// </summary>
    [Theory]
    [InlineData(1L, 10L, null)]
    [InlineData(10L, 1L, -3L)]
    [InlineData(5L, 1L, null)]
    [InlineData(1L, 5L, -1L)]
    [InlineData(-2L, 2L, null)]
    public void EmitDoLoop_SupportedBounds_ShouldEmitBodyOnceWithoutDiagnostics(long start, long end, long? step)
    {
        // Arrange
        Expr Lit(long v) => v < 0 ? Neg(-v) : Int(v);
        var loop = Loop("i", Lit(start), Lit(end), step is { } s ? Lit(s) : null,
            new PrintStmt([Var("i", FortranType.Integer)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.Split("Print() << i;").Length.ShouldBe(2);
    }

    /// <summary>
    /// <code>
    /// do i = 1, 3
    /// end do
    /// print *, 1
    /// </code>
    /// An empty body: no diagnostics, and the statement after the loop is at the loop's level (the block is closed).
    /// </summary>
    [Fact]
    public void EmitDoLoop_EmptyBody_ShouldCloseBlockBeforeNextStatement()
    {
        // Arrange
        var loop = Loop("i", Int(1), Int(3), null);
        var print = new PrintStmt([Int(1)], L(4));

        // Act
        var cpp = Emit(loop, print);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldEndWith("}\nPrint() << 1;\n");
    }

    /// <summary>
    /// <code>
    /// do i = 1, 10
    ///     exit
    /// end do
    /// </code>
    /// EXIT in a DO loop is <c>break</c>.
    /// </summary>
    [Fact]
    public void EmitDoLoop_ExitInBody_ShouldEmitBreak()
    {
        // Arrange
        var loop = Loop("i", Int(1), Int(10), null, new ExitStmt(null, L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldContain("break;");
    }

    /// <summary>
    /// <code>
    /// do i = 1, 3
    ///     goto 10
    /// end do
    /// </code>
    /// An unsupported statement in the loop body is reported where it is (decision from 2026-12-02 #1).
    /// </summary>
    [Fact]
    public void EmitDoLoop_UnsupportedStatementInBody_ShouldReportIt()
    {
        // Arrange
        var loop = Loop("i", Int(1), Int(3), null, new UnsupportedStmt("goto", "goto 10", L(3)));

        // Act
        Emit(loop);

        // Assert
        ShouldReportSingleCodeGenUnsupported(L(3));
    }

    /// <summary>
    /// <code>
    /// real :: x
    /// do x = 2.5, 2.5, 2.5
    ///     print *, 1
    /// end do
    /// </code>
    /// and the same with <c>double precision :: x</c>. A loop variable that is not INTEGER is supported through the trip
    /// count (#51, decision from 2026-12-09), so CodeGen reports no diagnostics.
    /// </summary>
    [Theory]
    [InlineData(BaseType.Real)]
    [InlineData(BaseType.DoublePrecision)]
    public void EmitDoLoop_NonIntegerVariable_ShouldNotReportDiagnostics(BaseType variableType)
    {
        // Arrange
        var type = TypeOf(variableType);
        Var("x", type);
        var loop = new DoLoop(null, "x", LiteralOf(variableType), LiteralOf(variableType), LiteralOf(variableType),
            [new PrintStmt([Int(1)], L(3))], L(2));
        _builder.Bind(loop, _program.Lookup("x")!);

        // Act
        Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
    }

    // A DO loop with a REAL or DOUBLE PRECISION variable (#51)

    private DoLoop RealLoop(FortranType type, Expr start, Expr end, Expr? step, params Stmt[] body)
    {
        Var("x", type);
        var loop = new DoLoop(null, "x", start, end, step, [.. body], L(2));
        _builder.Bind(loop, _program.Lookup("x")!);
        return loop;
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, 1.0, 0.1
    /// </code>
    /// and the same with <c>double precision</c>. <c>f2c::tripCount</c> computes the trip count in the variable's type.
    /// </summary>
    [Theory]
    [InlineData(BaseType.Real, "float")]
    [InlineData(BaseType.DoublePrecision, "double")]
    public void EmitDoLoop_RealVariable_ShouldCountTripsInVariableType(BaseType variableType, string cppType)
    {
        // Arrange
        var loop = RealLoop(TypeOf(variableType), LiteralOf(variableType), LiteralOf(variableType),
            LiteralOf(variableType), new PrintStmt([Int(1)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldContain($"f2c::tripCount<{cppType}>(x, ");
        cpp.ShouldContain("x_n > 0");
        cpp.ShouldContain("x_n--, x += ");
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, 1.0, 0.1
    /// </code>
    /// The condition <c>x &lt;= end</c> accumulates rounding error and gives a different trip count than gfortran.
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariable_ShouldNotCompareVariableWithEnd()
    {
        // Arrange
        var loop = RealLoop(FortranType.Real, Real("0.0"), Real("1.0"), Real("0.1"), new PrintStmt([Int(1)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldNotContain("x <=");
        cpp.ShouldNotContain("x >=");
        cpp.ShouldNotContain("_stop");
        cpp.ShouldNotContain("_step");
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, 1.0, 0.1
    ///     cycle
    /// end do
    /// </code>
    /// The counter and the variable advance in the for increment, so <c>continue</c> does not skip them.
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariableWithCycle_ShouldAdvanceInForIncrement()
    {
        // Arrange
        var loop = RealLoop(FortranType.Real, Real("0.0"), Real("1.0"), Real("0.1"), new CycleStmt(null, L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldContain("continue;");
        cpp.ShouldContain("; x_n--, x += ");
        var body = cpp[(cpp.IndexOf("continue;", StringComparison.Ordinal))..];
        body.ShouldNotContain("x +=");
        body.ShouldNotContain("x_n--");
    }

    /// <summary>
    /// <code>
    /// real :: x
    /// do x = 1, 3, 1.5d0    ! integer start, double step
    /// </code>
    /// Bounds of another type are converted to the variable's type as in an assignment: <c>Cast</c> (integer to real,
    /// real to double) is a <c>static_cast</c> without F2C4001.
    /// </summary>
    [Theory]
    [InlineData(BaseType.Integer, BaseType.Real, "static_cast<float>(")]
    [InlineData(BaseType.DoublePrecision, BaseType.Real, "static_cast<float>(")]
    [InlineData(BaseType.Integer, BaseType.DoublePrecision, "static_cast<double>(")]
    public void EmitDoLoop_RealVariableIntegerBounds_ShouldConvertToVariableType(
        BaseType boundType, BaseType variableType, string expectedCast)
    {
        // Arrange
        var loop = RealLoop(TypeOf(variableType), LiteralOf(boundType), LiteralOf(boundType),
            LiteralOf(boundType), new PrintStmt([Int(1)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldContain(expectedCast);
        _diagnostics.Where(d => d.Code == DiagnosticCodes.LossyConversion).ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, 1.0, s
    ///     s = 1.0
    /// end do
    /// </code>
    /// The body changes the step, so it is computed once in <c>x_step</c>, before <c>x = start</c> and without a block around the loop (#75).
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariableStepModifiedInBody_ShouldUseStepTemporary()
    {
        // Arrange
        var assign = new Assignment(Var("s", FortranType.Real), Real("1.0"), L(3));
        var loop = RealLoop(FortranType.Real, Real("0.0"), Real("1.0"), Var("s", FortranType.Real), assign);

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("float x_step = s;\nx = 0.0f;\nfor (long x_n = f2c::tripCount<float>(x, 1.0f, x_step); ");
        cpp.ShouldContain("x += x_step");
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, b, 0.1
    ///     b = 0.0
    /// end do
    /// </code>
    /// The end is read once, in <c>tripCount</c> before the first iteration, so a change in the body does not affect it:
    /// it goes directly, without <c>x_stop</c> and without a block.
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariableEndModifiedInBody_ShouldPassEndDirectly()
    {
        // Arrange
        var assign = new Assignment(Var("b", FortranType.Real), Real("0.0"), L(3));
        var loop = RealLoop(FortranType.Real, Real("0.0"), Var("b", FortranType.Real), Real("0.1"), assign);

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldContain("f2c::tripCount<float>(x, b, 0.1f)");
        cpp.ShouldNotContain("_stop");
        cpp.ShouldNotContain("_step");
        cpp.TrimStart().ShouldStartWith("x = 0.0f;");
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, f(2.0), 0.1
    /// </code>
    /// A call to a function that does not read <c>x</c> in the end also goes directly into <c>tripCount</c>.
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariableEndIsFunctionCall_ShouldPassEndDirectly()
    {
        // Arrange
        var call = new NameOrCall("f", [Real("2.0")], L(2));
        var function = _builder.DeclareUnit(new Function("f", ["y"], null, "r", [], [], [], L(1)));
        _builder.DeclareVariable(function, "y", FortranType.Real, VariableKind.Dummy);
        _builder.Bind(call, function).SetKind(call, NameOrCallKind.FunctionCall).SetType(call, FortranType.Real);
        var loop = RealLoop(FortranType.Real, Real("0.0"), call, Real("0.1"), new PrintStmt([Int(1)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldContain("f2c::tripCount<float>(x, f(");
        cpp.ShouldNotContain("_step");
        cpp.ShouldNotContain("_stop");
    }

    /// <summary>
    /// <code>
    /// do x = 1.0, x + 5.0
    /// </code>
    /// The end reads the loop variable: it is computed with the old value, before <c>x = start</c>.
    /// </summary>
    [Fact]
    public void EmitDoLoop_RealVariableBoundReadsLoopVariable_ShouldComputeBeforeSettingVariable()
    {
        // Arrange
        var end = Bin(BinaryOp.Add, Var("x", FortranType.Real), Real("5.0"), FortranType.Real);
        var loop = RealLoop(FortranType.Real, Real("1.0"), end, null, new PrintStmt([Int(1)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldStartWith("float x_stop = x + 5.0f;\nx = 1.0f;\n");
        cpp.ShouldContain("f2c::tripCount<float>(x, x_stop, 1)");
    }

    /// <summary>
    /// <code>
    /// do i = 1, 10
    ///     print *, i
    /// end do
    /// </code>
    /// Literal bounds: a plain for, without a block around the loop and without temporary variables
    /// (decisions, More readable generated code #2).
    /// </summary>
    [Fact]
    public void EmitDoLoop_LiteralBounds_ShouldEmitPlainForWithoutTemporaries()
    {
        // Arrange
        var loop = Loop("i", Int(1), Int(10), null, new PrintStmt([Var("i", FortranType.Integer)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldBe("for (i = 1; i <= 10; i++)\n{\n\tPrint() << i;\n}\n");
    }

    /// <summary>
    /// <code>
    /// do i = 1, 10[, step]
    /// </code>
    /// A step that is an integer literal has a known sign: the condition is <c>&lt;=</c> or <c>&gt;=</c>, with no run-time
    /// check, and the increment is <c>i++</c>, <c>i--</c>, <c>i += k</c> or <c>i -= k</c>.
    /// </summary>
    [Theory]
    [InlineData(null, "for (i = 1; i <= 10; i++)")]
    [InlineData(1L, "for (i = 1; i <= 10; i++)")]
    [InlineData(2L, "for (i = 1; i <= 10; i += 2)")]
    [InlineData(-1L, "for (i = 1; i >= 10; i--)")]
    [InlineData(-3L, "for (i = 1; i >= 10; i -= 3)")]
    public void EmitDoLoop_LiteralStep_ShouldUseKnownSignWithoutTemporaries(long? step, string expectedHeader)
    {
        // Arrange
        Expr? stepExpr = step switch
        {
            null => null,
            < 0 => Neg(-step.Value),
            _ => Int(step.Value),
        };
        var loop = Loop("i", Int(1), Int(10), stepExpr);

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith(expectedHeader + "\n");
        cpp.ShouldNotContain("_step");
        cpp.ShouldNotContain("_stop");
    }

    /// <summary>
    /// <code>
    /// integer, parameter :: m = 3
    /// do i = 1, 10, m
    /// </code>
    /// A named constant as the step has a known sign, and its name stays in the increment.
    /// </summary>
    [Fact]
    public void EmitDoLoop_ParameterStep_ShouldUseKnownSignAndKeepName()
    {
        // Arrange
        var m = Var("m", FortranType.Integer);
        _builder.SetConstant(m, 3L);
        var loop = Loop("i", Int(1), Int(10), m);

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("for (i = 1; i <= 10; i += m)\n");
    }

    /// <summary>
    /// <code>
    /// do i = 1, n
    ///     print *, i
    /// end do
    /// </code>
    /// The end is a variable the body does not change, so it goes directly into the condition.
    /// </summary>
    [Fact]
    public void EmitDoLoop_EndVariableNotModified_ShouldGoDirectlyIntoCondition()
    {
        // Arrange
        var loop = Loop("i", Int(1), Var("n", FortranType.Integer), null,
            new PrintStmt([Var("i", FortranType.Integer)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("for (i = 1; i <= n; i++)\n");
        cpp.ShouldNotContain("_stop");
    }

    /// <summary>
    /// <code>
    /// do i = 1, n
    ///     n = 0                 ! or: read *, n / if (...) n = 0 / a(1) as the end / do n = 1, 2
    /// end do
    /// </code>
    /// When the body can change the end, it is computed once, in <c>i_stop</c>, so the trip count stays the same
    /// (Control flow #1). The loop variable is set before the for, and <c>i_stop</c> is declared in the
    /// for-init, so no block around the loop is needed.
    /// </summary>
    [Theory]
    [InlineData("assignment")]
    [InlineData("read")]
    [InlineData("nested-if")]
    [InlineData("nested-loop-variable")]
    public void EmitDoLoop_EndModifiedInBody_ShouldUseStopTemporary(string modification)
    {
        // Arrange
        Stmt body = modification switch
        {
            "assignment" => new Assignment(Var("n", FortranType.Integer), Int(0), L(3)),
            "read" => new ReadStmt([Var("n", FortranType.Integer)], L(3)),
            "nested-if" => new IfStmt(
                [new IfBranch(Bool(true), [new Assignment(Var("n", FortranType.Integer), Int(0), L(4))], L(3))],
                null, L(3)),
            "nested-loop-variable" => Loop("n", Int(1), Int(2), null),
            _ => throw new ArgumentOutOfRangeException(nameof(modification)),
        };
        var loop = Loop("i", Int(1), Var("n", FortranType.Integer), null, body);

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("i = 1;\nfor (int i_stop = n; i <= i_stop; i++)\n{\n");
        cpp.ShouldEndWith("\n}\n");
        cpp.ShouldNotStartWith("{");
    }

    /// <summary>
    /// <code>
    /// do i = 1, a(1)
    /// </code>
    /// An array element (and a function call) in the end is always computed in <c>i_stop</c>.
    /// </summary>
    [Fact]
    public void EmitDoLoop_EndWithArrayElement_ShouldUseStopTemporary()
    {
        // Arrange
        var loop = Loop("i", Int(1), Element("a", FortranType.Integer), null);

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldStartWith("i = 1;\nfor (int i_stop = a(1); i <= i_stop; i++)");
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>
    /// do i = 6, 1, k
    ///     print *, i
    /// end do
    /// </code>
    /// The sign of a variable step is known only at run time, so the condition has a check (Control flow #1). The body does not
    /// change <c>k</c>, so no temporary variable is needed.
    /// </summary>
    [Fact]
    public void EmitDoLoop_VariableStepNotModified_ShouldCheckSignWithoutTemporary()
    {
        // Arrange
        var loop = Loop("i", Int(6), Int(1), Var("k", FortranType.Integer),
            new PrintStmt([Var("i", FortranType.Integer)], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("for (i = 6; k > 0 ? i <= 1 : i >= 1; i += k)\n");
        cpp.ShouldNotContain("_step");
    }

    /// <summary>
    /// <code>
    /// do i = 1, 10, k
    ///     k = 1
    /// end do
    /// </code>
    /// The body changes the step, so it is computed once, in <c>i_step</c> in the for-init; the end is a literal and goes directly.
    /// </summary>
    [Fact]
    public void EmitDoLoop_VariableStepModifiedInBody_ShouldUseStepTemporary()
    {
        // Arrange
        var loop = Loop("i", Int(1), Int(10), Var("k", FortranType.Integer),
            new Assignment(Var("k", FortranType.Integer), Int(1), L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("i = 1;\nfor (int i_step = k; i_step > 0 ? i <= 10 : i >= 10; i += i_step)\n");
        cpp.ShouldNotContain("_stop");
    }

    /// <summary>
    /// <code>
    /// do i = 1, n, k
    ///     n = 0
    ///     k = 1
    /// end do
    /// </code>
    /// Both temporary variables are in the same declaration in the for-init, step then end.
    /// </summary>
    [Fact]
    public void EmitDoLoop_EndAndStepModifiedInBody_ShouldDeclareBothInForInit()
    {
        // Arrange
        var loop = Loop("i", Int(1), Var("n", FortranType.Integer), Var("k", FortranType.Integer),
            new Assignment(Var("n", FortranType.Integer), Int(0), L(3)),
            new Assignment(Var("k", FortranType.Integer), Int(1), L(4)));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldStartWith("i = 1;\nfor (int i_step = k, i_stop = n; i_step > 0 ? i <= i_stop : i >= i_stop; i += i_step)\n");
    }

    /// <summary>
    /// <code>
    /// do i = 1, i + 5       ! or a step that reads i: do i = 1, 10, i
    /// end do
    /// </code>
    /// Fortran computes the end and the step with the old value of the loop variable, before it sets
    /// <c>i = 1</c>. So the temporary variable is computed before the for, not after <c>i = 1</c> (addendum to decision
    /// More readable generated code #2). The name is unique in the unit, so no block around the loop is needed (#75).
    /// </summary>
    [Theory]
    [InlineData("end")]
    [InlineData("step")]
    public void EmitDoLoop_BoundReadsLoopVariable_ShouldComputeTemporaryBeforeSettingVariable(string bound)
    {
        // Arrange
        var readsI = Bin(BinaryOp.Add, Var("i", FortranType.Integer), Int(5), FortranType.Integer);
        var loop = bound == "end"
            ? Loop("i", Int(1), readsI, null)
            : Loop("i", Int(1), Int(10), Bin(BinaryOp.Add, Var("i", FortranType.Integer), Int(1), FortranType.Integer));

        // Act
        var cpp = Emit(loop);

        // Assert
        _diagnostics.ShouldBeEmpty();
        var temporary = bound == "end" ? "i_stop = i + 5;" : "i_step = i + 1;";
        cpp.ShouldStartWith("int " + temporary + "\nfor (i = 1; ");
        cpp.ShouldEndWith("\n}\n");
        cpp.ShouldNotContain("\t}");
    }

    // ---------------------------------------------------------------------
    // Names from CppNameMap (#75)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// do i = 1, i + 5
    /// end do
    /// do i = 1, i + 5
    /// end do
    /// </code>
    /// Both temporary variables are in the same scope (no block), so the second one gets the next free name.
    /// </summary>
    [Fact]
    public void EmitDoLoop_TwoLoopsWithTemporaries_ShouldNumberSecondName()
    {
        // Arrange
        var first = Loop("i", Int(1), Bin(BinaryOp.Add, Var("i", FortranType.Integer), Int(5), FortranType.Integer), null);
        var second = Loop("i", Int(1), Bin(BinaryOp.Add, Var("i", FortranType.Integer), Int(5), FortranType.Integer), null);

        // Act
        var cpp = Emit(first, second);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldBe(
            "int i_stop = i + 5;\nfor (i = 1; i <= i_stop; i++)\n{\n}\n" +
            "int i_stop2 = i + 5;\nfor (i = 1; i <= i_stop2; i++)\n{\n}\n");
    }

    /// <summary>
    /// <code>
    /// integer :: i_stop
    /// do i = 1, i + 5
    /// </code>
    /// A name already used by a Fortran variable is not free.
    /// </summary>
    [Fact]
    public void EmitDoLoop_TemporaryNameDeclaredInFortran_ShouldPickNextFreeName()
    {
        // Arrange
        Var("i_stop", FortranType.Integer);
        var loop = Loop("i", Int(1), Bin(BinaryOp.Add, Var("i", FortranType.Integer), Int(5), FortranType.Integer), null);

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldStartWith("int i_stop2 = i + 5;\nfor (i = 1; i <= i_stop2; i++)");
    }

    /// <summary>
    /// <code>
    /// do new = 1, 10
    /// </code>
    /// A loop variable whose name is a C++ keyword goes under the name from the map.
    /// </summary>
    [Fact]
    public void EmitDoLoop_LoopVariableIsCppKeyword_ShouldUseNameFromMap()
    {
        // Arrange
        var loop = Loop("new", Int(1), Int(10), null);

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldBe("for (new_ = 1; new_ <= 10; new_++)\n{\n}\n");
    }

    /// <summary>
    /// <code>
    /// do x = 0.0, 1.0, 0.1
    /// end do
    /// do x = 0.0, 1.0, 0.1
    /// end do
    /// </code>
    /// The counter is in the for-init, but it still gets its name from the map, so it is unique too.
    /// </summary>
    [Fact]
    public void EmitDoLoop_TwoRealLoops_ShouldNumberSecondCounter()
    {
        // Arrange
        var first = RealLoop(FortranType.Real, Real("0.0"), Real("1.0"), Real("0.1"));
        var second = RealLoop(FortranType.Real, Real("0.0"), Real("1.0"), Real("0.1"));

        // Act
        var cpp = Emit(first, second);

        // Assert
        cpp.ShouldContain("for (long x_n = f2c::tripCount<float>(x, 1.0f, 0.1f); x_n > 0; x_n--, x += 0.1f)");
        cpp.ShouldContain("for (long x_n2 = f2c::tripCount<float>(x, 1.0f, 0.1f); x_n2 > 0; x_n2--, x += 0.1f)");
    }
}
