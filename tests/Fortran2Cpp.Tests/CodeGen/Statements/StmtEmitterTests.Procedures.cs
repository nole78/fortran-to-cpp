using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.CodeGen.Statements;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Statements;

/// <summary>Issue #17: CALL, RETURN, STOP and a DO loop whose bounds a call can change.</summary>
public partial class StmtEmitterTests
{
    // An emitter in a unit: RETURN knows what it returns, and calls know what they change
    private string EmitIn(UnitSymbol unit, params Stmt[] statements)
    {
        var model = _builder.Build();
        var scope = new ProcedureScope(unit, new HostVariableAnalyzer(model, _program));
        var emitter = new StmtEmitter(_writer, new ExprEmitter(_diagnostics, model, scope), _diagnostics, model, scope);
        foreach (var stmt in statements)
            emitter.Emit(stmt);
        return _writer.GetCode();
    }

    /// <summary><code>return</code> u potprogramu.</summary>
    [Fact]
    public void EmitReturn_InSubroutine_ShouldReturnWithoutValue()
    {
        // Arrange
        var unit = _builder.DeclareUnit(new Subroutine("s", [], [], [], [], L(1)));

        // Act
        var cpp = EmitIn(unit, new ReturnStmt(L(2)));

        // Assert
        cpp.ShouldBe("return;\n");
    }

    /// <summary><code>function f() result(r)  ...  return</code> (contract #14).</summary>
    [Fact]
    public void EmitReturn_InFunction_ShouldReturnResult()
    {
        // Arrange
        var unit = _builder.DeclareUnit(new Function("f", [], null, "r", [], [], [], L(1)));
        _builder.DeclareVariable(unit, "r", FortranType.Integer, VariableKind.FunctionResult);

        // Act
        var cpp = EmitIn(unit, new ReturnStmt(L(2)));

        // Assert
        cpp.ShouldBe("return r;\n");
    }

    /// <summary><code>stop</code></summary>
    [Fact]
    public void EmitStop_WithoutCode_ShouldCallStop()
    {
        // Act
        var cpp = Emit(new StopStmt(null, L(2)));

        // Assert
        cpp.ShouldBe("stop();\n");
    }

    /// <summary><code>stop 2</code></summary>
    [Fact]
    public void EmitStop_WithIntegerCode_ShouldPassCode()
    {
        // Arrange
        var stmt = new StopStmt(Int(2), L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("stop(2);\n");
    }

    /// <summary><code>stop 'kraj'</code></summary>
    [Fact]
    public void EmitStop_WithText_ShouldPassStringLiteral()
    {
        // Arrange
        var stmt = new StopStmt(Str("kraj"), L(2));

        // Act
        var cpp = Emit(stmt);

        // Assert
        cpp.ShouldBe("stop(\"kraj\");\n");
    }

    /// <summary><code>call s(n)</code></summary>
    [Fact]
    public void EmitCall_SubroutineWithArgument_ShouldCallIt()
    {
        // Arrange
        var callee = _builder.DeclareUnit(new Subroutine("s", ["x"], [], [], [], L(1)));
        _builder.DeclareVariable(callee, "x", FortranType.Integer, VariableKind.Dummy);
        var call = new CallStmt("s", [Var("n", FortranType.Integer)], L(2));
        _builder.Bind(call, callee);

        // Act
        var cpp = Emit(call);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldBe("s(n);\n");
    }

    /// <summary>
    /// <code>
    /// do i = 1, n
    ///     call s(n)
    /// end do
    /// </code>
    /// A call argument can change, so the end is computed once (More readable generated code #2).
    /// </summary>
    [Fact]
    public void EmitDoLoop_EndPassedToCall_ShouldUseTemporary()
    {
        // Arrange
        var callee = _builder.DeclareUnit(new Subroutine("s", ["x"], [], [], [], L(1)));
        _builder.DeclareVariable(callee, "x", FortranType.Integer, VariableKind.Dummy);
        var call = new CallStmt("s", [Var("n", FortranType.Integer)], L(3));
        _builder.Bind(call, callee);
        var loop = Loop("i", Int(1), Var("n", FortranType.Integer), null, call);

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldContain("_stop = n");
    }

    /// <summary>
    /// <code>
    /// do i = 1, n
    ///     call outer()        ! outer calls inner, and inner changes n from the program
    /// end do
    /// </code>
    /// A host variable of a called procedure is treated as changed, also through other procedures.
    /// </summary>
    [Fact]
    public void EmitDoLoop_EndIsHostVariableOfCalledProcedure_ShouldUseTemporary()
    {
        // Arrange
        var end = Var("n", FortranType.Integer);
        var target = Var("n", FortranType.Integer);
        var innerCall = new CallStmt("inner", [], L(8));
        var outer = _builder.DeclareUnit(new Subroutine("outer", [], [], [innerCall], [], L(7)), _program);
        var inner = _builder.DeclareUnit(
            new Subroutine("inner", [], [], [new Assignment(target, Int(1), L(10))], [], L(9)), _program);
        var call = new CallStmt("outer", [], L(3));
        _builder.Bind(call, outer).Bind(innerCall, inner);
        var loop = Loop("i", Int(1), end, null, call);

        // Act
        var cpp = EmitIn(_program, loop);

        // Assert
        cpp.ShouldContain("_stop = n");
        cpp.ShouldContain("outer(n);");
    }

    /// <summary>
    /// <code>
    /// do i = 1, n
    ///     print *, f(n)       ! a function call in an expression
    /// end do
    /// </code>
    /// </summary>
    [Fact]
    public void EmitDoLoop_EndPassedToFunctionInExpression_ShouldUseTemporary()
    {
        // Arrange
        var callee = _builder.DeclareUnit(new Function("f", ["x"], null, "r", [], [], [], L(1)));
        _builder.DeclareVariable(callee, "x", FortranType.Integer, VariableKind.Dummy);
        var function = new NameOrCall("f", [Var("n", FortranType.Integer)], L(3));
        _builder.Bind(function, callee).SetKind(function, NameOrCallKind.FunctionCall)
            .SetType(function, FortranType.Integer);
        var loop = Loop("i", Int(1), Var("n", FortranType.Integer), null, new PrintStmt([function], L(3)));

        // Act
        var cpp = Emit(loop);

        // Assert
        cpp.ShouldContain("_stop = n");
    }
}
