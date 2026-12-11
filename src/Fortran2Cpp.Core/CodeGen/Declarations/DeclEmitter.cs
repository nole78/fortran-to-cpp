using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Declarations;

/// <summary>
/// Writes the C++ declaration of one variable from a <see cref="VariableSymbol"/> (decisions.md, 2026-12-02, #1 and #2).
/// The type, kind and initializer come from the <c>SemanticModel</c>, not from the <c>TypeDecl</c> node, so
/// implicitly typed variables are declared too. Where the declaration ends up and which variables are
/// skipped (<c>Dummy</c>) is chosen by the caller (<see cref="CodeGenerator"/>).
/// </summary>
/// <remarks>
/// Exceptions in this class are only for branches that user input cannot reach, because earlier phases
/// reject it (contract #8). Such a branch means a bug in the tool, so it is not reported through the <c>DiagnosticBag</c>.
/// </remarks>
public partial class DeclEmitter(
    CppWriter writer,
    ExprEmitter exprEmitter,
    DiagnosticBag diagnostics,
    SemanticModel model)
{
    /// <summary>
    /// Writes one declaration line. A variable without an initializer starts at zero, a <c>PARAMETER</c> becomes
    /// <c>constexpr</c> (a string <c>const</c>), and an initializer of another type is converted according to
    /// <see cref="TypeConversions"/> (decisions #6–#8). <see cref="EmitArray"/> writes arrays.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// An initializer of a type that cannot be stored in the variable (<see cref="ConversionKind.Invalid"/>), or
    /// a string without a length (<c>len=*</c>). SemanticAnalyzer must reject both, see <see cref="GetBasicInitializer"/>
    /// and <see cref="GetStringInitializer"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The initializer has no type in the model (<c>SemanticModel.GetType</c>, contract #6): an analyzer bug.
    /// </exception>
    public void Emit(VariableSymbol decl)
    {   
        if (decl.Type.IsArray)
        {
            EmitArray(decl);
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

    /// <summary>
    /// Writes a numeric or logical scalar as <c>T name = value;</c>, and a constant as
    /// <c>constexpr T name = value;</c>. A constant that depends on a host constant is <c>const</c>, because
    /// the host constant is a parameter in an internal procedure, not a constant expression.
    /// </summary>
    /// <exception cref="NotSupportedException">Same as <see cref="GetBasicInitializer"/>.</exception>
    private void EmitBasic(VariableSymbol decl)
    {
        var line = new StringBuilder(Storage(decl));
        if (decl.Kind == VariableKind.NamedConstant)
            line.Append(IsCompileTime(decl) ? "constexpr " : "const ");
        
        var type = TypeMapper.ToCppType(decl.Type);
        line.Append(
            $"{type} {exprEmitter.NameOf(decl)} = {GetBasicInitializer(decl, type)};");
        
        writer.WriteLine(line.ToString());
    }

    // A local variable with SAVE semantics keeps its value between calls
    private static string Storage(VariableSymbol decl) => decl.IsSaved ? "static " : "";

    // Whether the constant's value is known when the C++ is compiled: it uses only constants of the same unit
    private bool IsCompileTime(VariableSymbol constant) =>
        constant.Initializer is null || AstWalker.SubExpressions(constant.Initializer).All(expr =>
            model.GetSymbol(expr) is not VariableSymbol used
            || (used.Owner == constant.Owner && used.Kind == VariableKind.NamedConstant && IsCompileTime(used)));

    /// <summary>
    /// Returns the right-hand side of a scalar declaration, or the initial value of array elements. Without an initializer it is the zero of that type
    /// (<see cref="GetDefault"/>). With an initializer <see cref="TypeConversions"/> decides:
    /// <c>Same</c> and <c>Implicit</c> (integer ↔ logical) write the expression unchanged, <c>Cast</c> wraps it in
    /// <c>static_cast</c>, and <c>LossyCast</c> also reports F2C4001 (<see cref="WarnLossy"/>).
    /// </summary>
    /// <param name="type">The variable's C++ type, already computed through <see cref="TypeMapper"/>.</param>
    /// <exception cref="NotSupportedException">
    /// For <see cref="ConversionKind.Invalid"/> (e.g. <c>real :: x = .true.</c>). gfortran rejects such a pair, so
    /// SemanticAnalyzer must reject it too (F2C2006), and then CodeGen does not run (contract #8).
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// For a <see cref="ConversionKind"/> value that is not named in the enum (an invalid cast). A bug in the tool's code.
    /// </exception>
    private string GetBasicInitializer(VariableSymbol decl, string type)
    {
        return decl.Initializer is null
            ? GetDefault(decl.Type)
            : Convert(decl, decl.Initializer, type, decl.DeclaredAt);
    }

    /// <summary>
    /// Writes <paramref name="value"/> as a value of the variable's type (for an array: the element type), according to
    /// <see cref="TypeConversions"/>.
    /// </summary>
    /// <param name="type">The C++ type of the resulting value.</param>
    /// <param name="warnAt">Where the F2C4001 warning goes for <c>LossyCast</c>.</param>
    /// <exception cref="NotSupportedException">Same as <see cref="GetBasicInitializer"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Same as <see cref="GetBasicInitializer"/>.</exception>
    private string Convert(VariableSymbol decl, Expr value, string type, SourceSpan warnAt)
    {
        var valueType = model.GetType(value);

        var conversion = TypeConversions.Get(decl.Type.Base, valueType.Base);
        return conversion switch
        {
            ConversionKind.Same or ConversionKind.Implicit => exprEmitter.Emit(value),
            ConversionKind.Cast => $"static_cast<{type}>({exprEmitter.Emit(value)})",
            ConversionKind.LossyCast => WarnLossy(type, valueType, decl, value, warnAt),
            ConversionKind.Invalid => throw new NotSupportedException("Conversion not supported"),
            _ => throw new ArgumentOutOfRangeException(nameof(conversion), conversion, "Unknown ConversionKind")
        };
    }

    /// <summary>
    /// Zero for the type of a variable without an initializer: gfortran main program variables start at zero,
    /// while local variables in C++ are not initialized (decisions.md, notes for CodeGen).
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// For an array or a type that is neither a number nor logical. Arrays go through <see cref="EmitArray"/>, and strings go through
    /// <see cref="GetStringInitializer"/>, so this happens only on a bug in the tool's code.
    /// </exception>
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
    /// <summary>
    /// Real/double to integer (<see cref="ConversionKind.LossyCast"/>): reports <c>LossyConversion</c>
    /// (F2C4001, Warning, decision #7) and returns a <c>static_cast</c>. The cast drops the fraction (<c>2.7</c> → <c>2</c>)
    /// the same way gfortran does, so the output is correct, and the warning does not block generation.
    /// </summary>
    private string WarnLossy(string type, FortranType valueType, VariableSymbol decl, Expr value, SourceSpan warnAt)
    {
        diagnostics.Warning(DiagnosticCodes.LossyConversion,$"Lossy conversion from {valueType} to {decl.Type}", warnAt);
        return $"static_cast<{type}>({exprEmitter.Emit(value)})";
    }
}
