using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Tests.CodeGen;

/// <summary>The sample from the acceptance criterion of issue #50 (<c>17_intrinsici</c>).</summary>
internal static partial class Phase1Samples
{
    /// <summary>
    /// <c>samples/free-form/17_intrinsici.f90</c>: all intrinsics from the table, in <c>REAL</c> and
    /// <c>DOUBLE PRECISION</c>, over arrays with a lower bound other than 1, empty arrays and a dummy
    /// array. The result types are the ones <c>Intrinsics.Resolve</c> gives (decisions.md, "Intrinsics in CodeGen" #1).
    /// </summary>
    public static SampleAst Intrinsici()
    {
        var s = new SampleBuilder("17_intrinsici.f90", "intrinsici");
        var r4 = FortranType.Real;
        var r8 = FortranType.Double;

        var i = s.Local("i", Int, 3);
        var k = s.LocalArray("k", Int, 3, (0, 4));
        var g = s.LocalArray("g", Int, 3, (1, 2), (-1, 1));
        var none = s.LocalArray("none", Int, 3, (1, 0));
        var x = s.Local("x", r4, 4);
        var y = s.Local("y", r4, 4);
        var r = s.LocalArray("r", r4, 4, (1, 3));
        var zero = s.Local("zero", r4, 4);
        var empty = s.LocalArray("empty", r4, 4, (1, 0));
        var d = s.Local("d", r8, 5);
        var name = s.Local("name", FortranType.Character(6), 6);

        var report = s.Subroutine("report", 53, "v", "n");
        var n = report.Dummy("n", Int, Intent.In);
        var v = report.Dummy("v", Int.WithDims(new ArrayDim(s.Int(1), s.Ref(n))), Intent.In);
        report.Body(
            s.Print(56,
                s.Intrinsic("size", Int, s.Ref(v)), s.Intrinsic("size", Int, s.Ref(v), s.Int(1)),
                s.Intrinsic("sum", Int, s.Ref(v)), s.Intrinsic("maxval", Int, s.Ref(v)),
                s.Intrinsic("minval", Int, s.Ref(v))));

        Expr Math(string fn, FortranType type, params Expr[] args) => s.Intrinsic(fn, type, args);
        Expr NegR4(Expr e) => s.Un(UnaryOp.Minus, e, r4);

        return s.Build("17_intrinsici",
        [
            // matematika u REAL i DOUBLE PRECISION
            s.Assign(9, s.Ref(x), s.Real("2.0")),
            s.Assign(10, s.Ref(d), s.Dbl("2.0d0")),
            s.Print(11, Math("sqrt", r4, s.Ref(x)), Math("exp", r4, s.Ref(x)), Math("log", r4, s.Ref(x)),
                Math("log10", r4, s.Ref(x))),
            s.Print(12, Math("sin", r4, s.Ref(x)), Math("cos", r4, s.Ref(x)), Math("tan", r4, s.Ref(x))),
            s.Assign(13, s.Ref(y), s.Real("0.5")),
            s.Print(14, Math("asin", r4, s.Ref(y)), Math("acos", r4, s.Ref(y)), Math("atan", r4, s.Ref(y)),
                Math("atan2", r4, s.Ref(y), NegR4(s.Ref(y)))),
            s.Print(15, Math("sinh", r4, s.Ref(y)), Math("cosh", r4, s.Ref(y)), Math("tanh", r4, s.Ref(y))),
            s.Print(16, Math("sqrt", r8, s.Ref(d)), Math("exp", r8, s.Ref(d)),
                Math("atan2", r8, s.Ref(d), s.Un(UnaryOp.Minus, s.Ref(d), r8))),

            // abs, mod, sign, min, max
            s.Assign(19, s.Ref(i), s.Negative(7)),
            s.Assign(20, s.Ref(x), NegR4(s.Real("7.5"))),
            s.Assign(21, s.Ref(zero), s.Real("0.0")),
            s.Print(22, s.Intrinsic("abs", Int, s.Ref(i)), s.Intrinsic("abs", r4, s.Ref(x))),
            s.Print(23,
                s.Intrinsic("mod", Int, s.Ref(i), s.Int(3)), s.Intrinsic("mod", Int, s.Int(7), s.Negative(3)),
                s.Intrinsic("mod", r4, s.Ref(x), s.Real("2.0")),
                s.Intrinsic("mod", r8, s.Dbl("7.5d0"), s.Un(UnaryOp.Minus, s.Ref(d), r8))),
            s.Print(24,
                s.Bin(BinaryOp.Mul, s.Int(10), s.Intrinsic("mod", Int, s.Ref(i), s.Int(3)), Int),
                s.Intrinsic("mod", Int, s.Bin(BinaryOp.Add, s.Ref(i), s.Int(1), Int), s.Int(4))),
            s.Print(25,
                s.Intrinsic("sign", Int, s.Int(5), s.Ref(i)), s.Intrinsic("sign", Int, s.Ref(i), s.Int(0)),
                s.Intrinsic("sign", Int, s.Ref(i), s.Int(2))),
            s.Print(26,
                s.Intrinsic("sign", r4, s.Real("2.0"), s.Ref(x)), s.Intrinsic("sign", r4, s.Ref(x), s.Ref(zero)),
                s.Intrinsic("sign", r4, s.Real("2.0"), NegR4(s.Ref(zero)))),
            s.Print(27,
                s.Intrinsic("max", Int, s.Ref(i), s.Int(3)), s.Intrinsic("min", Int, s.Ref(i), s.Int(3)),
                s.Intrinsic("max", Int, s.Int(1), s.Ref(i), s.Int(9), s.Int(4)),
                s.Intrinsic("min", Int, s.Int(1), s.Ref(i), s.Int(9), s.Int(4))),
            s.Print(28,
                s.Intrinsic("max", r4, s.Ref(x), s.Ref(y), s.Ref(zero)), s.Intrinsic("min", r4, s.Ref(x), s.Ref(y)),
                s.Intrinsic("max", r8, s.Real("1.0"), s.Ref(d))),

            // conversions and rounding
            s.Print(31,
                s.Intrinsic("real", r4, s.Ref(i)), s.Intrinsic("dble", r8, s.Ref(i)), s.Intrinsic("int", Int, s.Ref(x)),
                s.Intrinsic("int", Int, s.Real("2.9")), s.Intrinsic("int", Int, NegR4(s.Real("2.9")))),
            s.Assign(32, s.Ref(y), s.Real("2.5")),
            s.Print(33,
                s.Intrinsic("nint", Int, s.Ref(y)), s.Intrinsic("nint", Int, NegR4(s.Ref(y))),
                s.Intrinsic("floor", Int, s.Ref(y)), s.Intrinsic("floor", Int, NegR4(s.Ref(y))),
                s.Intrinsic("ceiling", Int, s.Ref(y)), s.Intrinsic("ceiling", Int, NegR4(s.Ref(y)))),

            // nizovi
            s.Do(36, i, s.Int(0), s.Int(4), null,
                s.Assign(37, s.Element(k, s.Ref(i)),
                    s.Bin(BinaryOp.Sub, s.Bin(BinaryOp.Mul, s.Ref(i), s.Ref(i), Int), s.Int(3), Int))),
            s.Print(39,
                s.Intrinsic("size", Int, s.Ref(k)), s.Intrinsic("size", Int, s.Ref(g)),
                s.Intrinsic("size", Int, s.Ref(g), s.Int(1)), s.Intrinsic("size", Int, s.Ref(g), s.Int(2))),
            s.Print(40,
                s.Intrinsic("sum", Int, s.Ref(k)), s.Intrinsic("maxval", Int, s.Ref(k)),
                s.Intrinsic("minval", Int, s.Ref(k))),
            s.Assign(41, s.Element(r, s.Int(1)), s.Real("1.5")),
            s.Assign(42, s.Element(r, s.Int(2)), NegR4(s.Real("2.25"))),
            s.Assign(43, s.Element(r, s.Int(3)), s.Real("0.1")),
            s.Print(44,
                s.Intrinsic("sum", r4, s.Ref(r)), s.Intrinsic("maxval", r4, s.Ref(r)),
                s.Intrinsic("minval", r4, s.Ref(r))),
            s.Print(45,
                s.Intrinsic("sum", Int, s.Ref(none)), s.Intrinsic("maxval", Int, s.Ref(none)),
                s.Intrinsic("minval", Int, s.Ref(none))),
            s.Print(46,
                s.Intrinsic("sum", r4, s.Ref(empty)), s.Intrinsic("maxval", r4, s.Ref(empty)),
                s.Intrinsic("minval", r4, s.Ref(empty))),
            s.Call(47, report, s.Ref(k), s.Intrinsic("size", Int, s.Ref(k))),

            // stringovi
            s.Assign(50, s.Ref(name), s.Str("Ana")),
            s.Print(51, s.Intrinsic("len", Int, s.Ref(name)), s.Intrinsic("len", Int, s.Str("Pera"))),
        ]);
    }
}
