using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Expressions;

// Intrinsici: tabela emitera po imenu (odluke.md, „Intrinsici” #3 i „Intrinsici u CodeGen-u”).
// Broj i tipove argumenata je već proverio analizator.
public partial class ExprEmitter
{
    private delegate string IntrinsicEmitter(ExprEmitter emitter, SemanticModel model, NameOrCall call);

    private static readonly Dictionary<string, IntrinsicEmitter> IntrinsicEmitters = new()
    {
        ["sqrt"] = MathCall("sqrt"),
        ["exp"] = MathCall("exp"),
        ["log"] = MathCall("log"),
        ["log10"] = MathCall("log10"),
        ["sin"] = MathCall("sin"),
        ["cos"] = MathCall("cos"),
        ["tan"] = MathCall("tan"),
        ["asin"] = MathCall("asin"),
        ["acos"] = MathCall("acos"),
        ["atan"] = MathCall("atan"),
        ["atan2"] = MathCall("atan2"),
        ["sinh"] = MathCall("sinh"),
        ["cosh"] = MathCall("cosh"),
        ["tanh"] = MathCall("tanh"),
        ["abs"] = (e, m, c) => e.EmitAbs(m, c),
        ["mod"] = (e, m, c) => e.EmitMod(m, c),
        ["min"] = (e, m, c) => e.EmitMinMax(m, c, "min"),
        ["max"] = (e, m, c) => e.EmitMinMax(m, c, "max"),
        ["sign"] = (e, m, c) => e.EmitSign(m, c),
        ["real"] = (e, m, c) => e.EmitConversion(m, c, BaseType.Real),
        ["dble"] = (e, m, c) => e.EmitConversion(m, c, BaseType.DoublePrecision),
        ["int"] = (e, m, c) => e.EmitConversion(m, c, BaseType.Integer),
        // lround zaokružuje polovinu od nule, kao NINT
        ["nint"] = Rounding("lround"),
        ["floor"] = Rounding("floor"),
        ["ceiling"] = Rounding("ceil"),
        ["size"] = (e, m, c) => e.EmitSize(m, c),
        ["len"] = (e, m, c) => e.EmitLen(m, c),
        ["sum"] = Reduction("sum"),
        ["maxval"] = Reduction("maxval"),
        ["minval"] = Reduction("minval"),
    };

    private readonly SortedSet<string> _headers = new(StringComparer.Ordinal);

    /// <summary>
    /// Standardna zaglavlja (npr. <c>cmath</c>) koja traži dosad emitovan kod. <c>CodeGenerator</c> ih
    /// upisuje na vrh fajla.
    /// </summary>
    public IReadOnlyCollection<string> RequiredHeaders => _headers;

    private string EmitIntrinsic(SemanticModel semantics, NameOrCall call) =>
        IntrinsicEmitters.TryGetValue(call.Name, out var emitter)
            ? emitter(this, semantics, call)
            : UnsupportedExpr(call);

    private static IntrinsicEmitter MathCall(string name) => (e, _, call) =>
    {
        e._headers.Add("cmath");
        return $"std::{name}({string.Join(", ", call.Args.Select(e.EmitOperand))})";
    };

    private static IntrinsicEmitter Rounding(string name) => (e, _, call) =>
    {
        e._headers.Add("cmath");
        return $"static_cast<int>(std::{name}({e.EmitOperand(call.Args[0])}))";
    };

    // sum, maxval i minval su metode niza, pa se ne sudaraju sa korisnikovim procedurama istog imena
    private static IntrinsicEmitter Reduction(string method) => (e, m, call) =>
        e.ArrayName(m, call.Args[0]) is { } array ? $"{array}.{method}()" : Unsupported;

    private string EmitAbs(SemanticModel semantics, NameOrCall call)
    {
        // std::abs za int je u <cstdlib>, a za float i double u <cmath>
        _headers.Add(semantics.GetType(call).Base == BaseType.Integer ? "cstdlib" : "cmath");
        return $"std::abs({EmitOperand(call.Args[0])})";
    }

