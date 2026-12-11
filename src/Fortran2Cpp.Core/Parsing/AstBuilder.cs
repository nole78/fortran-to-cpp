using System.Collections.Immutable;
using Antlr4.Runtime;
using Antlr4.Runtime.Tree;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Grammar;
using Fortran2Cpp.Core.Diagnostics;
using Antlr4.Runtime.Misc;

public sealed class AstBuilder : FortranBaseVisitor<Node>
{
    private readonly string _file;
    private readonly DiagnosticBag _diagnostic;
    public AstBuilder(string file, DiagnosticBag diagnostics)
    {
        _file = file;
        _diagnostic = diagnostics;
    }

    private SourceSpan Span(ParserRuleContext ctx)
    {
        var s = ctx.Start;
        var e = ctx.Stop ?? ctx.Start;
        return new SourceSpan(_file, s.Line, s.Column + 1, e.Line, e.Column + e.Text.Length);
    }

    // Helper functions
    public T Build<T>(IParseTree ctx) where T : Node => (T)Visit(ctx);

    public ImmutableArray<T> BuildAll<T>(IEnumerable<IParseTree> ctxs) where T : Node =>
        ctxs.Select(Build<T>).ToImmutableArray();

    private ImmutableArray<Stmt> BuildBlock(FortranParser.BlockContext ctx) => 
        BuildAll<Stmt>(ctx.stmt());

    private ImmutableArray<Procedure> BuildContains(FortranParser.ContainsPartContext? ctx)
    {
        if (ctx == null) return ImmutableArray<Procedure>.Empty;

        return ctx.children
            .Where(c => c is FortranParser.SubroutineDefContext or FortranParser.FunctionDefContext)
            .Select(Build<Procedure>)
            .ToImmutableArray();
    }

    private ImmutableArray<Decl> BuildSpecPart(FortranParser.SpecPartContext ctx)
    {
        if (ctx.children == null) return ImmutableArray<Decl>.Empty;
        
        return ctx.children
            .Where(c => c is FortranParser.ImplicitStmtContext or FortranParser.DeclarationContext)
            .Select(Build<Decl>)
            .ToImmutableArray();
    }
    
    //This method is here only for testing purposes, it will be removed soon
    public override Node VisitExprOnly(FortranParser.ExprOnlyContext ctx) =>
        Build<Expr>(ctx.expr());

    private void CheckEndName(string unitKind, string name, ITerminalNode? endId, ParserRuleContext ctx)
    {
        if (endId == null) return;

        var endName = endId.GetText().ToLowerInvariant();
        if (endName != name)
            _diagnostic.Warning(DiagnosticCodes.EndNameMismatch,
                $"Name '{endName}' after 'end {unitKind}' does not match '{name}'",
                Span(ctx));
    }

    //Variable and literal nodes
    public override Node VisitVariable(FortranParser.VariableContext ctx) => 
        new NameExpr(ctx.ID().GetText().ToLowerInvariant(), Span(ctx));

    public override Node VisitIntLit(FortranParser.IntLitContext ctx)
    {
        var text = ctx.INT_LIT().GetText();
        var digits = text.Split('_')[0];
        return new IntLiteral(long.Parse(digits), text, Span(ctx));
    }

    public override Node VisitRealLit(FortranParser.RealLitContext ctx)
    {
        var text = ctx.REAL_LIT().GetText();
        var lower = text.ToLowerInvariant();
        var mantissa = lower.Split('_')[0];
        bool isDouble = mantissa.Contains('d') || lower.EndsWith("_8");
        return new RealLiteral(text, isDouble, Span(ctx));
    }

    public override Node VisitStringLit(FortranParser.StringLitContext ctx)
    {
        var raw = ctx.STRING_LIT().GetText();
        var quote = raw[0];
        var body = raw[1..^1].Replace(new string(quote, 2), quote.ToString());
        return new StringLiteral(body, Span(ctx));
    }

    public override Node VisitLogicalLit(FortranParser.LogicalLitContext ctx) => 
        new LogicalLiteral(ctx.LOGICAL_LIT().GetText().ToLowerInvariant() == ".true.", Span(ctx));

    //Unary operators and parentheses
    public override Node VisitParen(FortranParser.ParenContext ctx) =>
        new ParenExpr(Build<Expr>(ctx.expr()), Span(ctx));

