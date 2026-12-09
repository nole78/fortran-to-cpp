using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Statements;

// DO petlja sa brojačem (#15, #51).
public partial class StmtEmitterTests
{
    // ---------------------------------------------------------------------
    // DO (#15). Ponašanje (broj prolaza, negativan korak, prazna petlja, vrednost posle petlje)
    // proveravaju E2E testovi. Oblik for-a propisuje odluka „Čitljiviji generisani kod” #2:
    // privremene promenljive samo kad su potrebne. Imena (i_stop, i_step, x_n) daje CppNameMap (#75).
    // ---------------------------------------------------------------------

    /// <summary>DO petlja vezana za promenljivu petlje, kao što radi SemanticAnalyzer.</summary>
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
    /// sa telom <c>print *, i</c>. Sve su podržane petlje, pa nema dijagnostika, a telo je napisano tačno jednom.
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
    /// Prazno telo: nema dijagnostika, a naredba posle petlje je na nivou petlje (blok je zatvoren).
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
    /// EXIT u DO petlji je <c>break</c>.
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
    /// Nepodržana naredba u telu petlje se prijavljuje na svom mestu (odluka od 2026-12-02 #1).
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
    /// i isto sa <c>double precision :: x</c>. Promenljiva petlje koja nije INTEGER se podržava preko broja
    /// prolaza (#51, odluka od 2026-12-09), pa CodeGen ne prijavljuje dijagnostike.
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

    // DO petlja sa REAL ili DOUBLE PRECISION promenljivom (#51)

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
    /// i isto sa <c>double precision</c>. Broj prolaza računa <c>f2c::tripCount</c> u tipu promenljive.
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
    /// Uslov <c>x &lt;= kraj</c> gomila grešku zaokruživanja i daje drugačiji broj prolaza od gfortrana.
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
    /// Brojač i promenljiva se pomeraju u for-increment-u, pa ih <c>continue</c> ne preskače.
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
    /// do x = 1, 3, 1.5d0    ! integer start, double korak
    /// </code>
    /// Granice drugog tipa se pretvaraju u tip promenljive kao u dodeli: <c>Cast</c> (integer u real,
    /// real u double) je <c>static_cast</c> bez F2C4001.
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
    /// Telo menja korak, pa se on računa jednom u <c>x_step</c>, pre <c>x = start</c> i bez bloka oko petlje (#75).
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
    /// Kraj se čita jednom, u <c>tripCount</c> pre prvog prolaza, pa izmena u telu ne utiče na njega:
    /// ide direktno, bez <c>x_stop</c> i bez bloka.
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
    /// Poziv funkcije koja ne čita <c>x</c> u kraju takođe ide direktno u <c>tripCount</c>.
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
    /// Kraj čita promenljivu petlje: računa se sa starom vrednošću, pre <c>x = start</c>.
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
    /// Literali za granice: običan for, bez bloka oko petlje i bez privremenih promenljivih
    /// (odluke, Čitljiviji generisani kod #2).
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
    /// do i = 1, 10[, korak]
    /// </code>
    /// Korak koji je celobrojni literal ima poznat znak: uslov je <c>&lt;=</c> ili <c>&gt;=</c>, bez provere
    /// u toku rada, a pomeraj je <c>i++</c>, <c>i--</c>, <c>i += k</c> ili <c>i -= k</c>.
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
    /// Imenovana konstanta kao korak ima poznat znak, a u pomeraju ostaje njeno ime.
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
    /// Kraj je promenljiva koju telo ne menja, pa ide direktno u uslov.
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
    ///     n = 0                 ! ili: read *, n / if (...) n = 0 / a(1) kao kraj / do n = 1, 2
    /// end do
    /// </code>
    /// Kad telo može da promeni kraj, on se računa jednom, u <c>i_stop</c>, pa broj prolaza ostaje isti
    /// (Kontrola toka #1). Promenljiva petlje se postavlja pre for-a, a <c>i_stop</c> se deklariše u
    /// for-init, pa blok oko petlje nije potreban.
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
    /// Element niza (i poziv funkcije) u kraju se uvek računa u <c>i_stop</c>.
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
    /// Znak promenljivog koraka se zna tek u toku rada, pa uslov ima proveru (Kontrola toka #1). Telo ne
    /// menja <c>k</c>, pa privremena promenljiva nije potrebna.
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
    /// Telo menja korak, pa se on računa jednom, u <c>i_step</c> u for-init; kraj je literal i ide direktno.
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
    /// Obe privremene promenljive su u istoj deklaraciji u for-init, korak pa kraj.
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
    /// do i = 1, i + 5       ! ili korak koji čita i: do i = 1, 10, i
    /// end do
    /// </code>
    /// Fortran računa kraj i korak sa starom vrednošću promenljive petlje, pre nego što postavi
    /// <c>i = 1</c>. Zato se privremena promenljiva računa pre for-a, a ne posle <c>i = 1</c> (dopuna odluke
    /// Čitljiviji generisani kod #2). Ime je jedinstveno u jedinici, pa blok oko petlje ne treba (#75).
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
    // Imena iz CppNameMap (#75)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// do i = 1, i + 5
    /// end do
    /// do i = 1, i + 5
    /// end do
    /// </code>
    /// Obe privremene promenljive su u istom opsegu (bez bloka), pa druga dobija sledeće slobodno ime.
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
    /// Ime koje već koristi promenljiva iz Fortrana nije slobodno.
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
    /// Promenljiva petlje čije je ime C++ ključna reč ide pod imenom iz mape.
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
    /// Brojač je u for-init, ali ime ipak dobija iz mape, pa je i ono jedinstveno.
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
