using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Tests.CodeGen;

/// <summary>The sample <c>08_nizovi</c> and small programs with arrays (#16).</summary>
internal static partial class Phase1Samples
{
    /// <summary>
    /// <code>
    /// program nizovi
    ///     implicit none
    ///     integer :: i
    ///     integer, dimension(5) :: v
    ///     real(8) :: a(0:2)
    ///     real(8) :: m(2, 3)
    ///     integer :: j
    ///     do i = 1, 5
    ///         v(i) = i * i
    ///     end do
    ///     print *, v
    ///     a(0) = 1.0d0
    ///     a(1) = 2.0d0
    ///     a(2) = a(0) + a(1)
    ///     print *, a(2)
    ///     do j = 1, 3
    ///         do i = 1, 2
    ///             m(i, j) = i + 10 * j
    ///         end do
    ///     end do
    ///     print *, m(2, 3)
    /// end program nizovi
    /// </code>
    /// </summary>
    public static SampleAst Nizovi()
    {
        var s = new SampleBuilder("08_nizovi.f90", "nizovi");
        var i = s.Local("i", Int, 3);
        var v = s.LocalArray("v", Int, 4, (1, 5));
        var a = s.LocalArray("a", FortranType.Double, 5, (0, 2));
        var m = s.LocalArray("m", FortranType.Double, 6, (1, 2), (1, 3));
        var j = s.Local("j", Int, 7);

        return s.Build("08_nizovi",
        [
            s.Do(8, i, s.Int(1), s.Int(5), null,
                s.Assign(9, s.Element(v, s.Ref(i)), s.Bin(BinaryOp.Mul, s.Ref(i), s.Ref(i), Int))),
            s.Print(11, s.Ref(v)),
            s.Assign(12, s.Element(a, s.Int(0)), s.Dbl("1.0d0")),
            s.Assign(13, s.Element(a, s.Int(1)), s.Dbl("2.0d0")),
            s.Assign(14, s.Element(a, s.Int(2)),
                s.Bin(BinaryOp.Add, s.Element(a, s.Int(0)), s.Element(a, s.Int(1)), FortranType.Double)),
            s.Print(15, s.Element(a, s.Int(2))),
            s.Do(16, j, s.Int(1), s.Int(3), null,
                s.Do(17, i, s.Int(1), s.Int(2), null,
                    s.Assign(18, s.Element(m, s.Ref(i), s.Ref(j)),
                        s.Bin(BinaryOp.Add, s.Ref(i), s.Bin(BinaryOp.Mul, s.Int(10), s.Ref(j), Int), Int)))),
            s.Print(21, s.Element(m, s.Int(2), s.Int(3))),
        ]);
    }

    public static IEnumerable<ProgramCase> ArrayCases() =>
        [ColumnMajorPrint(), LowerBounds(), StringArray(), ScalarInitializers(), ConstructorInitializers()];

    /// <summary>A 2D array is printed by columns: <c>11 21 12 22 13 23</c>.</summary>
    private static ProgramCase ColumnMajorPrint()
    {
        const string source = """
            program po_kolonama
                implicit none
                integer :: i, j
                integer :: m(2, 3)
                do i = 1, 2
                    do j = 1, 3
                        m(i, j) = 10 * i + j
                    end do
                end do
                print *, m
            end program po_kolonama

            """;
        var s = new SampleBuilder("po_kolonama.f90", "po_kolonama");
        var i = s.Local("i", Int, 3);
        var j = s.Local("j", Int, 3);
        var m = s.LocalArray("m", Int, 4, (1, 2), (1, 3));
        return new ProgramCase("po_kolonama", source, s.Build("po_kolonama",
        [
            s.Do(5, i, s.Int(1), s.Int(2), null,
                s.Do(6, j, s.Int(1), s.Int(3), null,
                    s.Assign(7, s.Element(m, s.Ref(i), s.Ref(j)),
                        s.Bin(BinaryOp.Add, s.Bin(BinaryOp.Mul, s.Int(10), s.Ref(i), Int), s.Ref(j), Int)))),
            s.Print(10, s.Ref(m)),
        ]));
    }

