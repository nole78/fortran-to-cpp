using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen;

public class DeclEmitter(
    CppWriter writer,
    ExprEmitter exprEmitter,
    DiagnosticBag diagnostics,
    SemanticModel model)
{
    public void Emit(VariableSymbol decl)
    {   
        if (decl.Type.IsArray)
        {
            diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode, $"{decl.Type} nije podržan",
                decl.DeclaredAt);
            return;
        }
            
        switch (decl.Type.Base)
        {
            case BaseType.Character : 
                EmitString(decl);
                break;
            default:
                EmitBasic(decl);
                break;
        }
    }

    private void EmitString(VariableSymbol decl)
    {
        var line = new StringBuilder();
        if(decl.Kind == VariableKind.NamedConstant)
            line.Append("const ");
        
        var type = TypeMapper.ToCppType(decl.Type);
        line.Append(
            $"{type} {decl.Name}({GetStringInitializer(decl)});");
        writer.WriteLine(line.ToString());
    }

    private void EmitBasic(VariableSymbol decl)
    {
        var line = new StringBuilder();
        if (decl.Kind == VariableKind.NamedConstant)
            line.Append("constexpr ");
        
        var type = TypeMapper.ToCppType(decl.Type);
        line.Append(
            $"{type} {decl.Name} = {GetBasicInitializer(decl, type)};");
        
        writer.WriteLine(line.ToString());
    }

    private string GetBasicInitializer(VariableSymbol decl, string type)
    {
        if (decl.Initializer is null)
            return GetDefault(decl.Type);
        var initType = model.GetType(decl.Initializer);
        
        var conversion = TypeConversions.Get(decl.Type.Base, initType.Base);
        return conversion switch
        {
            ConversionKind.Same or ConversionKind.Implicit => exprEmitter.Emit(decl.Initializer),
            ConversionKind.Cast => $"static_cast<{type}>({exprEmitter.Emit(decl.Initializer)})",
            ConversionKind.LossyCast => WarnLossy(type, initType, decl),
            ConversionKind.Invalid => throw new NotSupportedException("Conversion not supported"),
            _ => throw new ArgumentOutOfRangeException($"Nepoznat ConversionKind: {conversion}")
        };
    }

    private string GetStringInitializer(VariableSymbol decl)
    {
        if (decl.Type.CharLength is null)
            throw new NotSupportedException("String must have character length");

        if (decl.Initializer is null)
            return $"{decl.Type.CharLength}";
        
        var conversion = TypeConversions.Get(decl.Type.Base, model.GetType(decl.Initializer).Base);
        return conversion == ConversionKind.Same ? 
            $"{decl.Type.CharLength}, {exprEmitter.Emit(decl.Initializer)}" : 
            throw new NotSupportedException("Cannot convert initializer to string");
    }
    private static string GetDefault(FortranType type)
    {
        if(type.IsArray)
            throw new NotSupportedException("Cannot emit a default for array");
        return type.Base switch
        {
            BaseType.DoublePrecision => "0",
            BaseType.Real => "0",
            BaseType.Integer => "0",
            BaseType.Logical => "false",
            _ => throw new NotSupportedException("Cannot emit a default for unknown type")
        };
    }
    private string WarnLossy(string type, FortranType initType, VariableSymbol decl)
    {
        diagnostics.Warning(DiagnosticCodes.LossyConversion,$"Konverzija sa gubitcima iz {initType} u {decl.Type}", decl.DeclaredAt);
        return $"static_cast<{type}>({exprEmitter.Emit(decl.Initializer!)})";
    }
}
