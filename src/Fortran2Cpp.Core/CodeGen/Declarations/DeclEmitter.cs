using System.Text;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;

namespace Fortran2Cpp.Core.CodeGen.Declarations;

/// <summary>
/// Piše C++ deklaraciju jedne promenljive iz <see cref="VariableSymbol"/>-a (odluke.md, 2026-12-02, #1 i #2).
/// Tip, vrsta i inicijalizator dolaze iz <c>SemanticModel</c>-a, ne iz <c>TypeDecl</c> čvora, pa se
/// deklarišu i implicitno tipizovane promenljive. Gde deklaracija završava i koje se promenljive
/// preskaču (<c>Dummy</c>) bira pozivalac (<see cref="CodeGenerator"/>).
/// </summary>
/// <remarks>
/// Izuzeci u ovoj klasi su samo za grane do kojih korisnikov ulaz ne može da stigne, jer ga ranije faze
/// odbijaju (ugovor #8). Takva grana znači bug u alatu, pa se ne prijavljuje preko <c>DiagnosticBag</c>-a.
/// </remarks>
public class DeclEmitter(
    CppWriter writer,
    ExprEmitter exprEmitter,
    DiagnosticBag diagnostics,
    SemanticModel model)
{
    /// <summary>
    /// Piše jednu liniju deklaracije. Promenljiva bez inicijalizatora kreće od nule, <c>PARAMETER</c> postaje
    /// <c>constexpr</c> (string <c>const</c>), a inicijalizator drugog tipa se konvertuje po
    /// <see cref="TypeConversions"/> (odluke #6–#8). Niz piše <see cref="EmitArray"/>.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Inicijalizator tipa koji se ne može upisati u promenljivu (<see cref="ConversionKind.Invalid"/>), ili
    /// string bez dužine (<c>len=*</c>). Oba mora da odbije SemanticAnalyzer, vidi <see cref="GetBasicInitializer"/>
    /// i <see cref="GetStringInitializer"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Inicijalizator nema tip u modelu (<c>SemanticModel.GetType</c>, ugovor #6): bug analizatora.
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
    /// Dummy niz nema deklaraciju (pogled je u potpisu), nego dobija granice iz svoje deklaracije:
    /// <c>a.setBounds({Bounds(1, n)});</c>.
    /// </summary>
    public void EmitDummyBounds(VariableSymbol dummy) =>
        writer.WriteLine($"{dummy.Name}.setBounds({{{EmitBounds(dummy)}}});");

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
            writer.WriteLine($"{type} {decl.Name}({string.Join(", ", lengths)});");
            return;
        }

        var line = new StringBuilder($"{type} {decl.Name}({{{EmitBounds(decl)}}}");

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
            $"{type} {decl.Name}({GetStringInitializer(decl)});");
        writer.WriteLine(line.ToString());
    }

    /// <summary>
    /// Piše skalar brojevnog ili logičkog tipa kao <c>T ime = vrednost;</c>, a konstantu kao
    /// <c>constexpr T ime = vrednost;</c>. Konstanta koja zavisi od host konstante je <c>const</c>, jer je
    /// host konstanta u internoj proceduri parametar, a ne konstantan izraz.
    /// </summary>
    /// <exception cref="NotSupportedException">Isto kao <see cref="GetBasicInitializer"/>.</exception>
    private void EmitBasic(VariableSymbol decl)
    {
        var line = new StringBuilder(Storage(decl));
        if (decl.Kind == VariableKind.NamedConstant)
            line.Append(IsCompileTime(decl) ? "constexpr " : "const ");
        
        var type = TypeMapper.ToCppType(decl.Type);
        line.Append(
            $"{type} {decl.Name} = {GetBasicInitializer(decl, type)};");
        
        writer.WriteLine(line.ToString());
    }

    // Lokalna promenljiva sa SAVE semantikom čuva vrednost između poziva
    private static string Storage(VariableSymbol decl) => decl.IsSaved ? "static " : "";

    // Da li se vrednost konstante zna pri prevođenju C++-a: koristi samo konstante iste jedinice
    private bool IsCompileTime(VariableSymbol constant) =>
        constant.Initializer is null || AstWalker.SubExpressions(constant.Initializer).All(expr =>
            model.GetSymbol(expr) is not VariableSymbol used
            || (used.Owner == constant.Owner && used.Kind == VariableKind.NamedConstant && IsCompileTime(used)));

    /// <summary>
    /// Vraća desnu stranu deklaracije skalara, ili početnu vrednost elemenata niza. Bez inicijalizatora je to nula tog tipa
    /// (<see cref="GetDefault"/>). Sa inicijalizatorom odlučuje <see cref="TypeConversions"/>:
    /// <c>Same</c> i <c>Implicit</c> (integer ↔ logical) pišu izraz bez izmene, <c>Cast</c> ga omota u
    /// <c>static_cast</c>, a <c>LossyCast</c> uz to prijavljuje F2C4001 (<see cref="WarnLossy"/>).
    /// </summary>
    /// <param name="type">C++ tip promenljive, već izračunat preko <see cref="TypeMapper"/>.</param>
    /// <exception cref="NotSupportedException">
    /// Za <see cref="ConversionKind.Invalid"/> (npr. <c>real :: x = .true.</c>). gfortran takav par odbija, pa ga
    /// mora odbiti i SemanticAnalyzer (F2C2006), a CodeGen se tada ne pokreće (ugovor #8).
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Za vrednost <see cref="ConversionKind"/> koja nije imenovana u enumu (nevažeći cast). Greška u kodu alata.
    /// </exception>
    private string GetBasicInitializer(VariableSymbol decl, string type)
    {
        return decl.Initializer is null
            ? GetDefault(decl.Type)
            : Convert(decl, decl.Initializer, type, decl.DeclaredAt);
    }

    /// <summary>
    /// Piše <paramref name="value"/> kao vrednost tipa promenljive (za niz: tipa elementa), po
    /// <see cref="TypeConversions"/>.
    /// </summary>
    /// <param name="type">C++ tip vrednosti koja se dobija.</param>
    /// <param name="warnAt">Mesto upozorenja F2C4001 kod <c>LossyCast</c>.</param>
    /// <exception cref="NotSupportedException">Isto kao <see cref="GetBasicInitializer"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Isto kao <see cref="GetBasicInitializer"/>.</exception>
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
    /// <summary>
    /// Nula za tip promenljive bez inicijalizatora: gfortran promenljive glavnog programa kreću od nule,
    /// a lokalne promenljive u C++-u nisu inicijalizovane (odluke.md, napomene za CodeGen).
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Za niz ili tip koji nije broj ni logical. Niz ide kroz <see cref="EmitArray"/>, a string ide kroz
    /// <see cref="GetStringInitializer"/>, pa se ovo dešava samo pri grešci u kodu alata.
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
    /// Real/double u integer (<see cref="ConversionKind.LossyCast"/>): prijavljuje <c>LossyConversion</c>
    /// (F2C4001, Warning, odluka #7) i vraća <c>static_cast</c>. Cast odseca decimale (<c>2.7</c> → <c>2</c>)
    /// isto kao gfortran, pa je izlaz ispravan, a upozorenje ne blokira generisanje.
    /// </summary>
    private string WarnLossy(string type, FortranType valueType, VariableSymbol decl, Expr value, SourceSpan warnAt)
    {
        diagnostics.Warning(DiagnosticCodes.LossyConversion,$"Konverzija sa gubitcima iz {valueType} u {decl.Type}", warnAt);
        return $"static_cast<{type}>({exprEmitter.Emit(value)})";
    }
}
