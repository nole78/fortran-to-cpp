using System.Collections.Immutable;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Tests.CodeGen;

/// <summary>A hand-made AST and SemanticModel for one sample, as the AstBuilder and SemanticAnalyzer would produce them.</summary>
internal sealed record SampleAst(string Name, CompilationUnit Unit, SemanticModel Model);

/// <summary>
/// Samples from the acceptance criterion of issue #14 (<c>01_hello</c>, <c>02_aritmetika</c>, <c>07_tipovi</c>,
/// <c>15_pravougaonik</c>) and #15 (<c>03_if</c>, <c>04_do</c>, <c>05_do_while</c>, <c>06_logika</c>, <c>13_veliko_malo</c>,
/// <c>14_zbir</c>, in <c>Phase1Samples.ControlFlow.cs</c>) and #16 (<c>08_nizovi</c>, in <c>Phase1Samples.Arrays.cs</c>) and #17
/// (<c>09</c>–<c>12</c> and <c>16_rekurzija</c>, in <c>Phase1Samples.Procedures.cs</c>) and #50 (<c>17_intrinsici</c>, in
/// <c>Phase1Samples.Intrinsics.cs</c>), without the parser. Every expression has a type in the model (contract #6), and the type of
/// an intermediate result is the one the SemanticAnalyzer would give (promotion to the wider type, contract #11). Line numbers follow
/// <c>samples/free-form/</c>.
/// They are used by the snapshot tests in <see cref="CodeGeneratorTests"/> and the E2E tests in <c>EndToEnd/</c>.
/// </summary>
internal static partial class Phase1Samples
{
    public static IEnumerable<SampleAst> All() =>
        [
            Hello(), Aritmetika(), Tipovi(), Pravougaonik(), If(), Logika(), VelikoMalo(), Zbir(), Nizovi(),
            Potprogram(), Funkcija(), Stop(), Nastavak(), Do(), DoWhile(), Rekurzija(), Intrinsici(),
        ];

    /// <summary>
    /// <code>
    /// program hello
    ///     implicit none
    ///     print *, 'Zdravo, svete'
    /// end program hello
    /// </code>
    /// </summary>
    public static SampleAst Hello()
    {
        var s = new SampleBuilder("01_hello.f90", "hello");
        return s.Build("01_hello",
        [
            s.Print(3, s.Str("Zdravo, svete")),
        ]);
    }

    /// <summary>
    /// <code>
    /// program aritmetika
    ///     implicit none
    ///     integer :: a, b, c
    ///     a = 7
    ///     b = 2
    ///     c = a / b
    ///     print *, c
    ///     print *, a - b - 3
    ///     print *, 2 ** 3 ** 2
    ///     print *, -a ** 2
    ///     print *, -a * b
    ///     print *, a + b * 3
    ///     print *, (a + b) * 3
    /// end program aritmetika
    /// </code>
    /// The tree follows Fortran precedence and associativity: <c>a - b - 3</c> is (a-b)-3, <c>2**3**2</c> is
    /// 2**(3**2), and unary minus binds weaker than <c>**</c> and <c>*</c>: <c>-a**2</c> is -(a**2), <c>-a*b</c> is -(a*b).
    /// </summary>
    public static SampleAst Aritmetika()
    {
        var s = new SampleBuilder("02_aritmetika.f90", "aritmetika");
        var a = s.Local("a", FortranType.Integer, 4);
        var b = s.Local("b", FortranType.Integer, 4);
        var c = s.Local("c", FortranType.Integer, 4);
        var i = FortranType.Integer;

        return s.Build("02_aritmetika",
        [
            s.Assign(5, s.Ref(a), s.Int(7)),
            s.Assign(6, s.Ref(b), s.Int(2)),
            s.Assign(7, s.Ref(c), s.Bin(BinaryOp.Div, s.Ref(a), s.Ref(b), i)),
            s.Print(8, s.Ref(c)),
            s.Print(9, s.Bin(BinaryOp.Sub, s.Bin(BinaryOp.Sub, s.Ref(a), s.Ref(b), i), s.Int(3), i)),
            s.Print(10, s.Bin(BinaryOp.Pow, s.Int(2), s.Bin(BinaryOp.Pow, s.Int(3), s.Int(2), i), i)),
            s.Print(11, s.Un(UnaryOp.Minus, s.Bin(BinaryOp.Pow, s.Ref(a), s.Int(2), i), i)),
            s.Print(12, s.Un(UnaryOp.Minus, s.Bin(BinaryOp.Mul, s.Ref(a), s.Ref(b), i), i)),
            s.Print(13, s.Bin(BinaryOp.Add, s.Ref(a), s.Bin(BinaryOp.Mul, s.Ref(b), s.Int(3), i), i)),
            s.Print(14, s.Bin(BinaryOp.Mul, s.Paren(s.Bin(BinaryOp.Add, s.Ref(a), s.Ref(b), i), i), s.Int(3), i)),
        ]);
    }

