using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Statements;

public class StmtEmitter(
    CppWriter writer,
    ExprEmitter exprEmitter,
    DiagnosticBag diagnostics,
    SemanticModel model,
    ProcedureScope? scope = null)
{
    public void Emit(Stmt stmt)
    {
        switch(stmt)
        {
            case PrintStmt printStmt: Emit(printStmt); break;
            case ReadStmt readStmt: Emit(readStmt); break;
            case Assignment assignment: Emit(assignment); break;
            case IfStmt ifStmt: Emit(ifStmt); break;
            case DoLoop doLoop: Emit(doLoop); break;
            case DoWhile doWhile: Emit(doWhile); break;
            case DoInfinite doInfinite: Emit(doInfinite); break;
            case ContinueStmt continueStmt: Emit(continueStmt); break;
            case ExitStmt exitStmt: Emit(exitStmt); break;
            case CycleStmt cycleStmt: Emit(cycleStmt); break;
            case CallStmt callStmt: Emit(callStmt); break;
            case ReturnStmt returnStmt: Emit(returnStmt); break;
            case StopStmt stopStmt: Emit(stopStmt); break;
            default: UnsupportedStmt(stmt); break;
        }
        
    }
    
    #region IO Statements
    private void Emit(PrintStmt stmt)
    {
        var line = new StringBuilder("Print()");
        foreach (var item in stmt.Items)
        {
            if(IsLogicalExpression(item))
                line.Append($" << ({exprEmitter.Emit(item)})");
            else
                line.Append($" << {exprEmitter.Emit(item)}");
        }

        line.Append(';');
        writer.WriteLine(line.ToString());
    }

    private void Emit(ReadStmt stmt)
    {
        var line = new StringBuilder("Read()");
        foreach (var item in stmt.Targets)
        {
            line.Append($" >> {exprEmitter.Emit(item)}");
        }

        line.Append(';');
        writer.WriteLine(line.ToString());
    }
    #endregion
    
    #region Assignment Statement
    private void Emit(Assignment stmt)
    {
        var targetType = model.GetType(stmt.Target);
        // v = w bi u C++-u kopirao i granice od w (odluke.md, „Nizovi u CodeGen-u” #3)
        if (targetType.IsArray)
        {
            diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
                "Dodela celom nizu nije podržana u CodeGen-u", stmt.Span);
            return;
        }
        var value = EmitConverted(stmt.Value, targetType, stmt.Span);
        writer.WriteLine($"{exprEmitter.Emit(stmt.Target)} = {value};");
    }
    #endregion
    
    #region Procedure Statements
    /// <exception cref="InvalidOperationException">
    /// <c>CALL</c> nije vezan za potprogram: analizator takav poziv prijavljuje kao nepodržan (ugovor #8).
    /// </exception>
    private void Emit(CallStmt stmt)
    {
        var callee = model.GetSymbol(stmt) as UnitSymbol
                     ?? throw new InvalidOperationException($"CALL '{stmt.Name}' na {stmt.Span} nema simbol.");
        writer.WriteLine($"{exprEmitter.EmitCall(callee, stmt.Args)};");
    }

    /// <summary><c>return;</c> u potprogramu, <c>return rezultat;</c> u funkciji (ugovor #14).</summary>
    /// <exception cref="InvalidOperationException">
    /// <c>RETURN</c> van procedure: u glavnom programu ga odbija analizator (F2C2010), a emiter bez
    /// <see cref="ProcedureScope"/>-a ne zna u kojoj je jedinici.
    /// </exception>
    private void Emit(ReturnStmt stmt)
    {
        var line = scope?.Unit switch
        {
            { Kind: UnitKind.Subroutine } => "return;",
            { Kind: UnitKind.Function, Result: { } result } => $"return {result.Name};",
            _ => throw new InvalidOperationException($"RETURN na {stmt.Span} nije u proceduri."),
        };
        writer.WriteLine(line);
    }

    // Izlazni kod i poruku na stderr, kao gfortran, daje runtime (stop.hpp)
    private void Emit(StopStmt stmt)
    {
        var code = stmt.Code is null ? "" : exprEmitter.Emit(stmt.Code);
        writer.WriteLine($"stop({code});");
    }
    #endregion

    #region Flow Control Statements
    private void Emit(IfStmt stmt)
    {
        var isFirst = true;
        foreach (var branch in stmt.Branches)
        {
            Emit(branch, isFirst);
            isFirst = false;
        }

        if (stmt.Else is null)
            return;
        writer.OpenBlock("else");
        foreach (var elseStmt in stmt.Else)
        {
            Emit(elseStmt);
        }
        writer.CloseBlock();
    }
    private void Emit(IfBranch branch, bool isFirst)
    {
        var line = new StringBuilder();
        if (!isFirst)
            line.Append("else ");
        line.Append($"if ({exprEmitter.Emit(branch.Condition)})");
        writer.OpenBlock(line.ToString());
        foreach (var stmt in branch.Body)
        {
            Emit(stmt);
        }
        writer.CloseBlock();
    }
    private void Emit(DoLoop doLoop)
    {
        // Start, kraj i korak se pretvaraju u tip promenljive petlje, kao vrednost u dodeli
        // (gfortran: do i = 1.9, 4.9 je do i = 1, 4).
        var variableType = ((VariableSymbol)model.GetSymbol(doLoop)!).Type;
        // REAL i DOUBLE PRECISION idu preko broja prolaza (#51, odluka od 2026-12-09)
        if (variableType.Base != BaseType.Integer)
        {
            EmitRealDoLoop(doLoop, variableType);
            return;
        }
        var cppType = TypeMapper.ToCppType(variableType);
        var step = doLoop.Step is null? "1" : EmitConverted(doLoop.Step, variableType, doLoop.Span);
        var stop = EmitConverted(doLoop.End, variableType, doLoop.Span);
        var start = EmitConverted(doLoop.Start, variableType, doLoop.Span);
        var variable = doLoop.Var;

        // Privremene promenljive samo kad su potrebne. Broj prolaza je isti kao kad se kraj
        //  i korak računaju jednom, jer izraz koji ide direktno u for ne može da se
        // promeni dok petlja radi.
        var modified = ModifiedNames(doLoop.Body);
        var stopIsStable = IsStable(doLoop.End, variable, modified);
        var stepIsStable = doLoop.Step is null || IsStable(doLoop.Step, variable, modified);
        var stopExpr = stopIsStable ? stop : "_stop";
        var stepExpr = stepIsStable ? step : "_step";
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
            temporaries.Add($"_step = {step}");
        if (!stopIsStable)
            temporaries.Add($"_stop = {stop}");

        if (temporaries.Count == 0)
        {
            WriteFor($"{variable} = {start}", condition, increment, doLoop.Body);
            return;
        }

        var readsLoopVariable = (!stopIsStable && ReadsVariable(doLoop.End, variable))
                                || (!stepIsStable && doLoop.Step is not null && ReadsVariable(doLoop.Step, variable));
        if (!readsLoopVariable)
        {
            // Promenljiva petlje se postavlja pre for-a, a privremene promenljive se deklarišu u for-init,
            // pa blok oko petlje nije potreban (odluke, Čitljiviji generisani kod #2 i dopuna od 2026-12-05)
            writer.WriteLine($"{variable} = {start};");
            WriteFor($"{cppType} {string.Join(", ", temporaries)}", condition, increment, doLoop.Body);
            return;
        }

        // Kraj ili korak čita promenljivu petlje (do i = 1, i + 5): Fortran ih računa sa starom vrednošću,
        // pre nego što postavi i = start, pa se računaju u bloku pre for-a
        writer.OpenBlock(null);
        foreach (var temporary in temporaries)
            writer.WriteLine($"{cppType} {temporary};");
        WriteFor($"{variable} = {start}", condition, increment, doLoop.Body);
        writer.CloseBlock();
    }

    /// <summary>
    /// DO petlja sa REAL ili DOUBLE PRECISION promenljivom (#51). Broj prolaza računa <c>f2c::tripCount</c>
    /// po formuli gfortrana, a promenljiva se samo povećava za korak. Oba povećanja su u for-increment-u,
    /// pa ih <c>continue</c> ne preskače, a <c>break</c> ostavlja promenljivu na vrednosti tog prolaza.
    /// Kraj se čita tačno jednom, u <c>tripCount</c> pre prvog prolaza, pa telo ne može da ga promeni i
    /// <c>_stop</c> treba samo kad kraj čita promenljivu petlje (mora da se računa pre <c>x = start</c>).
    /// <c>_step</c> treba kad nije stabilan, jer se korak dodaje u svakom prolazu. Privremene promenljive
    /// se računaju u bloku pre <c>x = start</c>, jer <c>long _n</c> i <c>float _step</c> ne mogu u isti for-init.
    /// </summary>
    private void EmitRealDoLoop(DoLoop doLoop, FortranType variableType)
    {
        var cppType = TypeMapper.ToCppType(variableType);
        var variable = doLoop.Var;
        var start = EmitConverted(doLoop.Start, variableType, doLoop.Span);
        var stop = EmitConverted(doLoop.End, variableType, doLoop.Span);
        var step = doLoop.Step is null ? "1" : EmitConverted(doLoop.Step, variableType, doLoop.Span);

        var modified = ModifiedNames(doLoop.Body);
        var stopIsStable = !ReadsVariable(doLoop.End, variable);
        var stepIsStable = doLoop.Step is null || IsStable(doLoop.Step, variable, modified);
        var stopExpr = stopIsStable ? stop : "_stop";
        var stepExpr = stepIsStable ? step : "_step";

        var increment = doLoop.Step is null ? $"_n--, {variable}++" : $"_n--, {variable} += {stepExpr}";
        var init = $"long _n = f2c::tripCount<{cppType}>({variable}, {stopExpr}, {stepExpr})";
        var condition = "_n > 0";

        if (stopIsStable && stepIsStable)
        {
            writer.WriteLine($"{variable} = {start};");
            WriteFor(init, condition, increment, doLoop.Body);
            return;
        }

        writer.OpenBlock(null);
        if (!stepIsStable)
            writer.WriteLine($"{cppType} _step = {step};");
        if (!stopIsStable)
            writer.WriteLine($"{cppType} _stop = {stop};");
        writer.WriteLine($"{variable} = {start};");
        WriteFor(init, condition, increment, doLoop.Body);
        writer.CloseBlock();
    }

    private void Emit(DoWhile doWhile)
    {
        writer.OpenBlock($"while ({exprEmitter.Emit(doWhile.Condition)})");
        foreach (var stmt in doWhile.Body)
        {
            Emit(stmt);
        }
        writer.CloseBlock();
    }
    private void Emit(DoInfinite doInfinite)
    {
        writer.OpenBlock("while (true)");
        foreach (var stmt in doInfinite.Body)
        {
            Emit(stmt);
        }
        writer.CloseBlock();
    }

    private void Emit(ExitStmt stmt)
    {
        writer.WriteLine("break;");
    }
    private void Emit(CycleStmt stmt)
    {
        writer.WriteLine("continue;");
    }
    private void Emit(ContinueStmt stmt) {}
    #endregion
    
    #region Helpers
    private void UnsupportedStmt(Stmt stmt)
    {
        diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"{stmt.GetType().Name} nije podržan u CodeGen-u",
            stmt.Span);
    }

    private static bool IsLogicalExpression(Expr expr)
    {
        if (expr is not BinaryExpr binaryExpr) return false;
        return binaryExpr.Op is BinaryOp.And or BinaryOp.Or ||
               binaryExpr.Op == BinaryOp.Eqv ||
               binaryExpr.Op == BinaryOp.Neqv ||
               binaryExpr.Op == BinaryOp.Eq ||
               binaryExpr.Op == BinaryOp.Ne ||
               binaryExpr.Op == BinaryOp.Le ||
               binaryExpr.Op == BinaryOp.Lt ||
               binaryExpr.Op == BinaryOp.Ge ||
               binaryExpr.Op == BinaryOp.Gt;
    }
    /// <summary>
    /// Emituje <paramref name="value"/> kao vrednost tipa <paramref name="targetType"/>, po tabeli
    /// <see cref="TypeConversions"/> (odluka od 2026-12-02 #6–#8): <c>Same</c> i <c>Implicit</c> pišu izraz
    /// bez izmene, <c>Cast</c> i <c>LossyCast</c> ga obuhvataju sa <c>static_cast</c>, a <c>LossyCast</c>
    /// prijavljuje i F2C4001 na <paramref name="span"/>. Koriste ga dodela i granice DO petlje.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Za <c>Invalid</c>: takav par mora da odbije SemanticAnalyzer (F2C2006), pa je ovo greška u alatu.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Za vrednost <see cref="ConversionKind"/> koja nije imenovana u enumu. Greška u kodu alata.
    /// </exception>
    private string EmitConverted(Expr value, FortranType targetType, SourceSpan span)
    {
        var valueType = model.GetType(value);
        var cpp = exprEmitter.Emit(value);
        if (valueType == targetType)
            return cpp;

        var conversion = TypeConversions.Get(targetType.Base, valueType.Base);
        switch (conversion)
        {
            case ConversionKind.Same:
            case ConversionKind.Implicit:
                return cpp;
            case ConversionKind.Cast:
                return $"static_cast<{TypeMapper.ToCppType(targetType)}>({cpp})";
            case ConversionKind.LossyCast:
                diagnostics.Warning(DiagnosticCodes.LossyConversion,
                    $"Konverzija sa gubicima iz {valueType} u {targetType}", span);
                return $"static_cast<{TypeMapper.ToCppType(targetType)}>({cpp})";
            case ConversionKind.Invalid:
                throw new NotSupportedException("Conversion not supported");
            default:
                throw new ArgumentOutOfRangeException(nameof(conversion), conversion, "Unknown ConversionKind");
        }
    }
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