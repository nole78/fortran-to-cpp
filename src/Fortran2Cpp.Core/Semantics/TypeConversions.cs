using Fortran2Cpp.Core.Ast;

namespace Fortran2Cpp.Core.Semantics;

/// <summary>
/// What happens when a value of one base type is stored in a variable of another
/// (an assignment <c>x = ...</c> or an initializer in a declaration). See <see cref="TypeConversions"/>.
/// </summary>
public enum ConversionKind
{
    /// <summary>The same base type. The expression is used unchanged (<c>FixedString</c> handles the string length).</summary>
    Same,

    /// <summary>
    /// A different type, but C++ converts it on its own the same way gfortran does, so no cast is needed.
    /// Only integer ↔ logical (a gfortran extension): a non-zero number is <c>.true.</c>, and <c>.true.</c> is 1.
    /// </summary>
    Implicit,

    /// <summary>A numeric type to a numeric type, without losing the integer part: <c>static_cast&lt;T&gt;(expr)</c>.</summary>
    Cast,

    /// <summary>Real/double to integer: <c>static_cast&lt;int&gt;(expr)</c> drops the fraction, with warning F2C4001.</summary>
    LossyCast,

    /// <summary>gfortran rejects it ("Cannot convert ..."). The analyzer reports an error (F2C2006).</summary>
    Invalid,
}

/// <summary>
/// One place for the conversion rules between base types, following gfortran 14.2.
/// Both SemanticAnalyzer (is an assignment allowed) and CodeGen (how it is written) use it.
/// </summary>
/// <remarks>
/// Looks only at <see cref="BaseType"/>: the caller checks array rank and string length.
/// The decision from 2026-12-02 (CodeGen declarations, #6–#8) in <c>docs/decisions.md</c>.
/// </remarks>
public static class TypeConversions
{
    // The key is (variable type, value type). Every one of the 5 × 5 pairs is listed,
    // so none falls through to a "default" (see Get).
    private static readonly Dictionary<(BaseType Target, BaseType Source), ConversionKind> Table = new()
    {
        // variable INTEGER
        [(BaseType.Integer, BaseType.Integer)] = ConversionKind.Same,
        [(BaseType.Integer, BaseType.Real)] = ConversionKind.LossyCast,
        [(BaseType.Integer, BaseType.DoublePrecision)] = ConversionKind.LossyCast,
        [(BaseType.Integer, BaseType.Logical)] = ConversionKind.Implicit,
        [(BaseType.Integer, BaseType.Character)] = ConversionKind.Invalid,

        // variable REAL
        [(BaseType.Real, BaseType.Integer)] = ConversionKind.Cast,
        [(BaseType.Real, BaseType.Real)] = ConversionKind.Same,
        [(BaseType.Real, BaseType.DoublePrecision)] = ConversionKind.Cast,
        [(BaseType.Real, BaseType.Logical)] = ConversionKind.Invalid,
        [(BaseType.Real, BaseType.Character)] = ConversionKind.Invalid,

        // variable DOUBLE PRECISION
        [(BaseType.DoublePrecision, BaseType.Integer)] = ConversionKind.Cast,
        [(BaseType.DoublePrecision, BaseType.Real)] = ConversionKind.Cast,
        [(BaseType.DoublePrecision, BaseType.DoublePrecision)] = ConversionKind.Same,
        [(BaseType.DoublePrecision, BaseType.Logical)] = ConversionKind.Invalid,
        [(BaseType.DoublePrecision, BaseType.Character)] = ConversionKind.Invalid,

        // variable LOGICAL
        [(BaseType.Logical, BaseType.Integer)] = ConversionKind.Implicit,
        [(BaseType.Logical, BaseType.Real)] = ConversionKind.Invalid,
        [(BaseType.Logical, BaseType.DoublePrecision)] = ConversionKind.Invalid,
        [(BaseType.Logical, BaseType.Logical)] = ConversionKind.Same,
        [(BaseType.Logical, BaseType.Character)] = ConversionKind.Invalid,

        // variable CHARACTER
        [(BaseType.Character, BaseType.Integer)] = ConversionKind.Invalid,
        [(BaseType.Character, BaseType.Real)] = ConversionKind.Invalid,
        [(BaseType.Character, BaseType.DoublePrecision)] = ConversionKind.Invalid,
        [(BaseType.Character, BaseType.Logical)] = ConversionKind.Invalid,
        [(BaseType.Character, BaseType.Character)] = ConversionKind.Same,
    };

    /// <summary>How a value of type <paramref name="source"/> is stored in a variable of type <paramref name="target"/>.</summary>
    /// <exception cref="NotSupportedException">
    /// The pair is not in the table. This happens only when <see cref="BaseType"/> is extended (e.g. <c>Complex</c>) and the table
    /// is not: a bug in the tool, not in the user's input.
    /// </exception>
    public static ConversionKind Get(BaseType target, BaseType source) =>
        Table.TryGetValue((target, source), out var conversion)
            ? conversion
            : throw new NotSupportedException($"Conversion {source} → {target} is not in the TypeConversions table.");

    /// <summary>Whether gfortran allows this assignment (everything except <see cref="ConversionKind.Invalid"/>).</summary>
    public static bool IsAllowed(BaseType target, BaseType source) =>
        Get(target, source) != ConversionKind.Invalid;
}
