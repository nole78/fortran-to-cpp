using System.Collections.Immutable;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Tests.CodeGen;

/// <summary>Samples from the acceptance criterion of issue #17 (<c>09</c>–<c>12</c>).</summary>
internal static partial class Phase1Samples
{
    /// <summary><c>samples/free-form/09_potprogram.f90</c>: two internal subroutines.</summary>
    public static SampleAst Potprogram()
    {
        var s = new SampleBuilder("09_potprogram.f90", "glavni");
        var a = s.Local("a", FortranType.Integer, 3);
        var b = s.Local("b", FortranType.Integer, 3);

        var zameni = s.Subroutine("zameni", 10, "x", "y");
        var x = zameni.Dummy("x", FortranType.Integer, Intent.InOut);
        var y = zameni.Dummy("y", FortranType.Integer, Intent.InOut);
        var t = zameni.Local("t", FortranType.Integer);
        zameni.Body(
            s.Assign(13, s.Ref(t), s.Ref(x)),
            s.Assign(14, s.Ref(x), s.Ref(y)),
            s.Assign(15, s.Ref(y), s.Ref(t)));

        var pozdrav = s.Subroutine("pozdrav", 18);
        pozdrav.Body(s.Print(19, s.Str("pozdrav iz potprograma")));

        return s.Build("09_potprogram",
        [
            s.Assign(4, s.Ref(a), s.Int(3)),
            s.Assign(5, s.Ref(b), s.Int(4)),
            s.Call(6, zameni, s.Ref(a), s.Ref(b)),
            s.Print(7, s.Ref(a), s.Ref(b)),
            s.Call(8, pozdrav),
        ]);
    }

    /// <summary>
    /// <c>samples/free-form/10_funkcija.f90</c>: a function with the type in the header and a function with
    /// <c>result(r)</c> and <c>return</c> at the end.
    /// </summary>
    public static SampleAst Funkcija()
    {
        var s = new SampleBuilder("10_funkcija.f90", "funkcije");
        var k = s.Local("k", FortranType.Integer, 3);

        var fakt = s.Function("fakt", 9, null, "n");
        var n = fakt.Dummy("n", FortranType.Integer, Intent.In);
        var i = fakt.Local("i", FortranType.Integer);
        var f = fakt.Result("fakt", FortranType.Integer);
        fakt.Body(
            s.Assign(12, s.Ref(f), s.Int(1)),
            s.Do(13, i, s.Int(2), s.Ref(n), null,
                s.Assign(14, s.Ref(f), s.Bin(BinaryOp.Mul, s.Ref(f), s.Ref(i), FortranType.Integer))));

        var kvadrat = s.Function("kvadrat", 18, "r", "x");
        var x = kvadrat.Dummy("x", FortranType.Double, Intent.In);
        var r = kvadrat.Result("r", FortranType.Double);
        kvadrat.Body(
            s.Assign(21, s.Ref(r), s.Bin(BinaryOp.Mul, s.Ref(x), s.Ref(x), FortranType.Double)),
            s.Return(22));

        return s.Build("10_funkcija",
        [
            s.Assign(4, s.Ref(k), s.CallFunction(fakt, FortranType.Integer, s.Int(5))),
            s.Print(5, s.Str("fakt(5) ="), s.Ref(k)),
            s.Print(6, s.CallFunction(kvadrat, FortranType.Double, s.Dbl("1.5d0"))),
        ]);
    }

    /// <summary><c>samples/free-form/11_stop.f90</c>: <c>stop 2</c> unutar IF-a.</summary>
    public static SampleAst Stop()
    {
        var s = new SampleBuilder("11_stop.f90", "test_stop");
        var x = s.Local("x", FortranType.Integer, 3);

        return s.Build("11_stop",
        [
            s.Assign(4, s.Ref(x), s.Negative(1)),
            s.If(5, s.Bin(BinaryOp.Lt, s.Ref(x), s.Int(0), FortranType.Logical),
                s.Print(6, s.Str("negativno, prekid")),
                s.Stop(7, s.Int(2))),
            s.Print(9, s.Str("ovo se ne ispisuje")),
        ]);
    }

