using Fortran2Cpp.Core.Ast;

namespace Fortran2Cpp.Core.Semantics;

public static class Intrinsics
{
    /// <param name="IsUnsupported">
    /// Valid Fortran that the tool does not translate (e.g. <c>max</c> over strings): <c>Error</c> is the reason,
    /// and <c>Type</c> is the result type, so the analysis continues without cascading errors.
    /// </param>
    public readonly record struct Result(
        FortranType? Type, string? Error, bool IsCountError = false, bool IsUnsupported = false);

    // Which arguments are allowed and what the result type is; the rules follow gfortran 14.2
    private enum Rule
    {
        Numeric,          // any number, result is the same type
        SameType,         // all integer or all real; REAL and DOUBLE PRECISION may mix, result is the wider one
        SameKind,         // all numbers of exactly the same type
        FloatSame,        // real or double precision, all of exactly the same type
        ToReal,           // any number, always real
        ToDouble,         // any number, always double
        ToInteger,        // any number, always integer
        Rounding,         // real or double precision, always integer
        Size,             // array and optional dimension
        Len,              // string
        Sum,              // numerical array, result is its element
        Extreme,          // like Sum, but a string array is valid Fortran too
    }

    /// <summary>
    /// Description of an intrinsic
    /// </summary>
    /// <param name="Min">minimal allowed arguments</param>
    /// <param name="Max">max allowed arguments</param>
    /// <param name="Rule">which rule applies to the arguments and the result</param>
    private sealed record Spec(int Min, int Max, Rule Rule);

    private static readonly Dictionary<string, Spec> Table = new()
    {
        ["abs"] = new(1, 1, Rule.Numeric),
        ["mod"] = new(2, 2, Rule.SameType),
        ["min"] = new(2, 16, Rule.SameType),
        ["max"] = new(2, 16, Rule.SameType),
        ["sign"] = new(2, 2, Rule.SameKind),
        ["sqrt"] = new(1, 1, Rule.FloatSame),
        ["exp"] = new(1, 1, Rule.FloatSame),
        ["log"] = new(1, 1, Rule.FloatSame),
        ["log10"] = new(1, 1, Rule.FloatSame),
        ["sin"] = new(1, 1, Rule.FloatSame),
        ["cos"] = new(1, 1, Rule.FloatSame),
        ["tan"] = new(1, 1, Rule.FloatSame),
        ["asin"] = new(1, 1, Rule.FloatSame),
        ["acos"] = new(1, 1, Rule.FloatSame),
        ["atan"] = new(1, 1, Rule.FloatSame),
        ["atan2"] = new(2, 2, Rule.FloatSame),
        ["sinh"] = new(1, 1, Rule.FloatSame),
        ["cosh"] = new(1, 1, Rule.FloatSame),
        ["tanh"] = new(1, 1, Rule.FloatSame),
        ["real"] = new(1, 1, Rule.ToReal),
        ["dble"] = new(1, 1, Rule.ToDouble),
        ["int"] = new(1, 1, Rule.ToInteger),
        ["nint"] = new(1, 1, Rule.Rounding),
        ["floor"] = new(1, 1, Rule.Rounding),
        ["ceiling"] = new(1, 1, Rule.Rounding),
        ["size"] = new(1, 2, Rule.Size),
        ["len"] = new(1, 1, Rule.Len),
        ["sum"] = new(1, 1, Rule.Sum),
        ["maxval"] = new(1, 1, Rule.Extreme),
        ["minval"] = new(1, 1, Rule.Extreme),
    };

    public static bool Exists(string name) => Table.ContainsKey(name);

    /// <param name="name">the name from the table, in lowercase</param>
    /// <param name="args">argument types, in order</param>
    /// <param name="constantDim">the value of the second argument of <c>size</c>, if it is a constant</param>
    public static Result Resolve(string name, IReadOnlyList<FortranType> args, long? constantDim = null)
    {
        var spec = Table[name];

        if (args.Count < spec.Min || args.Count > spec.Max)
        {
            var expected = spec.Min == spec.Max ? $"{spec.Min}" : $"{spec.Min}–{spec.Max}";
            return new(null, $"Expected {expected} argumenats, but got {args.Count}.", IsCountError: true);
        }

        // These take an array or a string, so they are checked before the rules for numbers
        switch (spec.Rule)
        {
            case Rule.Size:
                return ResolveSize(args, constantDim);
            case Rule.Len:
                return args[0].Base == BaseType.Character
                    ? new(FortranType.Integer, null)
                    : new(null, "Argument must be a string.");
            case Rule.Sum:
                return args[0].IsArray && args[0].IsNumeric
                    ? new(args[0].ElementType, null)
                    : new(null, "Argument must be a numerical array.");
            case Rule.Extreme:
                if (args[0].IsArray && args[0].Base == BaseType.Character)
                    return new(args[0].ElementType, "A string argument is not supported.", IsUnsupported: true);
                return args[0].IsArray && args[0].IsNumeric
                    ? new(args[0].ElementType, null)
                    : new(null, "Argument must be a numerical array.");
        }

        // min and max over strings are valid Fortran
        if (name is "min" or "max" && args.All(a => a.Base == BaseType.Character))
            return new(args[0].ElementType, "A string argument is not supported.", IsUnsupported: true);

        if (!args.All(a => a.IsNumeric))
            return new(null, "Arguments must be numbers.");

        // An elemental intrinsic over an array returns an array of the same shape
        var shape = args.FirstOrDefault(a => a.IsArray)?.Dims ?? [];
        if (args.Any(a => a.IsArray && a.Rank != shape.Length))
            return new(null, "Array arguments must have the same rank.");

        var first = args[0].Base;
        var sameKind = args.All(a => a.Base == first);
        var promoted = args.Select(a => a.Base).Aggregate(SemanticAnalyzer.Promote);

        switch (spec.Rule)
        {
            case Rule.SameType when !sameKind && args.Any(a => a.Base == BaseType.Integer):
                return new(null, "Arguments must all be integers or all be real.");
            case Rule.SameKind or Rule.FloatSame when !sameKind:
                return new(null, "Arguments must have the same type and kind.");
            case Rule.FloatSame or Rule.Rounding when first == BaseType.Integer:
                return new(null, "Argument must be typed as real or double precision.");
        }

        var result = spec.Rule switch
        {
            Rule.ToReal => BaseType.Real,
            Rule.ToDouble => BaseType.DoublePrecision,
            Rule.ToInteger or Rule.Rounding => BaseType.Integer,
            _ => promoted,
        };
        return new(new FortranType(result, shape), null);
    }

    private static Result ResolveSize(IReadOnlyList<FortranType> args, long? constantDim)
    {
        if (!args[0].IsArray)
            return new(null, "Argument must be an array.");

        if (args.Count == 2)
        {
            if (args[1].IsArray || args[1].Base != BaseType.Integer)
                return new(null, "Dimension must be an integer.");
            if (constantDim is { } dim && (dim < 1 || dim > args[0].Rank))
                return new(null, $"Dimension {dim} is not between 1 and {args[0].Rank}.");
        }

        return new(FortranType.Integer, null);
    }
}
