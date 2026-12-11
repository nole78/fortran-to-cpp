using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Statements;

// A DO loop with a counter (decisions.md, "CodeGen control flow" and "More readable generated code" #2).
public partial class StmtEmitter
{
    #region DoLoop
    private void Emit(DoLoop doLoop)
    {
        // Start, end and step are converted to the loop variable's type, like a value in an assignment
        // (gfortran: do i = 1.9, 4.9 is do i = 1, 4).
        var loopVariable = (VariableSymbol)model.GetSymbol(doLoop)!;
        var variableType = loopVariable.Type;
        // REAL and DOUBLE PRECISION go through the trip count (#51, decision from 2026-12-09)
        if (variableType.Base != BaseType.Integer)
        {
            EmitRealDoLoop(doLoop, loopVariable);
            return;
        }
        var cppType = TypeMapper.ToCppType(variableType);
        var step = doLoop.Step is null? "1" : EmitConverted(doLoop.Step, variableType, doLoop.Span);
        var stop = EmitConverted(doLoop.End, variableType, doLoop.Span);
        var start = EmitConverted(doLoop.Start, variableType, doLoop.Span);
        // The body analysis works with the Fortran name, and the C++ name from the map goes into the code
        var fortranName = doLoop.Var;
        var variable = exprEmitter.NameOf(loopVariable);

        // Temporary variables only when they are needed. The trip count is the same as when the end
        // and the step are computed once, because an expression that goes directly into the for cannot
        // change while the loop runs.
        var modified = ModifiedNames(doLoop.Body);
        var stopIsStable = IsStable(doLoop.End, fortranName, modified);
        var stepIsStable = doLoop.Step is null || IsStable(doLoop.Step, fortranName, modified);
        var stopExpr = stopIsStable ? stop : Temporary(doLoop, loopVariable, "stop");
        var stepExpr = stepIsStable ? step : Temporary(doLoop, loopVariable, "step");
        var stepSign = doLoop.Step is null ? 1 : KnownSign(doLoop.Step);

        string condition, increment;
        if (stepSign != 0)
        {
            // The sign of the step is known at translation time, so the condition has no run-time check
            condition = stepSign > 0 ? $"{variable} <= {stopExpr}" : $"{variable} >= {stopExpr}";
            increment = Increment(variable, doLoop.Step, stepExpr);
        }
        else
        {
            // The sign is known only at run time (e.g. the step is a variable), Control flow #1
            condition = $"{stepExpr} > 0 ? {variable} <= {stopExpr} : {variable} >= {stopExpr}";
            increment = $"{variable} += {stepExpr}";
        }

        // Temporary variables for an end and a step that the body can change
        var temporaries = new List<string>();
        if (!stepIsStable)
            temporaries.Add($"{stepExpr} = {step}");
        if (!stopIsStable)
            temporaries.Add($"{stopExpr} = {stop}");

        if (temporaries.Count == 0)
        {
            WriteFor($"{variable} = {start}", condition, increment, doLoop.Body);
            return;
        }

        var readsLoopVariable = (!stopIsStable && ReadsVariable(doLoop.End, fortranName))
                                || (!stepIsStable && doLoop.Step is not null && ReadsVariable(doLoop.Step, fortranName));
        if (!readsLoopVariable)
        {
            // The loop variable is set before the for, and the temporary variables are declared in the for-init
            // (decisions, More readable generated code #2 and the addition from 2026-12-05)
            writer.WriteLine($"{variable} = {start};");
            WriteFor($"{cppType} {string.Join(", ", temporaries)}", condition, increment, doLoop.Body);
            return;
        }

        // The end or the step reads the loop variable (do i = 1, i + 5): Fortran computes them with the old value,
        // before setting i = start, so they are computed before the for. The name is unique within the unit (CppNameMap),
        // so no block around the loop is needed (#75)
        foreach (var temporary in temporaries)
            writer.WriteLine($"{cppType} {temporary};");
        WriteFor($"{variable} = {start}", condition, increment, doLoop.Body);
    }