    /// <summary>
    /// <code>
    /// program tipovi
    ///     implicit none
    ///     integer, parameter :: n = 3
    ///     real(8) :: x, y
    ///     real :: r
    ///     double precision :: d
    ///     character(len=20) :: ime
    ///     logical :: ok
    ///     x = 1.5d0
    ///     y = x * 2.0d0 + 1.0d-1
    ///     r = 2.5
    ///     d = 1.0d0 / 3.0d0
    ///     ime = 'Anja'
    ///     ok = .true.
    ///     print *, n, x, y
    ///     print *, r
    ///     print *, d
    ///     print *, ime
    ///     print *, ok
    /// end program tipovi
    /// </code>
    /// The SemanticAnalyzer passes <c>real(8)</c> as DOUBLE PRECISION (FortranType has no kind).
    /// </summary>
    public static SampleAst Tipovi()
    {
        var s = new SampleBuilder("07_tipovi.f90", "tipovi");
        var n = s.Constant("n", FortranType.Integer, s.Int(3), 3L, 3);
        var x = s.Local("x", FortranType.Double, 4);
        var y = s.Local("y", FortranType.Double, 4);
        var r = s.Local("r", FortranType.Real, 5);
        var d = s.Local("d", FortranType.Double, 6);
        var ime = s.Local("ime", FortranType.Character(20), 7);
        var ok = s.Local("ok", FortranType.Logical, 8);
        var dbl = FortranType.Double;

        return s.Build("07_tipovi",
        [
            s.Assign(9, s.Ref(x), s.Dbl("1.5d0")),
            s.Assign(10, s.Ref(y),
                s.Bin(BinaryOp.Add, s.Bin(BinaryOp.Mul, s.Ref(x), s.Dbl("2.0d0"), dbl), s.Dbl("1.0d-1"), dbl)),
            s.Assign(11, s.Ref(r), s.Real("2.5")),
            s.Assign(12, s.Ref(d), s.Bin(BinaryOp.Div, s.Dbl("1.0d0"), s.Dbl("3.0d0"), dbl)),
            s.Assign(13, s.Ref(ime), s.Str("Anja")),
            s.Assign(14, s.Ref(ok), s.Bool(true)),
            s.Print(15, s.Ref(n), s.Ref(x), s.Ref(y)),
            s.Print(16, s.Ref(r)),
            s.Print(17, s.Ref(d)),
            s.Print(18, s.Ref(ime)),
            s.Print(19, s.Ref(ok)),
        ]);
    }

    /// <summary>
    /// <code>
    /// program pravougaonik
    ///     implicit none
    ///     real :: a, b
    ///     read *, a, b
    ///     print *, 'povrsina =', a * b
    ///     print *, 'obim =', 2.0 * (a + b)
    /// end program pravougaonik
    /// </code>
    /// </summary>
    public static SampleAst Pravougaonik()
    {
        var s = new SampleBuilder("main.f90", "pravougaonik");
        var a = s.Local("a", FortranType.Real, 4);
        var b = s.Local("b", FortranType.Real, 4);
        var real = FortranType.Real;

        return s.Build("15_pravougaonik",
        [
            s.Read(5, s.Ref(a), s.Ref(b)),
            s.Print(6, s.Str("povrsina ="), s.Bin(BinaryOp.Mul, s.Ref(a), s.Ref(b), real)),
            s.Print(7, s.Str("obim ="),
                s.Bin(BinaryOp.Mul, s.Real("2.0"), s.Paren(s.Bin(BinaryOp.Add, s.Ref(a), s.Ref(b), real), real), real)),
        ]);
    }

    /// <summary>
    /// The source for <see cref="Konverzije"/>. It is not a sample from <c>samples/</c> (samples are not changed), so the E2E
    /// test writes it to a temporary folder. It covers every TypeConversions outcome an assignment can give:
    /// LossyCast (truncation toward zero), Cast (int → real, double → real, real → double, int → double)
    /// and Implicit (int ↔ logical, gfortran's extension).
    /// </summary>
    public const string KonverzijeSource = """
        program konverzije
            implicit none
            integer :: i, j, k
            real :: r, q
            double precision :: d, e
            logical :: ok
            i = 2.7
            j = -2.7d0
            k = .true.
            r = 7
            q = 1.0d0 / 3.0d0
            d = 0.1
            e = 3
            ok = 2
            print *, i, j, k
            print *, r, q
            print *, d, e
            print *, ok
        end program konverzije

        """;