    /// <summary>Lower bounds 0 and -1, in rank 1 and in rank 2 with a dimension that starts at 1.</summary>
    private static ProgramCase LowerBounds()
    {
        const string source = """
            program donje_granice
                implicit none
                integer :: i
                integer :: z(0:3)
                integer :: n(-1:1)
                integer :: g(2, -1:0)
                do i = 0, 3
                    z(i) = i + 100
                end do
                do i = -1, 1
                    n(i) = i * 5
                end do
                g(1, -1) = 1
                g(2, -1) = 2
                g(1, 0) = 3
                g(2, 0) = 4
                print *, z
                print *, z(0), z(3)
                print *, n
                print *, n(-1), n(1)
                print *, g
                print *, g(2, -1)
            end program donje_granice

            """;
        var s = new SampleBuilder("donje_granice.f90", "donje_granice");
        var i = s.Local("i", Int, 3);
        var z = s.LocalArray("z", Int, 4, (0, 3));
        var n = s.LocalArray("n", Int, 5, (-1, 1));
        var g = s.LocalArray("g", Int, 6, (1, 2), (-1, 0));
        return new ProgramCase("donje_granice", source, s.Build("donje_granice",
        [
            s.Do(7, i, s.Int(0), s.Int(3), null,
                s.Assign(8, s.Element(z, s.Ref(i)), s.Bin(BinaryOp.Add, s.Ref(i), s.Int(100), Int))),
            s.Do(10, i, s.Negative(1), s.Int(1), null,
                s.Assign(11, s.Element(n, s.Ref(i)), s.Bin(BinaryOp.Mul, s.Ref(i), s.Int(5), Int))),
            s.Assign(13, s.Element(g, s.Int(1), s.Negative(1)), s.Int(1)),
            s.Assign(14, s.Element(g, s.Int(2), s.Negative(1)), s.Int(2)),
            s.Assign(15, s.Element(g, s.Int(1), s.Int(0)), s.Int(3)),
            s.Assign(16, s.Element(g, s.Int(2), s.Int(0)), s.Int(4)),
            s.Print(17, s.Ref(z)),
            s.Print(18, s.Element(z, s.Int(0)), s.Element(z, s.Int(3))),
            s.Print(19, s.Ref(n)),
            s.Print(20, s.Element(n, s.Negative(1)), s.Element(n, s.Int(1))),
            s.Print(21, s.Ref(g)),
            s.Print(22, s.Element(g, s.Int(2), s.Negative(1))),
        ]));
    }

    /// <summary>
    /// Elements have their own length (blank padding, truncation), and there are no spaces between adjacent strings
    /// in the output.
    /// </summary>
    private static ProgramCase StringArray()
    {
        const string source = """
            program niz_stringova
                implicit none
                character(len=3) :: names(2)
                names(1) = 'ab'
                names(2) = 'cdefg'
                print *, names
                print *, names(2), 1, names(1)
            end program niz_stringova

            """;
        var s = new SampleBuilder("niz_stringova.f90", "niz_stringova");
        var names = s.LocalArray("names", FortranType.Character(3), 3, (1, 2));
        return new ProgramCase("niz_stringova", source, s.Build("niz_stringova",
        [
            s.Assign(4, s.Element(names, s.Int(1)), s.Str("ab")),
            s.Assign(5, s.Element(names, s.Int(2)), s.Str("cdefg")),
            s.Print(6, s.Ref(names)),
            s.Print(7, s.Element(names, s.Int(2)), s.Int(1), s.Element(names, s.Int(1))),
        ]));
    }

