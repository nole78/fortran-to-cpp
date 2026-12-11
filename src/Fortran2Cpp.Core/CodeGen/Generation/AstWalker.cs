using Fortran2Cpp.Core.Ast;

namespace Fortran2Cpp.Core.CodeGen.Generation;

/// <summary>Walks statements and expressions for analyses in CodeGen (host variables, what a loop body changes).</summary>
internal static class AstWalker
{
    /// <summary>All statements, including those in nested blocks.</summary>
    public static IEnumerable<Stmt> Statements(IEnumerable<Stmt> body)
    {
        foreach (var stmt in body)
        {
            yield return stmt;

            IEnumerable<Stmt> nested = stmt switch
            {
                IfStmt ifStmt => ifStmt.Branches.SelectMany(branch => branch.Body)
                    .Concat(ifStmt.Else is { } elseBody ? elseBody : []),
                DoLoop loop => loop.Body,
                DoWhile loop => loop.Body,
                DoInfinite loop => loop.Body,
                _ => [],
            };
            foreach (var inner in Statements(nested))
                yield return inner;
        }
    }

    /// <summary>The statement's own expressions, without expressions from nested statements.</summary>
    public static IEnumerable<Expr> Expressions(Stmt stmt) => stmt switch
    {
        Assignment assignment => [assignment.Target, assignment.Value],
        CallStmt call => call.Args,
        IfStmt ifStmt => ifStmt.Branches.Select(branch => branch.Condition),
        DoLoop { Step: { } step } loop => [loop.Start, loop.End, step],
        DoLoop loop => [loop.Start, loop.End],
        DoWhile loop => [loop.Condition],
        PrintStmt print => print.Items,
        ReadStmt read => read.Targets,
        StopStmt { Code: { } code } => [code],
        _ => [],
    };

    /// <summary>An expression and all of its subexpressions.</summary>
    public static IEnumerable<Expr> SubExpressions(Expr expr)
    {
        yield return expr;

        IEnumerable<Expr> children = expr switch
        {
            ParenExpr paren => [paren.Inner],
            UnaryExpr unary => [unary.Operand],
            BinaryExpr binary => [binary.Left, binary.Right],
            NameOrCall call => call.Args,
            RangeExpr range => new[] { range.Lower, range.Upper, range.Step }.OfType<Expr>(),
            ArrayConstructor constructor => constructor.Items,
            _ => [],
        };
        foreach (var child in children)
        foreach (var inner in SubExpressions(child))
            yield return inner;
    }
}
