using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen;

public static class TypeMapper
{
    public static string ToCppType(FortranType type)
    {
        return type.IsArray ? 
            MapArray(type) : 
            MapBaseType(type.Base);
    }

    private static string MapArray(FortranType type)
    {
        var typename = MapBaseType(type.Base);
        return $"Array<{typename}, {type.Rank}>";
    }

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