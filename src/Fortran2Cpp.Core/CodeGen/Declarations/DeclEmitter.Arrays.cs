using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Declarations;

// Arrays and dummy array bounds (decisions.md, "Arrays in CodeGen").
public partial class DeclEmitter
{
    /// <summary>
    /// A dummy array has no declaration (the view is in the signature); instead it gets the bounds from its own declaration:
    /// <c>a.setBounds({Bounds(1, n)});</c>.
    /// </summary>
    public void EmitDummyBounds(VariableSymbol dummy) =>
        writer.WriteLine($"{exprEmitter.NameOf(dummy)}.setBounds({{{EmitBounds(dummy)}}});");

    private string EmitBounds(VariableSymbol decl) => string.Join(", ",
        decl.Type.Dims.Select(dim => $"Bounds({exprEmitter.Emit(dim.Lower)}, {exprEmitter.Emit(dim.Upper)})"));

    /// <summary>
    /// Writes an array (decisions.md, "Arrays in CodeGen" #1). When all lower bounds are 1, there is no initializer and
    /// the elements are not strings, the short form <c>Array&lt;int, 2&gt; m(2, 3);</c> is used. Otherwise <c>Bounds</c> are written for
    /// every dimension and, if needed, the initial value of the elements:
    /// <c>Array&lt;int, 1&gt; v({Bounds(0, 2)}, 0);</c>. A rank-1 array constructor gives a list of values:
    /// <c>Array&lt;int, 1&gt; v({Bounds(1, 3)}, {1, 2, 3});</c>. An array as a <c>PARAMETER</c>, any other initializer that
    /// is itself an array, and an array as a value in a constructor report <c>CodeGenUnsupportedNode</c> (F2C4002), and nothing
    /// is written.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Same as <see cref="GetBasicInitializer"/> and <see cref="GetStringInitializer"/>.
    /// </exception>
    private void EmitArray(VariableSymbol decl)
    {
        if (decl.Kind == VariableKind.NamedConstant)
        {
            diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
                $"An array as a PARAMETER ('{decl.Name}') is not supported in CodeGen", decl.DeclaredAt);
            return;
        }
        var constructor = decl.Type.Rank == 1 ? decl.Initializer as ArrayConstructor : null;
        if (constructor is null && decl.Initializer is not null && model.GetType(decl.Initializer).IsArray)
        {
            diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
                $"Initializing array '{decl.Name}' with an array is not supported in CodeGen", decl.Initializer.Span);
            return;
        }

        // Fortran unrolls an array inside a constructor into values, and that is not translated
        var nested = constructor?.Items.Where(item => model.GetType(item).IsArray).ToList() ?? [];
        if (nested.Count > 0)
        {
            foreach (var item in nested)
                diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
                    $"An array as a value in the array constructor for '{decl.Name}' is not supported in CodeGen", item.Span);
            return;
        }

        var type = Storage(decl) + TypeMapper.ToCppType(decl.Type);
        var isString = decl.Type.Base == BaseType.Character;

        if (!isString && decl.Initializer is null && decl.Type.Dims.All(dim => IsOne(dim.Lower)))
        {
            var lengths = decl.Type.Dims.Select(dim => exprEmitter.Emit(dim.Upper));
            writer.WriteLine($"{type} {exprEmitter.NameOf(decl)}({string.Join(", ", lengths)});");
            return;
        }

        var line = new StringBuilder($"{type} {exprEmitter.NameOf(decl)}({{{EmitBounds(decl)}}}");

        // Every string element must know its length, so an array of strings always gets an initial value.
        // Array itself sets numeric and logical elements without an initializer to 0 and false.
        var elementType = TypeMapper.ToCppType(decl.Type.ElementType);
        if (constructor is not null)
        {
            var values = constructor.Items.Select(item => EmitElementValue(decl, item, elementType));
            line.Append($", {{{string.Join(", ", values)}}}");
        }
        else if (isString)
            line.Append($", {elementType}({GetStringInitializer(decl)})");
        else if (decl.Initializer is not null)
            line.Append($", {GetBasicInitializer(decl, elementType)}");

        line.Append(");");
        writer.WriteLine(line.ToString());
    }

    /// <summary>
    /// One value from an array constructor, converted to the element type like a scalar initializer.
    /// A string gets the array's length, not the literal's: <c>FixedString(3, "ab")</c>. An integer in a <c>LOGICAL</c> array gets
    /// <c>static_cast&lt;bool&gt;</c>, because that conversion is "narrowing" in a C++ list and does not compile without a cast.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Same as <see cref="Convert"/> and <see cref="GetStringInitializer"/>.
    /// </exception>
    private string EmitElementValue(VariableSymbol decl, Expr value, string elementType)
    {
        if (decl.Type.Base == BaseType.Character)
            return $"{elementType}({GetStringArguments(decl, value)})";

        if (decl.Type.Base == BaseType.Logical && model.GetType(value).Base == BaseType.Integer)
            return $"static_cast<{elementType}>({exprEmitter.Emit(value)})";

        return Convert(decl, value, elementType, value.Span);
    }

    /// <summary>
    /// Whether the lower bound is 1. The analyzer records the default bound as a literal without a constant
    /// value, and for a <c>PARAMETER</c> and expressions the value from the model is used.
    /// </summary>
    private bool IsOne(Expr lower) =>
        lower is IntLiteral { Value: 1 } || model.GetConstantValue(lower) is 1L;
}
