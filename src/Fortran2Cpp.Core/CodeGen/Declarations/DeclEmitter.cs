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
public partial class DeclEmitter(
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
            $"{type} {exprEmitter.NameOf(decl)} = {GetBasicInitializer(decl, type)};");
        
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
