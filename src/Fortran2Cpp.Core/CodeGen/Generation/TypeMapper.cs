using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Generation;

public static class TypeMapper
{
    /// <summary>
    /// Mapira Fortran tip na C++ tip: skalar na <c>int</c>, <c>float</c>... a niz na <c>Array&lt;T, Rank&gt;</c>.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Ako <see cref="FortranType.Base"/> nije vrednost enuma <see cref="BaseType"/> koju mapper poznaje
    /// (vidi <see cref="MapBaseType"/>).
    /// </exception>
    public static string ToCppType(FortranType type)
    {
        return type.IsArray ? 
            MapArray(type) : 
            MapBaseType(type.Base);
    }

    /// <summary>
    /// Tip dummy argumenta koji je niz: <c>ArrayView&lt;T, Rank&gt;</c>, a za <c>INTENT(IN)</c>
    /// <c>ArrayView&lt;const T, Rank&gt;</c>.
    /// </summary>
    /// <exception cref="NotSupportedException">Isto kao <see cref="MapBaseType"/>, za tip elementa.</exception>
    public static string ToCppViewType(FortranType type, bool isConst) =>
        $"ArrayView<{(isConst ? "const " : "")}{MapBaseType(type.Base)}, {type.Rank}>";

    /// <summary>Mapira niz na <c>Array&lt;T, Rank&gt;</c>.</summary>
    /// <exception cref="NotSupportedException">Isto kao <see cref="MapBaseType"/>, za tip elementa.</exception>
    private static string MapArray(FortranType type)
    {
        var typename = MapBaseType(type.Base);
        return $"Array<{typename}, {type.Rank}>";
    }

    /// <summary>Mapira osnovni Fortran tip na C++ tip.</summary>
    /// <exception cref="NotSupportedException">
    /// Za vrednost <see cref="BaseType"/> koja nema mapiranje. Sve trenutne vrednosti enuma su mapirane, pa se
    /// ovo dešava samo kad se enum proširi (npr. <c>Complex</c>), a mapper ne dopuni, ili pri nevažećem castu.
    /// To je greška u kodu alata, ne u korisnikovom ulazu (nepodržane tipove prijavljuju ranije faze, F2C3xxx),
    /// pa se ne prijavljuje preko <c>DiagnosticBag</c>-a nego se baca izuzetak.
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