    /// <summary>
    /// A scalar in a declaration fills all elements, converted to the element type. Arrays without a value are not
    /// printed: in Fortran reading an unassigned variable is undefined.
    /// </summary>
    private static ProgramCase ScalarInitializers()
    {
        const string source = """
            program pocetne_vrednosti
                implicit none
                integer :: v(3) = 7
                real :: r(0:1) = 2
                logical :: f(2) = .true.
                character(len=2) :: c(2) = 'x'
                print *, v
                print *, r
                print *, f
                print *, c, '|'
            end program pocetne_vrednosti

            """;
        var s = new SampleBuilder("pocetne_vrednosti.f90", "pocetne_vrednosti");
        var v = s.LocalArray("v", Int, 3, s.Int(7), (1, 3));
        var r = s.LocalArray("r", FortranType.Real, 4, s.Int(2), (0, 1));
        var f = s.LocalArray("f", Bool, 5, s.Bool(true), (1, 2));
        var c = s.LocalArray("c", FortranType.Character(2), 6, s.Str("x"), (1, 2));
        return new ProgramCase("pocetne_vrednosti", source, s.Build("pocetne_vrednosti",
        [
            s.Print(7, s.Ref(v)),
            s.Print(8, s.Ref(r)),
            s.Print(9, s.Ref(f)),
            s.Print(10, s.Ref(c), s.Str("|")),
        ]));
    }

    /// <summary>
    /// An array constructor in a declaration, in both forms: conversions (integer → real, integer → logical), a lower
    /// bound of 0, strings padded and truncated to the array's length, and lists with one value
    /// (in C++ they must not be read as "the same value in all elements").
    /// </summary>
    private static ProgramCase ConstructorInitializers()
    {
        const string source = """
            program konstruktor_niza
                implicit none
                integer :: v(3) = [1, 2, 3]
                integer :: w(0:2) = (/ 4, -5, 6 /)
                real :: x(2) = [1, 2]
                double precision :: d(2) = [1.5d0, 2.5d0]
                logical :: f(2) = [.true., .false.]
                logical :: g(2) = [2, 0]
                character(len=3) :: c(2) = ['ab', 'cd']
                character(len=2) :: t(2) = (/ 'wxyz', 'q   ' /)
                integer :: one(1) = [7]
                logical :: yes(1) = [.true.]
                character(len=3) :: solo(1) = ['a']
                print *, v
                print *, w, w(0)
                print *, x
                print *, d
                print *, f, g
                print *, c, '|'
                print *, t, '|'
                print *, one, yes, solo, '|'
            end program konstruktor_niza

            """;
        var s = new SampleBuilder("konstruktor_niza.f90", "konstruktor_niza");
        var text = FortranType.Character(2);
        var v = s.LocalArray("v", Int, 3, s.Constructor(Int, s.Int(1), s.Int(2), s.Int(3)), (1, 3));
        var w = s.LocalArray("w", Int, 4, s.Constructor(Int, s.Int(4), s.Negative(5), s.Int(6)), (0, 2));
        var x = s.LocalArray("x", FortranType.Real, 5, s.Constructor(Int, s.Int(1), s.Int(2)), (1, 2));
        var d = s.LocalArray("d", FortranType.Double, 6,
            s.Constructor(FortranType.Double, s.Dbl("1.5d0"), s.Dbl("2.5d0")), (1, 2));
        var f = s.LocalArray("f", Bool, 7, s.Constructor(Bool, s.Bool(true), s.Bool(false)), (1, 2));
        var g = s.LocalArray("g", Bool, 8, s.Constructor(Int, s.Int(2), s.Int(0)), (1, 2));
        var c = s.LocalArray("c", FortranType.Character(3), 9, s.Constructor(text, s.Str("ab"), s.Str("cd")), (1, 2));
        var t = s.LocalArray("t", text, 10,
            s.Constructor(FortranType.Character(4), s.Str("wxyz"), s.Str("q   ")), (1, 2));
        var one = s.LocalArray("one", Int, 11, s.Constructor(Int, s.Int(7)), (1, 1));
        var yes = s.LocalArray("yes", Bool, 12, s.Constructor(Bool, s.Bool(true)), (1, 1));
        var solo = s.LocalArray("solo", FortranType.Character(3), 13,
            s.Constructor(FortranType.Character(1), s.Str("a")), (1, 1));
        return new ProgramCase("konstruktor_niza", source, s.Build("konstruktor_niza",
        [
            s.Print(14, s.Ref(v)),
            s.Print(15, s.Ref(w), s.Element(w, s.Int(0))),
            s.Print(16, s.Ref(x)),
            s.Print(17, s.Ref(d)),
            s.Print(18, s.Ref(f), s.Ref(g)),
            s.Print(19, s.Ref(c), s.Str("|")),
            s.Print(20, s.Ref(t), s.Str("|")),
            s.Print(21, s.Ref(one), s.Ref(yes), s.Ref(solo), s.Str("|")),
        ]));
    }

