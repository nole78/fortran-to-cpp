using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Declarations;

// CHARACTER variables as FixedString (decisions.md, runtime #6).
public partial class DeclEmitter
{
    /// <summary>
    /// Writes a <c>CHARACTER</c> variable as <c>FixedString name(length[, initial value]);</c>.
    /// <c>FixedString</c> has no default constructor, so the length must always be passed.
    /// A constant gets <c>const</c>, not <c>constexpr</c>, because <c>FixedString</c> is not a literal type.
    /// </summary>
    /// <exception cref="NotSupportedException">Same as <see cref="GetStringInitializer"/>.</exception>
    private void EmitString(VariableSymbol decl)
    {
        var line = new StringBuilder(Storage(decl));
        if(decl.Kind == VariableKind.NamedConstant)
            line.Append("const ");
        
        var type = TypeMapper.ToCppType(decl.Type);
        line.Append(
            $"{type} {exprEmitter.NameOf(decl)}({GetStringInitializer(decl)});");
        writer.WriteLine(line.ToString());
    }

    /// <summary>
    /// Returns the <c>FixedString</c> constructor arguments, without parentheses: <c>20</c> or <c>20, "Ana"</c>.
    /// A different literal length is not a conversion (<see cref="ConversionKind.Same"/>): <c>FixedString</c> itself
    /// truncates or pads with blanks.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// If <c>CharLength</c> is <c>null</c> (<c>len=*</c>): only a dummy argument may have that, and the caller does not send it
    /// here, or a PARAMETER, for which the analyzer must record the value's length. Also if the initializer is not
    /// a string (e.g. <c>character(len=5) :: s = 5</c>), which SemanticAnalyzer must reject (F2C2006).
    /// </exception>
    private string GetStringInitializer(VariableSymbol decl)
    {
        if (decl.Type.CharLength is null)
            throw new NotSupportedException("String must have character length");

        return decl.Initializer is null
            ? $"{decl.Type.CharLength}"
            : GetStringArguments(decl, decl.Initializer);
    }

    /// <summary><c>FixedString</c> arguments with a value: <c>20, "Ana"</c>.</summary>
    /// <exception cref="NotSupportedException">Same as <see cref="GetStringInitializer"/>.</exception>
    private string GetStringArguments(VariableSymbol decl, Expr value)
    {
        if (decl.Type.CharLength is null)
            throw new NotSupportedException("String must have character length");

        var conversion = TypeConversions.Get(decl.Type.Base, model.GetType(value).Base);
        return conversion == ConversionKind.Same
            ? $"{decl.Type.CharLength}, {exprEmitter.Emit(value)}"
            : throw new NotSupportedException("Cannot convert initializer to string");
    }
}