    /// <summary>
    /// <c>samples/free-form/12_nastavak_i_komentari.f90</c>: comments and continuation lines do not stay in the AST.
    /// </summary>
    public static SampleAst Nastavak()
    {
        var s = new SampleBuilder("12_nastavak_i_komentari.f90", "nastavak");
        var a = s.Local("a", FortranType.Integer, 4);
        var b = s.Local("b", FortranType.Integer, 4);
        var c = s.Local("c", FortranType.Integer, 4);
        var i = FortranType.Integer;

        return s.Build("12_nastavak_i_komentari",
        [
            s.Assign(5, s.Ref(a), s.Int(1)),
            s.Assign(5, s.Ref(b), s.Int(2)),
            s.Assign(6, s.Ref(c), s.Bin(BinaryOp.Add, s.Bin(BinaryOp.Add, s.Ref(a), s.Ref(b), i), s.Int(3), i)),
            s.Print(9, s.Str("zbir ="), s.Ref(c), s.Str("gotovo")),
        ]);
    }

    /// <summary>
    /// <c>samples/free-form/16_rekurzija.f90</c>: a recursive function with <c>result(f)</c> that changes the host
    /// variable <c>pozivi</c>, and a recursive subroutine with a one-line <c>if (...) return</c>.
    /// <c>RECURSIVE</c> is not kept in the AST (decision "Subroutines and functions in CodeGen" #10).
    /// </summary>
    /// <remarks>
    /// Procedures are not built with <see cref="ProcedureBuilder"/>: <c>faktorijel</c> uses a host variable,
    /// and <c>HostVariableAnalyzer</c> reads the body from <c>UnitSymbol.Node</c>, which must be the node with the body, as
    /// in the <c>SemanticAnalyzer</c>. So the unbound expressions and the node with the body are made first, then the unit and
    /// the variables, and then the expressions are bound (<see cref="SampleBuilder.Unbound"/>).
    /// </remarks>
    public static SampleAst Rekurzija()
    {
        var s = new SampleBuilder("16_rekurzija.f90", "rekurzija");
        var pozivi = s.Local("pozivi", FortranType.Integer, 3);
        var i = FortranType.Integer;
        var l = FortranType.Logical;

        // faktorijel: n and f are unbound until the unit exists
        var n = new List<Expr>();
        var f = new List<Expr>();
        Expr N() { var e = s.Unbound("n", i); n.Add(e); return e; }
        Expr F() { var e = s.Unbound("f", i); f.Add(e); return e; }
        var recursiveCall = s.UnboundFunctionCall("faktorijel", i, s.Bin(BinaryOp.Sub, N(), s.Int(1), i));
        var faktorijelNode = new Function("faktorijel", ["n"], null, "f", [],
        [
            s.Assign(12, s.Ref(pozivi), s.Bin(BinaryOp.Add, s.Ref(pozivi), s.Int(1), i)),
            s.IfElse(13,
                [s.Branch(13, s.Bin(BinaryOp.Le, N(), s.Int(1), l), s.Assign(14, F(), s.Int(1)))],
                s.Assign(16, F(), s.Bin(BinaryOp.Mul, N(), recursiveCall, i))),
        ], [], s.Line(9));
        var faktorijel = s.DeclareProcedure(faktorijelNode);
        s.BindAll(n, s.Declare(faktorijel, "n", i, VariableKind.Dummy, Intent.In));
        s.BindAll(f, s.Declare(faktorijel, "f", i, VariableKind.FunctionResult, null));
        s.BindAll([recursiveCall], faktorijel);

        // odbrojavanje
        var m = new List<Expr>();
        Expr M() { var e = s.Unbound("n", i); m.Add(e); return e; }
        var recursiveCallStmt = new CallStmt("odbrojavanje", [s.Bin(BinaryOp.Sub, M(), s.Int(1), i)], s.Line(24));
        var odbrojavanjeNode = new Subroutine("odbrojavanje", ["n"], [],
        [
            s.If(22, s.Bin(BinaryOp.Eq, M(), s.Int(0), l), s.Return(22)),
            s.Print(23, s.Str("ulaz"), M()),
            recursiveCallStmt,
            s.Print(25, s.Str("izlaz"), M()),
        ], [], s.Line(20));
        var odbrojavanje = s.DeclareProcedure(odbrojavanjeNode);
        s.BindAll(m, s.Declare(odbrojavanje, "n", i, VariableKind.Dummy, Intent.In));
        s.BindAll([recursiveCallStmt], odbrojavanje);

        var mainCall = s.UnboundFunctionCall("faktorijel", i, s.Int(5));
        var mainCallStmt = new CallStmt("odbrojavanje", [s.Int(3)], s.Line(7));
        s.BindAll([mainCall], faktorijel);
        s.BindAll([mainCallStmt], odbrojavanje);

        return s.Build("16_rekurzija",
        [
            s.Assign(4, s.Ref(pozivi), s.Int(0)),
            s.Print(5, s.Str("faktorijel(5) ="), mainCall),
            s.Print(6, s.Str("poziva:"), s.Ref(pozivi)),
            mainCallStmt,
        ]);
    }