    /// <summary>
    /// <c>integer :: v(3) = [...]</c> with <paramref name="values"/> values. When there are not 3, the gfortran program
    /// does not compile, so there is no Fortran source to compare with.
    /// </summary>
    public static SampleAst ConstructorOfLength(int values)
    {
        var s = new SampleBuilder("broj_vrednosti.f90", "broj_vrednosti");
        var items = Enumerable.Range(1, values).Select(i => s.Int(i)).ToArray();
        var v = s.LocalArray("v", Int, 2, s.Constructor(Int, items), (1, 3));
        return s.Build("broj_vrednosti", [s.Print(3, s.Ref(v))]);
    }

    /// <summary>
    /// The test gives the input for this program: <c>1 2 3</c>, <c>4</c>, <c>7 8</c>, <c>1 9</c>. The last <c>READ</c> reads
    /// the index and then the element in the same statement, like Fortran: left to right.
    /// </summary>
    public static ProgramCase ReadArrays()
    {
        const string source = """
            program citanje_nizova
                implicit none
                integer :: m(2, 2)
                integer :: z(0:1)
                integer :: k
                read *, m
                read *, z(0), z(1)
                print *, m(2, 1), m(1, 2)
                print *, z
                read *, k, z(k)
                print *, z
            end program citanje_nizova

            """;
        var s = new SampleBuilder("citanje_nizova.f90", "citanje_nizova");
        var m = s.LocalArray("m", Int, 3, (1, 2), (1, 2));
        var z = s.LocalArray("z", Int, 4, (0, 1));
        var k = s.Local("k", Int, 5);
        return new ProgramCase("citanje_nizova", source, s.Build("citanje_nizova",
        [
            s.Read(6, s.Ref(m)),
            s.Read(7, s.Element(z, s.Int(0)), s.Element(z, s.Int(1))),
            s.Print(8, s.Element(m, s.Int(2), s.Int(1)), s.Element(m, s.Int(1), s.Int(2))),
            s.Print(9, s.Ref(z)),
            s.Read(10, s.Ref(k), s.Element(z, s.Ref(k))),
            s.Print(11, s.Ref(z)),
        ]));
    }

    private sealed partial class SampleBuilder
    {
        /// <summary>A negative literal, as in the AST: a unary minus over a positive literal.</summary>
        public Expr Negative(long value) => Un(UnaryOp.Minus, Int(value), FortranType.Integer);

        public VariableSymbol LocalArray(string name, FortranType elementType, int line,
            params (long Lower, long Upper)[] bounds) =>
            LocalArray(name, elementType, line, null, bounds);

        public VariableSymbol LocalArray(string name, FortranType elementType, int line, Expr? initializer,
            params (long Lower, long Upper)[] bounds)
        {
            _line = line;
            var dims = bounds.Select(b => new ArrayDim(Bound(b.Lower), Bound(b.Upper))).ToArray();
            return _model.DeclareVariable(_unit, name, elementType.WithDims(dims),
                initializer: initializer, declaredAt: L(line));
        }

        /// <summary>An array constructor <c>[...]</c> with values of type <paramref name="elementType"/>.</summary>
        public Expr Constructor(FortranType elementType, params Expr[] items) =>
            Typed(new ArrayConstructor([.. items], L(_line)),
                elementType.WithDims(new ArrayDim(Bound(1), Bound(items.Length))));

        /// <summary>An array element: a <c>NameOrCall</c> of kind ArrayElement, bound to the array, with the element type.</summary>
        public Expr Element(VariableSymbol array, params Expr[] indices)
        {
            var element = Typed(new NameOrCall(array.Name, [.. indices], L(_line)), array.Type.ElementType);
            _model.SetKind(element, NameOrCallKind.ArrayElement).Bind(element, array);
            return element;
        }

        private Expr Bound(long value) => value < 0 ? Negative(-value) : Int(value);
    }
}