    public override Node VisitUnary(FortranParser.UnaryContext ctx) =>
        new UnaryExpr(ctx.addOp().GetText() == "-" ? UnaryOp.Minus : UnaryOp.Plus, Build<Expr>(ctx.expr()), Span(ctx));

    public override Node VisitNot(FortranParser.NotContext ctx) =>
        new UnaryExpr(UnaryOp.Not, Build<Expr>(ctx.expr()), Span(ctx));


    //Binary operators
    private Node Bin(BinaryOp op, FortranParser.ExprContext l, FortranParser.ExprContext r, ParserRuleContext ctx) =>
        new BinaryExpr(op, Build<Expr>(l), Build<Expr>(r), Span(ctx));

    public override Node VisitPower(FortranParser.PowerContext ctx) =>
        Bin(BinaryOp.Pow, ctx.expr(0), ctx.expr(1), ctx);

    public override Node VisitMulDiv(FortranParser.MulDivContext ctx) =>
        Bin(ctx.mulOp().GetText() == "*" ? BinaryOp.Mul : BinaryOp.Div, ctx.expr(0), ctx.expr(1), ctx);

    public override Node VisitAddSub(FortranParser.AddSubContext ctx) =>
        Bin(ctx.addOp().GetText() == "+" ? BinaryOp.Add : BinaryOp.Sub, ctx.expr(0), ctx.expr(1), ctx);

    public override Node VisitConcat(FortranParser.ConcatContext ctx) =>
        Bin(BinaryOp.Concat, ctx.expr(0), ctx.expr(1), ctx);

    public override Node VisitRelational(FortranParser.RelationalContext ctx) =>
        Bin(ctx.relOp().GetText().ToLowerInvariant() switch
        {
            "==" or ".eq." => BinaryOp.Eq,
            "/=" or ".ne." => BinaryOp.Ne,
            "<" or ".lt." => BinaryOp.Lt,
            "<=" or ".le." => BinaryOp.Le,
            ">" or ".gt." => BinaryOp.Gt,
            ">=" or ".ge." => BinaryOp.Ge,
            var t => throw new InvalidOperationException($"Unknown relational operator '{t}'")
        }, ctx.expr(0), ctx.expr(1), ctx);

    public override Node VisitAnd(FortranParser.AndContext ctx) => Bin(BinaryOp.And, ctx.expr(0), ctx.expr(1), ctx);

    public override Node VisitOr(FortranParser.OrContext ctx) => Bin(BinaryOp.Or, ctx.expr(0), ctx.expr(1), ctx);

    public override Node VisitEqv(FortranParser.EqvContext ctx) =>
       Bin(ctx.eqvOp().GetText().ToLowerInvariant() == ".eqv." ? BinaryOp.Eqv : BinaryOp.Neqv,
           ctx.expr(0), ctx.expr(1), ctx);

    //Calls, indexing and array constructors
    public override Node VisitNameOrCall(FortranParser.NameOrCallContext ctx) =>
        new NameOrCall(
            ctx.callName().GetText().ToLowerInvariant(),
            ctx.subscript().Select(Subscript).ToImmutableArray(),
            Span(ctx));

    private Expr Subscript(FortranParser.SubscriptContext ctx)
    {
        if (!ctx.children.OfType<ITerminalNode>().Any())
            return Build<Expr>(ctx.expr(0));

        Expr? lower = null, upper = null, step = null;
        int colons = 0;
        foreach (var child in ctx.children)
        {
            if (child is ITerminalNode) { colons++; continue; }
            var e = Build<Expr>(child);
            if (colons == 0) lower = e;
            else if (colons == 1) upper = e;
            else step = e;
        }
        return new RangeExpr(lower, upper, step, Span(ctx));
    }

    public override Node VisitArrayConstructor(FortranParser.ArrayConstructorContext ctx) =>
        new ArrayConstructor(ctx.exprList().expr().Select(Build<Expr>).ToImmutableArray(), Span(ctx));

    public override Node VisitArrayConstructor2(FortranParser.ArrayConstructor2Context ctx) =>
        new ArrayConstructor(ctx.exprList().expr().Select(Build<Expr>).ToImmutableArray(), Span(ctx));

    //Declarations
    public override Node VisitImplicitStmt(FortranParser.ImplicitStmtContext ctx) =>
        new ImplicitNone(Span(ctx));

