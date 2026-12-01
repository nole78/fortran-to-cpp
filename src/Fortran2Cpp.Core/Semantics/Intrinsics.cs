using Fortran2Cpp.Core.Ast;

namespace Fortran2Cpp.Core.Semantics;

public static class Intrinsics
{
    public readonly record struct Result(FortranType? Type, string? Error, bool IsCountError = false);

    private enum Rule
    {
        SameAsArg,        // Result is the same as the argument
        Promoted,         // Result is the type that can "replace" the others without any loses
        FloatSame,        // Just for real numbers, no integers
        ToReal,           // Always real
        ToDouble,         // Always double
        ToInteger,        // Always integer
        ElementOfArray,   // Array element
    }

    /// <summary>
    /// Description of an intrinsic
    /// </summary>
    /// <param name="Min">minimal allowed arguments</param>
    /// <param name="Max">max allowed arguments</param>
    /// <param name="Rule">which rule applies to the result</param>
    private sealed record Spec(int Min, int Max, Rule Rule);

    private static readonly Dictionary<string, Spec> Table = new()
    {
        ["abs"] = new(1, 1, Rule.SameAsArg),
        ["mod"] = new(2, 2, Rule.Promoted),
        ["min"] = new(2, 16, Rule.Promoted),
        ["max"] = new(2, 16, Rule.Promoted),
        ["sign"] = new(2, 2, Rule.Promoted),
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
        ["nint"] = new(1, 1, Rule.ToInteger),
        ["floor"] = new(1, 1, Rule.ToInteger),
        ["ceiling"] = new(1, 1, Rule.ToInteger),
        ["size"] = new(1, 2, Rule.ToInteger),
        ["len"] = new(1, 1, Rule.ToInteger),
        ["sum"] = new(1, 1, Rule.ElementOfArray),
        ["maxval"] = new(1, 1, Rule.ElementOfArray),
        ["minval"] = new(1, 1, Rule.ElementOfArray),
    };

    public static bool Exists(string name) => Table.ContainsKey(name);

    public static Result Resolve(string name, IReadOnlyList<FortranType> args)
    {
        var spec = Table[name];

        if (args.Count < spec.Min || args.Count > spec.Max)
        {
            var expected = spec.Min == spec.Max ? $"{spec.Min}" : $"{spec.Min}–{spec.Max}";
            return new(null, $"Expected {expected} argumenats, but got {args.Count}.", IsCountError: true);
        }

        //These are 'special cases', the arguments are supposed to be arrays, so we check them first
        switch (spec.Rule)
        {
            case Rule.ElementOfArray:
                return args[0].IsArray && args[0].IsNumeric
                    ? new(args[0].ElementType, null)
                    : new(null, "Argument must be a numerical array.");

            case Rule.ToInteger when name is "size" or "len":
                return new(FortranType.Integer, null);
        }

        if (!args.All(a => a.IsNumeric))
            return new(null, "Arguments must be numbers.");

        //var promoted = args.Select(a => a.Base).Aggregate(SemanticAnalyzer.Promote);

        return spec.Rule switch
        {
            Rule.SameAsArg => new(new FortranType(args[0].Base, args[0].Dims), null),
            //Rule.Promoted => new(new FortranType(promoted, []), null),
            //Rule.FloatSame when promoted == BaseType.Integer => new(null, "Argument must be typed as real or double precision."),
            //Rule.FloatSame => new(new FortranType(promoted, []), null),
            Rule.ToReal => new(FortranType.Real, null),
            Rule.ToDouble => new(FortranType.Double, null),
            _ => new(FortranType.Integer, null),
        };
    }
}