    private sealed partial class SampleBuilder
    {
        private readonly List<ProcedureBuilder> _procedures = [];

        public ProcedureBuilder Subroutine(string name, int line, params string[] parameters) =>
            Add(new Subroutine(name, [.. parameters], [], [], [], L(line)));

        public ProcedureBuilder Function(string name, int line, string? resultName, params string[] parameters) =>
            Add(new Function(name, [.. parameters], null, resultName, [], [], [], L(line)));

        private ProcedureBuilder Add(Procedure placeholder)
        {
            var procedure = new ProcedureBuilder(_model, _model.DeclareUnit(placeholder, _unit), placeholder);
            _procedures.Add(procedure);
            return procedure;
        }

        public Stmt Call(int line, ProcedureBuilder callee, params Expr[] args)
        {
            _line = line;
            var call = new CallStmt(callee.Symbol.Name, [.. args], L(line));
            _model.Bind(call, callee.Symbol);
            return call;
        }

        public Expr CallFunction(ProcedureBuilder callee, FortranType type, params Expr[] args)
        {
            var call = Typed(new NameOrCall(callee.Symbol.Name, [.. args], L(_line)), type);
            _model.SetKind(call, NameOrCallKind.FunctionCall).Bind(call, callee.Symbol);
            return call;
        }

        public Stmt Return(int line) => new ReturnStmt(L(line));

        public SourceSpan Line(int line) => L(line);

        // Procedures built with a body from the start (Rekurzija), in source order
        private readonly List<Procedure> _declaredProcedures = [];

        /// <summary>An internal procedure over a node that already has a body, so <c>UnitSymbol.Node</c> is the real node.</summary>
        public UnitSymbol DeclareProcedure(Procedure node)
        {
            _declaredProcedures.Add(node);
            return _model.DeclareUnit(node, _unit);
        }

        public VariableSymbol Declare(UnitSymbol unit, string name, FortranType type, VariableKind kind, Intent? intent) =>
            _model.DeclareVariable(unit, name, type, kind, intent);

        /// <summary>A name with a type, without a symbol; bound later through <see cref="BindAll"/>.</summary>
        public Expr Unbound(string name, FortranType type) => Typed(new NameExpr(name, L(_line)), type);

        /// <summary>A function call without a symbol; bound later through <see cref="BindAll"/>.</summary>
        public Expr UnboundFunctionCall(string name, FortranType type, params Expr[] args)
        {
            var call = Typed(new NameOrCall(name, [.. args], L(_line)), type);
            _model.SetKind((NameOrCall)call, NameOrCallKind.FunctionCall);
            return call;
        }

        public void BindAll(IEnumerable<Node> nodes, Symbol symbol)
        {
            foreach (var node in nodes)
                _model.Bind(node, symbol);
        }

        public Stmt Stop(int line, Expr? code) => new StopStmt(code, L(line));
    }

    /// <summary>
    /// An internal procedure: the symbol is declared over a node without a body (the parameters are already in it), and
    /// the program's <c>Build</c> takes the node with the body.
    /// So <c>UnitSymbol.Node</c> stays the node without a body, and <c>HostVariableAnalyzer</c> does not see the host variables
    /// the procedure uses. For a procedure with host variables use <see cref="SampleBuilder.DeclareProcedure"/>.
    /// </summary>
    private sealed class ProcedureBuilder(SemanticModelBuilder model, UnitSymbol symbol, Procedure placeholder)
    {
        public UnitSymbol Symbol => symbol;

        public Procedure Node { get; private set; } = placeholder;

        public VariableSymbol Dummy(string name, FortranType type, Intent? intent) =>
            model.DeclareVariable(symbol, name, type, VariableKind.Dummy, intent);

        public VariableSymbol Local(string name, FortranType type) => model.DeclareVariable(symbol, name, type);

        public VariableSymbol Result(string name, FortranType type) =>
            model.DeclareVariable(symbol, name, type, VariableKind.FunctionResult);

        public void Body(params Stmt[] body)
        {
            Node = Node with { Body = [.. body] };
            model.Bind(Node, symbol);
        }
    }
}
