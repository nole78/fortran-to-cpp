using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Declarations;

// Nizovi i granice dummy nizova (odluke.md, „Nizovi u CodeGen-u”).
public partial class DeclEmitter
{
    /// <summary>
    /// Dummy niz nema deklaraciju (pogled je u potpisu), nego dobija granice iz svoje deklaracije:
    /// <c>a.setBounds({Bounds(1, n)});</c>.
    /// </summary>
    public void EmitDummyBounds(VariableSymbol dummy) =>
        writer.WriteLine($"{exprEmitter.NameOf(dummy)}.setBounds({{{EmitBounds(dummy)}}});");

    private string EmitBounds(VariableSymbol decl) => string.Join(", ",
        decl.Type.Dims.Select(dim => $"Bounds({exprEmitter.Emit(dim.Lower)}, {exprEmitter.Emit(dim.Upper)})"));

    /// <summary>
    /// Piše niz (odluke.md, „Nizovi u CodeGen-u” #1). Kad su sve donje granice 1, nema inicijalizatora i
    /// elementi nisu stringovi, ide kratak oblik <c>Array&lt;int, 2&gt; m(2, 3);</c>. Inače idu <c>Bounds</c> za
    /// sve dimenzije i, po potrebi, početna vrednost elemenata:
    /// <c>Array&lt;int, 1&gt; v({Bounds(0, 2)}, 0);</c>. Konstruktor niza ranga 1 daje spisak vrednosti:
    /// <c>Array&lt;int, 1&gt; v({Bounds(1, 3)}, {1, 2, 3});</c>. Niz kao <c>PARAMETER</c>, drugi inicijalizator koji
    /// je i sam niz i niz kao vrednost u konstruktoru prijavljuju <c>CodeGenUnsupportedNode</c> (F2C4002) i ništa
    /// se ne piše.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Isto kao <see cref="GetBasicInitializer"/> i <see cref="GetStringInitializer"/>.
    /// </exception>
    private void EmitArray(VariableSymbol decl)
    {
        if (decl.Kind == VariableKind.NamedConstant)
        {
            diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
                $"Niz kao PARAMETER ('{decl.Name}') nije podržan u CodeGen-u", decl.DeclaredAt);
            return;
        }
        var constructor = decl.Type.Rank == 1 ? decl.Initializer as ArrayConstructor : null;
        if (constructor is null && decl.Initializer is not null && model.GetType(decl.Initializer).IsArray)
        {
            diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
                $"Inicijalizator niza '{decl.Name}' nizom nije podržan u CodeGen-u", decl.Initializer.Span);
            return;
        }

        // Fortran niz unutar konstruktora razmotava u vrednosti, a to se ne prevodi
        var nested = constructor?.Items.Where(item => model.GetType(item).IsArray).ToList() ?? [];
        if (nested.Count > 0)
        {
            foreach (var item in nested)
                diagnostics.Unsupported(DiagnosticCodes.CodeGenUnsupportedNode,
                    $"Niz kao vrednost u konstruktoru niza '{decl.Name}' nije podržan u CodeGen-u", item.Span);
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

        // Svaki string element mora da zna svoju dužinu, pa niz stringova uvek dobija početnu vrednost.
        // Brojeve i logičke elemente bez inicijalizatora Array sam postavlja na 0 i false.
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
    /// Jedna vrednost iz konstruktora niza, konvertovana u tip elementa kao inicijalizator skalara.
    /// String dobija dužinu niza, a ne literala: <c>FixedString(3, "ab")</c>. Integer u <c>LOGICAL</c> nizu ima
    /// <c>static_cast&lt;bool&gt;</c>, jer je ta konverzija u C++ listi "narrowing" i bez cast-a se ne kompajlira.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Isto kao <see cref="Convert"/> i <see cref="GetStringInitializer"/>.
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
    /// Da li je donja granica 1. Podrazumevanu granicu analizator upisuje kao literal bez konstantne
    /// vrednosti, a za <c>PARAMETER</c> i izraze se gleda vrednost iz modela.
    /// </summary>
    private bool IsOne(Expr lower) =>
        lower is IntLiteral { Value: 1 } || model.GetConstantValue(lower) is 1L;
}