    public override Node VisitDeclaration(FortranParser.DeclarationContext ctx) =>
        new TypeDecl(
            Build<TypeSpec>(ctx.typeSpec()),
            BuildAll<DeclAttribute>(ctx.attr()),
            BuildAll<EntityDecl>(ctx.entityDecl()),
            Span(ctx));

    public override Node VisitTypeSpec(FortranParser.TypeSpecContext ctx)
    {
        var baseType =
            ctx.INTEGER() != null ? BaseType.Integer :
            ctx.REAL() != null ? BaseType.Real :
            ctx.DOUBLE_PRECISION() != null ? BaseType.DoublePrecision :
            ctx.LOGICAL() != null ? BaseType.Logical :
                                             BaseType.Character;

        Expr? kind = null;
        CharLength? length = null;
        var parameters = ctx.kindSelector()?.typeParam() ?? Array.Empty<FortranParser.TypeParamContext>();

        for (int i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            var name = p.ID()?.GetText().ToLowerInvariant();    // "kind", "len" or null
            bool isStar = p.expr() == null;                      // character(len=*)
            Expr? value = isStar ? null : Build<Expr>(p.expr());

            if (baseType == BaseType.Character)
            {
                if (name == "len" || (name == null && i == 0))
                    length = new CharLength(value, isStar, Span(p));
                else if (name == "kind" || (name == null && i == 1))
                    kind = value;
            }
            else if (name == "kind" || name == null)
            {
                kind = value;
            }
        }

        return new TypeSpec(baseType, kind, length, Span(ctx));
    }

    public override Node VisitAttr(FortranParser.AttrContext ctx)
    {
        if (ctx.PARAMETER() != null)
            return new ParameterAttr(Span(ctx));

        if (ctx.INTENT() != null)
        {
            var text = string.Concat(ctx.ID().Select(id => id.GetText())).ToLowerInvariant();
            Intent intent;
            switch (text)
            {
                case "in":
                    intent = Intent.In;
                    break;
                case "out":
                    intent = Intent.Out;
                    break;
                case "inout":
                    intent = Intent.InOut;
                    break;
                default:
                    _diagnostic.Error(DiagnosticCodes.InvalidIntent,
                        $"Unknown intent '{text}' (expected in, out or inout)", Span(ctx));
                    intent = Intent.In;
                    break;
            }

            return new IntentAttr(intent, Span(ctx));
        }

        if (ctx.DIMENSION() != null)
            return new DimensionAttr(BuildAll<DimSpec>(ctx.dimSpec()), Span(ctx));

        return new GenericAttr(ctx.ID(0).GetText().ToLowerInvariant(), Span(ctx));
    }

    public override Node VisitEntityDecl(FortranParser.EntityDeclContext ctx) =>
        new EntityDecl(
            ctx.ID().GetText().ToLowerInvariant(),
            BuildAll<DimSpec>(ctx.dimSpec()),
            null,         //The character length spec is not supported in phase 1, so we always return null here.                          
            ctx.expr() == null ? null : Build<Expr>(ctx.expr()),
            Span(ctx));

    public override Node VisitDimSpec(FortranParser.DimSpecContext ctx)
    {
        var exprs = ctx.expr();
        bool hasColon = ctx.children.OfType<ITerminalNode>().Any(t => t.GetText() == ":");
        Expr? lower = null, upper = null;

        //No colon means that the dimension is explicit, ex. a(10)
        if (!hasColon)
        {
            if (exprs.Length == 1) upper = Build<Expr>(exprs[0]);
        }
        else
        {
            if (exprs.Length >= 1) lower = Build<Expr>(exprs[0]);
            if (exprs.Length == 2) upper = Build<Expr>(exprs[1]);
        }

        return new DimSpec(lower, upper, Span(ctx));
    }

    //Statements
    public override Node VisitAssignmentStmt(FortranParser.AssignmentStmtContext ctx)
    {
        var exprs = ctx.expr();
        return new Assignment(Build<Expr>(exprs[0]), Build<Expr>(exprs[1]), Span(ctx));
    }

    public override Node VisitCallStmt(FortranParser.CallStmtContext ctx) =>
        new CallStmt(ctx.ID().GetText().ToLowerInvariant(), BuildAll<Expr>(ctx.expr()), Span(ctx));

