using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Statements;

// DO petlja sa brojačem (odluke.md, „Kontrola toka u CodeGen-u” i „Čitljiviji generisani kod” #2).
public partial class StmtEmitter
{
    #region DoLoop
    private void Emit(DoLoop doLoop)
    {
        // Start, kraj i korak se pretvaraju u tip promenljive petlje, kao vrednost u dodeli
        // (gfortran: do i = 1.9, 4.9 je do i = 1, 4).
        var loopVariable = (VariableSymbol)model.GetSymbol(doLoop)!;
        var variableType = loopVariable.Type;
        // REAL i DOUBLE PRECISION idu preko broja prolaza (#51, odluka od 2026-12-09)
        if (variableType.Base != BaseType.Integer)
        {
            EmitRealDoLoop(doLoop, loopVariable);
            return;
        }
        var cppType = TypeMapper.ToCppType(variableType);
        var step = doLoop.Step is null? "1" : EmitConverted(doLoop.Step, variableType, doLoop.Span);
        var stop = EmitConverted(doLoop.End, variableType, doLoop.Span);
        var start = EmitConverted(doLoop.Start, variableType, doLoop.Span);
        // Analiza tela radi sa Fortran imenom, a u kod ide C++ ime iz mape
        var fortranName = doLoop.Var;
        var variable = exprEmitter.NameOf(loopVariable);

        // Privremene promenljive samo kad su potrebne. Broj prolaza je isti kao kad se kraj
        //  i korak računaju jednom, jer izraz koji ide direktno u for ne može da se
        // promeni dok petlja radi.
        var modified = ModifiedNames(doLoop.Body);
        var stopIsStable = IsStable(doLoop.End, fortranName, modified);
        var stepIsStable = doLoop.Step is null || IsStable(doLoop.Step, fortranName, modified);
        var stopExpr = stopIsStable ? stop : Temporary(doLoop, loopVariable, "stop");
        var stepExpr = stepIsStable ? step : Temporary(doLoop, loopVariable, "step");
        var stepSign = doLoop.Step is null ? 1 : KnownSign(doLoop.Step);

        string condition, increment;
        if (stepSign != 0)
        {
            // Znak koraka se zna pri prevođenju, pa uslov nema proveru u toku rada
            condition = stepSign > 0 ? $"{variable} <= {stopExpr}" : $"{variable} >= {stopExpr}";
            increment = Increment(variable, doLoop.Step, stepExpr);
        }
        else
        {
            // Znak se zna tek u toku rada (npr. korak je promenljiva), Kontrola toka #1
            condition = $"{stepExpr} > 0 ? {variable} <= {stopExpr} : {variable} >= {stopExpr}";
            increment = $"{variable} += {stepExpr}";
        }

        // Privremene promenljive za kraj i korak koji telo može da promeni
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
            // Promenljiva petlje se postavlja pre for-a, a privremene promenljive se deklarišu u for-init
            // (odluke, Čitljiviji generisani kod #2 i dopuna od 2026-12-05)
            writer.WriteLine($"{variable} = {start};");
            WriteFor($"{cppType} {string.Join(", ", temporaries)}", condition, increment, doLoop.Body);
            return;
        }

        // Kraj ili korak čita promenljivu petlje (do i = 1, i + 5): Fortran ih računa sa starom vrednošću,
        // pre nego što postavi i = start, pa se računaju pre for-a. Ime je jedinstveno u jedinici (CppNameMap),
        // pa blok oko petlje ne treba (#75)
        foreach (var temporary in temporaries)
            writer.WriteLine($"{cppType} {temporary};");
        WriteFor($"{variable} = {start}", condition, increment, doLoop.Body);
    }

    /// <summary>
    /// DO petlja sa REAL ili DOUBLE PRECISION promenljivom (#51). Broj prolaza računa <c>f2c::tripCount</c>
    /// po formuli gfortrana, a promenljiva se samo povećava za korak. Oba povećanja su u for-increment-u,
    /// pa ih <c>continue</c> ne preskače, a <c>break</c> ostavlja promenljivu na vrednosti tog prolaza.
    /// Kraj se čita tačno jednom, u <c>tripCount</c> pre prvog prolaza, pa telo ne može da ga promeni i
    /// <c>x_stop</c> treba samo kad kraj čita promenljivu petlje (mora da se računa pre <c>x = start</c>).
    /// <c>x_step</c> treba kad nije stabilan, jer se korak dodaje u svakom prolazu. Privremene promenljive
    /// se računaju pre <c>x = start</c>, bez bloka, jer im je ime jedinstveno u jedinici (#75).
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
    /// Ime privremene promenljive petlje: <c>i_stop</c>, <c>i_step</c> ili <c>x_n</c>, a ako je zauzeto
    /// <c>i_stop2</c>... (<see cref="CppNameMap.Generated"/>, odluka od 2026-12-09 #75).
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
    // i++ / i-- / i += k / i -= k za korak čiji se znak zna; za imenovanu konstantu ostaje njeno ime (i += k)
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
    // Da li izraz čita promenljivu sa datim imenom (i kao indeks, argument ili host promenljiva funkcije)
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
    /// Znak koraka koji je celobrojna konstanta (literal, <c>-literal</c> ili <c>PARAMETER</c>): 1 ili -1.
    /// 0 kad se znak ne zna pri prevođenju, uključujući korak 0 (gfortran tada prijavljuje grešku u toku rada).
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
    // Vrednost celobrojnog literala, i sa unarnim + ili - (npr. -2); null za sve ostalo
    private static long? IntegerLiteralValue(Expr expr) => expr switch
    {
        IntLiteral literal => literal.Value,
        UnaryExpr { Op: UnaryOp.Minus, Operand: IntLiteral literal } => -literal.Value,
        UnaryExpr { Op: UnaryOp.Plus, Operand: IntLiteral literal } => literal.Value,
        ParenExpr paren => IntegerLiteralValue(paren.Inner),
        _ => null,
    };
    /// <summary>
    /// Da li izraz granice može da ide direktno u <c>for</c>: telo petlje ne može da promeni njegovu vrednost.
    /// Ne sme da sadrži promenljivu petlje ni poziv funkcije ili element niza (<c>NameOrCall</c>), a nijedna
    /// njegova promenljiva ne sme da se menja u telu.
    /// </summary>
    private bool IsStable(Expr expr, string loopVariable, IReadOnlySet<string>? modified)
    {
        // Konstanta (literal, PARAMETER, izraz od njih) se ne menja, šta god telo radilo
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
    // Kad se ne zna šta telo menja, direktno idu samo literali
    private static bool IsConstantShape(Expr expr) => expr switch
    {
        IntLiteral or RealLiteral or LogicalLiteral or StringLiteral => true,
        ParenExpr paren => IsConstantShape(paren.Inner),
        UnaryExpr unary => IsConstantShape(unary.Operand),
        BinaryExpr binary => IsConstantShape(binary.Left) && IsConstantShape(binary.Right),
        _ => false,
    };
    /// <summary>
    /// Imena promenljivih koje telo petlje menja: cilj dodele, cilj <c>READ</c>-a, promenljiva ugnežđene
    /// <c>DO</c> petlje, argument poziva i host promenljiva pozvane procedure (Čitljiviji generisani kod #2),
    /// i u ugnežđenim blokovima. Pozivi funkcija se traže u svim izrazima tela. <c>null</c> kad telo ima
    /// naredbu za koju se to ne zna, pa se ne sme računati ni na šta.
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

        // Promenljiva ili element niza; ostali izrazi se prosleđuju kao kopija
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