    /// <summary>
    /// A DO loop with a REAL or DOUBLE PRECISION variable (#51). <c>f2c::tripCount</c> computes the trip count
    /// using gfortran's formula, and the variable is only incremented by the step. Both increments are in the for-increment,
    /// so <c>continue</c> does not skip them, and <c>break</c> leaves the variable at that iteration's value.
    /// The end is read exactly once, in <c>tripCount</c> before the first iteration, so the body cannot change it, and
    /// <c>x_stop</c> is needed only when the end reads the loop variable (it must be computed before <c>x = start</c>).
    /// <c>x_step</c> is needed when it is not stable, because the step is added on every iteration. Temporary variables
    /// are computed before <c>x = start</c>, without a block, because their names are unique within the unit (#75).
    /// </summary>
    private void EmitRealDoLoop(DoLoop doLoop, VariableSymbol loopVariable)
    {
        var variableType = loopVariable.Type;
        var cppType = TypeMapper.ToCppType(variableType);
        var fortranName = doLoop.Var;
        var variable = exprEmitter.NameOf(loopVariable);
        var start = EmitConverted(doLoop.Start, variableType, doLoop.Span);
        var stop = EmitConverted(doLoop.End, variableType, doLoop.Span);
        var step = doLoop.Step is null ? "1" : EmitConverted(doLoop.Step, variableType, doLoop.Span);

        var modified = ModifiedNames(doLoop.Body);
        var stopIsStable = !ReadsVariable(doLoop.End, fortranName);
        var stepIsStable = doLoop.Step is null || IsStable(doLoop.Step, fortranName, modified);
        var stopExpr = stopIsStable ? stop : Temporary(doLoop, loopVariable, "stop");
        var stepExpr = stepIsStable ? step : Temporary(doLoop, loopVariable, "step");
        var counter = Temporary(doLoop, loopVariable, "n");

        var increment = doLoop.Step is null ? $"{counter}--, {variable}++" : $"{counter}--, {variable} += {stepExpr}";
        var init = $"long {counter} = f2c::tripCount<{cppType}>({variable}, {stopExpr}, {stepExpr})";
        var condition = $"{counter} > 0";

        if (!stepIsStable)
            writer.WriteLine($"{cppType} {stepExpr} = {step};");
        if (!stopIsStable)
            writer.WriteLine($"{cppType} {stopExpr} = {stop};");
        writer.WriteLine($"{variable} = {start};");
        WriteFor(init, condition, increment, doLoop.Body);
    }

    /// <summary>
    /// The name of a loop temporary: <c>i_stop</c>, <c>i_step</c> or <c>x_n</c>, and if that is taken
    /// <c>i_stop2</c>... (<see cref="CppNameMap.Generated"/>, decision from 2026-12-09 #75).
    /// </summary>
    private string Temporary(DoLoop doLoop, VariableSymbol loopVariable, string suffix) =>
        exprEmitter.Names.Generated(scope?.Unit ?? loopVariable.Owner, doLoop,
            $"{exprEmitter.NameOf(loopVariable)}_{suffix}");
    #endregion

