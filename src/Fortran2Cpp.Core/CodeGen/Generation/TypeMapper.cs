using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Generation;

public static class TypeMapper
{
    /// <summary>
    /// Maps a Fortran type to a C++ type: a scalar to <c>int</c>, <c>float</c>... and an array to <c>Array&lt;T, Rank&gt;</c>.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// If <see cref="FortranType.Base"/> is not a <see cref="BaseType"/> enum value the mapper knows
    /// (see <see cref="MapBaseType"/>).
    /// </exception>
    public static string ToCppType(FortranType type)
    {
        return type.IsArray ? 
            MapArray(type) : 
            MapBaseType(type.Base);
    }

    /// <summary>
    /// The type of a dummy argument that is an array: <c>ArrayView&lt;T, Rank&gt;</c>, and for <c>INTENT(IN)</c>
    /// <c>ArrayView&lt;const T, Rank&gt;</c>.
    /// </summary>
    /// <exception cref="NotSupportedException">Same as <see cref="MapBaseType"/>, for the element type.</exception>
    public static string ToCppViewType(FortranType type, bool isConst) =>
        $"ArrayView<{(isConst ? "const " : "")}{MapBaseType(type.Base)}, {type.Rank}>";

    /// <summary>Maps an array to <c>Array&lt;T, Rank&gt;</c>.</summary>
    /// <exception cref="NotSupportedException">Same as <see cref="MapBaseType"/>, for the element type.</exception>
    private static string MapArray(FortranType type)
    {
        var typename = MapBaseType(type.Base);
        return $"Array<{typename}, {type.Rank}>";
    }

    /// <summary>Maps a base Fortran type to a C++ type.</summary>
    /// <exception cref="NotSupportedException">
    /// For a <see cref="BaseType"/> value that has no mapping. All current enum values are mapped, so
    /// this happens only when the enum is extended (e.g. <c>Complex</c>) and the mapper is not, or on an invalid cast.
    /// That is a bug in the tool's code, not in the user's input (earlier phases report unsupported types, F2C3xxx),
    /// so it is not reported through the <c>DiagnosticBag</c>; an exception is thrown instead.
    /// </exception>
    private static string MapBaseType(BaseType baseType)
    {
        return baseType switch
        {
            BaseType.Integer => "int",
            BaseType.Real => "float",
            BaseType.DoublePrecision => "double",
            BaseType.Logical => "bool",
            BaseType.Character => "FixedString",
            _ => throw new NotSupportedException($"Type {baseType} is not supported")
        };   
    }
}