    /// <summary>
    /// The AST for <see cref="KonverzijeSource"/>. gfortran prints <c>2 -2 1</c>, <c>7.0 0.333333343</c>,
    /// <c>0.10000000149011612 3.0</c> and <c>T</c>: <c>d = 0.1</c> keeps the error of the REAL(4) literal, and
    /// <c>q = 1.0d0 / 3.0d0</c> is divided in double and only then narrowed.
    /// </summary>
    public static SampleAst Konverzije()
    {
        var s = new SampleBuilder("konverzije.f90", "konverzije");
        var i = s.Local("i", FortranType.Integer, 3);
        var j = s.Local("j", FortranType.Integer, 3);
        var k = s.Local("k", FortranType.Integer, 3);
        var r = s.Local("r", FortranType.Real, 4);
        var q = s.Local("q", FortranType.Real, 4);
        var d = s.Local("d", FortranType.Double, 5);
        var e = s.Local("e", FortranType.Double, 5);
        var ok = s.Local("ok", FortranType.Logical, 6);

        return s.Build("konverzije",
        [
            s.Assign(7, s.Ref(i), s.Real("2.7")),
            s.Assign(8, s.Ref(j), s.Un(UnaryOp.Minus, s.Dbl("2.7d0"), FortranType.Double)),
            s.Assign(9, s.Ref(k), s.Bool(true)),
            s.Assign(10, s.Ref(r), s.Int(7)),
            s.Assign(11, s.Ref(q), s.Bin(BinaryOp.Div, s.Dbl("1.0d0"), s.Dbl("3.0d0"), FortranType.Double)),
            s.Assign(12, s.Ref(d), s.Real("0.1")),
            s.Assign(13, s.Ref(e), s.Int(3)),
            s.Assign(14, s.Ref(ok), s.Int(2)),
            s.Print(15, s.Ref(i), s.Ref(j), s.Ref(k)),
            s.Print(16, s.Ref(r), s.Ref(q)),
            s.Print(17, s.Ref(d), s.Ref(e)),
            s.Print(18, s.Ref(ok)),
        ]);
    }

    /// <summary>
    /// Creates nodes and immediately records their type (and the name's binding to the symbol) in the model.
    /// The expression's line is the line of the statement currently being built.
    /// </summary>
    private sealed partial class SampleBuilder
    {
        private readonly string _file;
        private readonly SemanticModelBuilder _model = new();
        private readonly MainProgram _placeholder;
        private readonly UnitSymbol _unit;
        private int _line = 1;

        public SampleBuilder(string file, string programName)
        {
            _file = file;
            // UnitSymbol needs the unit node, and the unit node needs the body, which is built only after the
            // declarations. So the unit is declared over a node without a body, and Build binds the real node
            // (with the body) to the same UnitSymbol. CodeGenerator finds the unit through the real node (GetUnit).
            _placeholder = new MainProgram(programName, [], [], [], L(1));
            _unit = _model.DeclareUnit(_placeholder);
        }

        private SourceSpan L(int line) => new(_file, line, 1, line, 1);

        public SampleAst Build(string sampleName, ImmutableArray<Stmt> body)
        {
            var program = _placeholder with
            {
                Body = body,
                Contains = [.. _procedures.Select(p => p.Node), .. _declaredProcedures],
            };
            _model.Bind(program, _unit);
            var unit = new CompilationUnit(_file, [program], L(1));
            return new SampleAst(sampleName, unit, _model.Build());
        }

        public VariableSymbol Local(string name, FortranType type, int line) =>
            _model.DeclareVariable(_unit, name, type, declaredAt: L(line));

        public VariableSymbol Constant(string name, FortranType type, Expr initializer, object value, int line) =>
            _model.DeclareVariable(_unit, name, type, VariableKind.NamedConstant,
                initializer: initializer, constantValue: value, declaredAt: L(line));

        // Naredbe

        public Stmt Print(int line, params Expr[] items)
        {
            _line = line;
            return new PrintStmt([.. items], L(line));
        }

        public Stmt Read(int line, params Expr[] targets)
        {
            _line = line;
            return new ReadStmt([.. targets], L(line));
        }

        public Stmt Assign(int line, Expr target, Expr value)
        {
            _line = line;
            return new Assignment(target, value, L(line));
        }

        // Expressions. Method arguments are evaluated before the body, so an expression gets the previous statement's line;
        // for these tests that does not matter, and the statement's Span is correct.

        private T Typed<T>(T expr, FortranType type) where T : Expr
        {
            _model.SetType(expr, type);
            return expr;
        }

        public Expr Int(long value) => Typed(new IntLiteral(value, value.ToString(), L(_line)), FortranType.Integer);
        public Expr Real(string text) => Typed(new RealLiteral(text, false, L(_line)), FortranType.Real);
        public Expr Dbl(string text) => Typed(new RealLiteral(text, true, L(_line)), FortranType.Double);
        public Expr Bool(bool value) => Typed(new LogicalLiteral(value, L(_line)), FortranType.Logical);
        public Expr Str(string value) =>
            Typed(new StringLiteral(value, L(_line)), FortranType.Character(value.Length));

        public Expr Ref(VariableSymbol symbol)
        {
            var e = new NameExpr(symbol.Name, L(_line));
            _model.Bind(e, symbol);
            if (symbol.ConstantValue is { } value)
                _model.SetConstant(e, value);
            return Typed(e, symbol.Type);
        }

        public Expr Bin(BinaryOp op, Expr left, Expr right, FortranType type) =>
            Typed(new BinaryExpr(op, left, right, L(_line)), type);

        public Expr Un(UnaryOp op, Expr operand, FortranType type) =>
            Typed(new UnaryExpr(op, operand, L(_line)), type);

        public Expr Paren(Expr inner, FortranType type) => Typed(new ParenExpr(inner, L(_line)), type);
    }
}