    #region DoLoop Helpers
    private void WriteFor(string init, string condition, string increment, IEnumerable<Stmt> body)
    {
        writer.OpenBlock($"for ({init}; {condition}; {increment})");
        foreach (var stmt in body)
        {
            Emit(stmt);
        }
        writer.CloseBlock();
    }
    // i++ / i-- / i += k / i -= k for a step with a known sign; for a named constant its name stays (i += k)
    private static string Increment(string variable, Expr? step, string stepExpr)
    {
        var literal = step is null ? 1 : IntegerLiteralValue(step);
        return literal switch
        {
            1 => $"{variable}++",
            -1 => $"{variable}--",
            > 0 => $"{variable} += {literal}",
            < 0 => $"{variable} -= {-literal}",
            _ => $"{variable} += {stepExpr}",
        };
    }
    // Whether the expression reads the variable with the given name (also as an index, an argument or a host variable of a function)
    private bool ReadsVariable(Expr expr, string name) => expr switch
    {
        NameExpr n => n.Name == name,
        NameOrCall call => call.Name == name || call.Args.Any(arg => ReadsVariable(arg, name))
                           || HostNamesOf(model.GetSymbol(call) as UnitSymbol).Contains(name),
        ParenExpr paren => ReadsVariable(paren.Inner, name),
        UnaryExpr unary => ReadsVariable(unary.Operand, name),
        BinaryExpr binary => ReadsVariable(binary.Left, name) || ReadsVariable(binary.Right, name),
        _ => false,
    };
    /// <summary>
    /// The sign of a step that is an integer constant (a literal, <c>-literal</c> or <c>PARAMETER</c>): 1 or -1.
    /// 0 when the sign is not known at translation time, including a step of 0 (gfortran then reports a run-time error).
    /// </summary>
    private int KnownSign(Expr step)
    {
        if (model.GetType(step).Base != BaseType.Integer)
            return 0;
        var value = IntegerLiteralValue(step) ?? model.GetConstantValue(step) switch
        {
            long l => l,
            int i => i,
            _ => (long?)null,
        };
        return value is { } v ? Math.Sign(v) : 0;
    }
    // The value of an integer literal, also with a unary + or - (e.g. -2); null for everything else
    private static long? IntegerLiteralValue(Expr expr) => expr switch
    {
        IntLiteral literal => literal.Value,
        UnaryExpr { Op: UnaryOp.Minus, Operand: IntLiteral literal } => -literal.Value,
        UnaryExpr { Op: UnaryOp.Plus, Operand: IntLiteral literal } => literal.Value,
        ParenExpr paren => IntegerLiteralValue(paren.Inner),
        _ => null,
    };
    /// <summary>
    /// Whether a bound expression can go directly into the <c>for</c>: the loop body cannot change its value.
    /// It must not contain the loop variable, a function call or an array element (<c>NameOrCall</c>), and none
    /// of its variables may change in the body.
    /// </summary>
    private bool IsStable(Expr expr, string loopVariable, IReadOnlySet<string>? modified)
    {
        // A constant (a literal, a PARAMETER, an expression of them) does not change, whatever the body does
        if (model.GetConstantValue(expr) is not null)
            return true;
        if (modified is null)
            return IsConstantShape(expr);

        return expr switch
        {
            IntLiteral or RealLiteral or LogicalLiteral or StringLiteral => true,
            NameExpr name => name.Name != loopVariable && !modified.Contains(name.Name),
            ParenExpr paren => IsStable(paren.Inner, loopVariable, modified),
            UnaryExpr unary => IsStable(unary.Operand, loopVariable, modified),
            BinaryExpr binary => IsStable(binary.Left, loopVariable, modified)
                                 && IsStable(binary.Right, loopVariable, modified),
            _ => false,
        };
    }
    // When it is not known what the body changes, only literals go in directly
    private static bool IsConstantShape(Expr expr) => expr switch
    {
        IntLiteral or RealLiteral or LogicalLiteral or StringLiteral => true,
        ParenExpr paren => IsConstantShape(paren.Inner),
        UnaryExpr unary => IsConstantShape(unary.Operand),
        BinaryExpr binary => IsConstantShape(binary.Left) && IsConstantShape(binary.Right),
        _ => false,
    };
    /// <summary>
    /// Names of the variables the loop body changes: an assignment target, a <c>READ</c> target, the variable of a nested
    /// <c>DO</c> loop, a call argument and a host variable of a called procedure (More readable generated code #2),
    /// also in nested blocks. Function calls are looked for in all expressions of the body. <c>null</c> when the body has
    /// a statement for which this is not known, so nothing can be relied on.
    /// </summary>
    private IReadOnlySet<string>? ModifiedNames(IEnumerable<Stmt> body)
    {
        var names = new HashSet<string>();
        foreach (var stmt in AstWalker.Statements(body))
        {
            switch (stmt)
            {
                case Assignment assignment:
                    AddVariable(assignment.Target);
                    break;
                case ReadStmt read:
                    foreach (var target in read.Targets)
                        AddVariable(target);
                    break;
                case DoLoop loop:
                    names.Add(loop.Var);
                    break;
                case CallStmt call:
                    AddCall(call.Args, model.GetSymbol(call) as UnitSymbol);
                    break;
                case DoWhile or DoInfinite or IfStmt or PrintStmt or ExitStmt or CycleStmt or ContinueStmt
                    or ReturnStmt or StopStmt:
                    break;
                default:
                    return null;
            }

            foreach (var expr in AstWalker.Expressions(stmt).SelectMany(AstWalker.SubExpressions))
            {
                if (expr is NameOrCall call && model.GetSymbol(call) is UnitSymbol function)
                    AddCall(call.Args, function);
            }
        }
        return names;

        // A variable or an array element; other expressions are passed as a copy
        void AddVariable(Expr expr)
        {
            if (expr is NameExpr name)
                names.Add(name.Name);
            else if (expr is NameOrCall element)
                names.Add(element.Name);
        }

        void AddCall(IEnumerable<Expr> args, UnitSymbol? callee)
        {
            foreach (var arg in args)
                AddVariable(arg);
            names.UnionWith(HostNamesOf(callee));
        }
    }

    private IEnumerable<string> HostNamesOf(UnitSymbol? callee) =>
        scope is null || callee is null ? [] : scope.Hosts.Of(callee).Select(variable => variable.Name);
    #endregion
}
