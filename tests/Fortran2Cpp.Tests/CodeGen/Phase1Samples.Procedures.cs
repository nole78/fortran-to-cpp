using System.Collections.Immutable;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Tests.CodeGen;

/// <summary>Uzorci iz kriterijuma prihvatanja issue-a #17 (<c>09</c>–<c>12</c>).</summary>
internal static partial class Phase1Samples
{
    /// <summary><c>samples/free-form/09_potprogram.f90</c>: dva interna potprograma.</summary>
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
    /// <c>samples/free-form/10_funkcija.f90</c>: funkcija sa tipom u zaglavlju i funkcija sa
    /// <c>result(r)</c> i <c>return</c> na kraju.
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
    /// <c>samples/free-form/12_nastavak_i_komentari.f90</c>: komentari i nastavljene linije ne ostaju u AST-u.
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

        public Stmt Stop(int line, Expr? code) => new StopStmt(code, L(line));
    }

    /// <summary>
    /// Interna procedura: simbol se deklariše nad čvorom bez tela (parametri su već u njemu), a
    /// <c>Build</c> programa uzima čvor sa telom.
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
            Node = placeholder with { Body = [.. body] };
            model.Bind(Node, symbol);
        }
    }
}
