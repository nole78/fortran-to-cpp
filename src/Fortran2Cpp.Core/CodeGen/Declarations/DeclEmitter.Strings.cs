using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Declarations;

// CHARACTER promenljive kao FixedString (odluke.md, runtime #6).
public partial class DeclEmitter
{
    /// <summary>
    /// Piše <c>CHARACTER</c> promenljivu kao <c>FixedString ime(dužina[, početna vrednost]);</c>.
    /// <c>FixedString</c> nema podrazumevani konstruktor, pa dužina uvek mora da se prosledi.
    /// Konstanta dobija <c>const</c>, a ne <c>constexpr</c>, jer <c>FixedString</c> nije literal tip.
    /// </summary>
    /// <exception cref="NotSupportedException">Isto kao <see cref="GetStringInitializer"/>.</exception>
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
    /// Vraća argumente konstruktora <c>FixedString</c>-a, bez zagrada: <c>20</c> ili <c>20, "Ana"</c>.
    /// Različita dužina literala nije konverzija (<see cref="ConversionKind.Same"/>): <c>FixedString</c> sam
    /// odseca ili dopunjava razmacima.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Ako je <c>CharLength</c> <c>null</c> (<c>len=*</c>): to sme samo dummy argument, koga pozivalac ne šalje
    /// ovde, i PARAMETER, kome analizator treba da upiše dužinu vrednosti. Takođe ako inicijalizator nije
    /// string (npr. <c>character(len=5) :: s = 5</c>), što mora da odbije SemanticAnalyzer (F2C2006).
    /// </exception>
    private string GetStringInitializer(VariableSymbol decl)
    {
        if (decl.Type.CharLength is null)
            throw new NotSupportedException("String must have character length");

        return decl.Initializer is null
            ? $"{decl.Type.CharLength}"
            : GetStringArguments(decl, decl.Initializer);
    }

    /// <summary>Argumenti <c>FixedString</c>-a sa vrednošću: <c>20, "Ana"</c>.</summary>
    /// <exception cref="NotSupportedException">Isto kao <see cref="GetStringInitializer"/>.</exception>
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