    public override Node VisitPrintStmt(FortranParser.PrintStmtContext ctx)
    {
        if (ctx.ioFormat().STRING_LIT() != null)
            _diagnostic.Unsupported(DiagnosticCodes.UnsupportedIo,
                $"Formated output isn't supported currently",
                Span(ctx));

        var items = ctx.exprList() != null ?
                    BuildAll<Expr>(ctx.exprList().expr()) :
                    ImmutableArray<Expr>.Empty;

        return new PrintStmt(items, Span(ctx));
    }

    public override Node VisitWriteStmt(FortranParser.WriteStmtContext ctx)
    {
        if (ctx.ioUnit().expr() != null)
            _diagnostic.Unsupported(DiagnosticCodes.UnsupportedIo,
                $"Writing to a unit other than * isn't supported currently",
                Span(ctx.ioUnit()));

        if (ctx.ioFormat().STRING_LIT() != null)
            _diagnostic.Unsupported(DiagnosticCodes.UnsupportedIo,
                $"Formated output isn't supported currently",
                Span(ctx));

        var items = ctx.exprList() != null ?
                    BuildAll<Expr>(ctx.exprList().expr()) :
                    ImmutableArray<Expr>.Empty;

        return new PrintStmt(items, Span(ctx));
    }

    public override Node VisitReadStmt(FortranParser.ReadStmtContext ctx)
    {
        if(ctx.ioFormat().STRING_LIT() != null)
            _diagnostic.Unsupported(DiagnosticCodes.UnsupportedIo,
                $"Formated input isn't supported currently",
                Span(ctx.ioFormat()));

        if (ctx.ioUnit() != null && ctx.ioUnit().expr() != null)
            _diagnostic.Unsupported(DiagnosticCodes.UnsupportedIo,
                "Reading from a unit other than * isn't supported currently",
                Span(ctx.ioUnit()));

        var targets = ctx.exprList() != null ?
                    BuildAll<Expr>(ctx.exprList().expr()) :
                    ImmutableArray<Expr>.Empty;

        return new ReadStmt(targets, Span(ctx));
    }

    public override Node VisitExitStmt(FortranParser.ExitStmtContext ctx) =>
        new ExitStmt(ctx.ID()?.GetText().ToLowerInvariant(),
                     Span(ctx));

    public override Node VisitCycleStmt(FortranParser.CycleStmtContext ctx) =>
        new CycleStmt(ctx.ID()?.GetText().ToLowerInvariant(),
                      Span(ctx));

    public override Node VisitStopStmt(FortranParser.StopStmtContext ctx) =>
        new StopStmt(ctx.expr() != null ? Build<Expr>(ctx.expr()) : null,
                     Span(ctx));

    public override Node VisitReturnStmt(FortranParser.ReturnStmtContext ctx) =>
        new ReturnStmt(Span(ctx));

    public override Node VisitContinueStmt(FortranParser.ContinueStmtContext ctx) =>
        new ContinueStmt(Span(ctx));

    public override Node VisitLogicalIfStmt(FortranParser.LogicalIfStmtContext ctx)
    {
        var body = ImmutableArray.Create(Build<Stmt>(ctx.actionStmt()));
        var branch = new IfBranch(Build<Expr>(ctx.expr()), body, Span(ctx));
        return new IfStmt(ImmutableArray.Create(branch), null, Span(ctx));
    }

    public override Node VisitIfConstruct(FortranParser.IfConstructContext ctx)
    {
        var conditions = ctx.expr();
        var blocks = ctx.block();

        var branches = ImmutableArray.CreateBuilder<IfBranch>();
        for (int i = 0; i < conditions.Length; i++)
        {
            branches.Add(new IfBranch(
                Build<Expr>(conditions[i]),
                BuildBlock(blocks[i]),
                Span(conditions[i])));
        }

        ImmutableArray<Stmt>? elseBody =
            ctx.ELSE() != null ? BuildBlock(blocks[conditions.Length]) : null;

        return new IfStmt(branches.ToImmutable(), elseBody, Span(ctx));
    }

    public override Node VisitDoConstruct(FortranParser.DoConstructContext ctx)
    {
        var exprs = ctx.expr();

        //null because phase 1 doesn't support named loops
        return new DoLoop(
            null,
            ctx.ID().GetText().ToLowerInvariant(),
            Build<Expr>(exprs[0]),
            Build<Expr>(exprs[1]),
            exprs.Length == 3 ? Build<Expr>(exprs[2]) : null,
            BuildBlock(ctx.block()),
            Span(ctx));
    }