    private string EmitMod(SemanticModel semantics, NameOrCall call)
    {
        var type = PromotedType(semantics, call.Args);
        // % je iste jačine kao * i /, pa uvek ide u zagrade
        if (type == BaseType.Integer)
            return $"({EmitInnerExpr(call.Args[0])} % {EmitInnerExpr(call.Args[1])})";

        _headers.Add("cmath");
        return $"std::fmod({string.Join(", ", EmitAll(semantics, call.Args, type))})";
    }

    // std::min i std::max traže isti tip svih argumenata, a za više od dva spisak
    private string EmitMinMax(SemanticModel semantics, NameOrCall call, string name)
    {
        _headers.Add("algorithm");
        var args = string.Join(", ", EmitAll(semantics, call.Args, PromotedType(semantics, call.Args)));
        return call.Args.Length == 2 ? $"std::{name}({args})" : $"std::{name}({{{args}}})";
    }

    private string EmitSign(SemanticModel semantics, NameOrCall call)
    {
        var a = EmitOperand(call.Args[0]);
        var b = EmitOperand(call.Args[1]);
        // C++ nema SIGN za cele brojeve
        if (PromotedType(semantics, call.Args) == BaseType.Integer)
            return $"intSign({a}, {b})";

        _headers.Add("cmath");
        return $"std::copysign(std::abs({a}), {b})";
    }

    // REAL, DBLE i INT: cast samo kad se tip menja (ugovor #11); odsecanje je ovde traženo, pa nema F2C4001
    private string EmitConversion(SemanticModel semantics, NameOrCall call, BaseType target)
    {
        var argument = call.Args[0];
        return semantics.GetType(argument).Base == target
            ? EmitInnerExpr(argument)
            : $"static_cast<{TypeMapper.ToCppType(new FortranType(target, []))}>({EmitOperand(argument)})";
    }

    private string EmitSize(SemanticModel semantics, NameOrCall call)
    {
        if (ArrayName(semantics, call.Args[0]) is not { } array)
            return Unsupported;

        var dimension = call.Args.Length == 2 ? Emit(call.Args[1]) : "";
        return $"static_cast<int>({array}.size({dimension}))";
    }

    private string EmitLen(SemanticModel semantics, NameOrCall call)
    {
        var argument = Unparenthesize(call.Args[0]);
        var isArray = semantics.GetType(argument).IsArray;

        if (argument is NameExpr && !isArray)
            return $"static_cast<int>({Emit(argument)}.length())";
        // Kao gfortran, dužina poznata pri prevođenju ne izračunava argument: len(f()) ne poziva f
        if (StringLength(semantics, argument) is { } length)
            return length.ToString();
        // Dužina niza character(len=*) je u elementima, a prazan niz ih nema
        if (isArray)
            return UnsupportedArgument(argument, "len niza čija dužina elementa nije poznata pri prevođenju");

        return $"static_cast<int>({EmitOperand(argument)}.length())";
    }

    // Ime celog niza (i u zagradama); za izraz koji je niz prijavljuje F2C4002 i vraća null
    private string? ArrayName(SemanticModel semantics, Expr argument)
    {
        var inner = Unparenthesize(argument);
        if (inner is NameExpr name && semantics.GetType(name).IsArray)
            return Emit(name);

        UnsupportedArgument(argument, "intrinsik nad nizom traži ceo niz, a ne izraz");
        return null;
    }

    private static BaseType PromotedType(SemanticModel semantics, IReadOnlyList<Expr> args) =>
        args.Select(arg => semantics.GetType(arg).Base).Aggregate(SemanticAnalyzer.Promote);

    private List<string> EmitAll(SemanticModel semantics, IReadOnlyList<Expr> args, BaseType target) =>
        args.Select(arg => EmitAs(arg, semantics.GetType(arg).Base, target)).ToList();
}