    public override Node VisitDoWhileConstruct(FortranParser.DoWhileConstructContext ctx) =>
        new DoWhile(
            null,
            Build<Expr>(ctx.expr()),
            BuildBlock(ctx.block()),
            Span(ctx));

    public override Node VisitDoInfiniteConstruct(FortranParser.DoInfiniteConstructContext ctx) =>
        new DoInfinite(null, 
            BuildBlock(ctx.block()), 
            Span(ctx));

    public override Node VisitUnsupportedStmt(FortranParser.UnsupportedStmtContext ctx)
    {
        //Taking the first token as the keyword
        var first = ctx.Start;
        //Last marks the place where the statement ends
        var last = ctx.eos().Start;

        var input = first.InputStream;
        //Getting the entire text of the unsupported statement
        var text = input.GetText(new Antlr4.Runtime.Misc.Interval(first.StartIndex, last.StartIndex - 1)).Trim();

        return new UnsupportedStmt(first.Text.ToLowerInvariant(), text, Span(ctx));
    }

    //Program units
    public override Node VisitCompilationUnit(FortranParser.CompilationUnitContext ctx) =>
        new CompilationUnit(_file, BuildAll<ProgramUnit>(ctx.programUnit()), Span(ctx));

    public override Node VisitMainProgram(FortranParser.MainProgramContext ctx)
    {
        var name = ctx.ID() != null ? ctx.ID().GetText().ToLowerInvariant() : "main";
        CheckEndName("program", name, ctx.endProgram().ID(), ctx);
        return new MainProgram(
            name,
            BuildSpecPart(ctx.specPart()),
            BuildBlock(ctx.execPart().block()),
            BuildContains(ctx.containsPart()),
            Span(ctx));
    }

    // RECURSIVE does not change the translation (a C++ function may call itself), so it is not recorded in the AST
    private void CheckPrefix(FortranParser.ProcPrefixContext? prefix)
    {
        if (prefix != null && !prefix.GetText().Equals("recursive", StringComparison.OrdinalIgnoreCase))
            _diagnostic.Error(DiagnosticCodes.SyntaxError,
                $"Expected 'recursive' but found '{prefix.GetText()}'", Span(prefix));
    }

    public override Node VisitSubroutineDef(FortranParser.SubroutineDefContext ctx)
    {
        var ids = ctx.ID();
        var name = ids[0].GetText().ToLowerInvariant();
        CheckEndName("subroutine", name, ids.Length > 1 ? ids[1] : null, ctx);
        CheckPrefix(ctx.procPrefix());

        var parameters = ctx.paramList() == null
        ? ImmutableArray<string>.Empty
        : ctx.paramList().ID().Select(id => id.GetText().ToLowerInvariant()).ToImmutableArray();

        return new Subroutine(
            name,
            parameters,
            BuildSpecPart(ctx.specPart()),
            BuildBlock(ctx.execPart().block()),
            BuildContains(ctx.containsPart()),  //SemanticAnalyzer reports it as unsupported
            Span(ctx));
    }

    public override Node VisitFunctionDef(FortranParser.FunctionDefContext ctx)
    {
        var ids = ctx.ID();
        var name = ids[0].GetText().ToLowerInvariant();
        CheckEndName("function", name, ids.Length > 1 ? ids[1] : null, ctx);
        CheckPrefix(ctx.procPrefix());

        var parameters = ctx.paramList() == null
        ? ImmutableArray<string>.Empty
        : ctx.paramList().ID().Select(id => id.GetText().ToLowerInvariant()).ToImmutableArray();

        TypeSpec? prefix = ctx.typeSpec() == null ? null : Build<TypeSpec>(ctx.typeSpec());

        string? resultName = null;
        if (ctx.resultClause() != null)
        {
            var resultIds = ctx.resultClause().ID();
            if (resultIds[0].GetText().ToLowerInvariant() != "result")
                _diagnostic.Error(DiagnosticCodes.SyntaxError,
                    $"Expected 'result' but found '{resultIds[0].GetText()}'", Span(ctx.resultClause()));
            else
                resultName = resultIds[1].GetText().ToLowerInvariant();
        }

        return new Function(
            name,
            parameters,
            prefix,
            resultName,
            BuildSpecPart(ctx.specPart()),
            BuildBlock(ctx.execPart().block()),
            BuildContains(ctx.containsPart()),
            Span(ctx));
    }
}