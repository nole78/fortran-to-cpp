using Fortran2Cpp.Core.Ast;

namespace Fortran2Cpp.Core.Semantics;

/// <summary>
/// Šta se dešava kad se vrednost jednog osnovnog tipa upiše u promenljivu drugog
/// (dodela <c>x = ...</c> ili inicijalizator u deklaraciji). Vidi <see cref="TypeConversions"/>.
/// </summary>
public enum ConversionKind
{
    /// <summary>Isti osnovni tip. Izraz ide bez izmene (za string dužinu sređuje <c>FixedString</c>).</summary>
    Same,

    /// <summary>
    /// Različit tip, ali C++ ga sam konvertuje isto kao gfortran, pa cast ne treba.
    /// Samo integer ↔ logical (gfortranovo proširenje): broj ≠ 0 je <c>.true.</c>, a <c>.true.</c> je 1.
    /// </summary>
    Implicit,

    /// <summary>Numerički tip u numerički, bez gubitka celog dela: <c>static_cast&lt;T&gt;(izraz)</c>.</summary>
    Cast,

    /// <summary>Real/double u integer: <c>static_cast&lt;int&gt;(izraz)</c> odseca decimale, uz upozorenje F2C4001.</summary>
    LossyCast,

    /// <summary>gfortran odbija ("Cannot convert ..."). Analizator prijavljuje grešku (F2C2006).</summary>
    Invalid,
}

/// <summary>
/// Jedno mesto za pravila konverzije osnovnih tipova, po ponašanju gfortrana 14.2.
/// Koriste ga i SemanticAnalyzer (da li je dodela dozvoljena) i CodeGen (kako se piše).
/// </summary>
/// <remarks>
/// Gleda samo <see cref="BaseType"/>: rang niza i dužinu stringa proverava pozivalac.
/// Odluka od 2026-12-02 (Deklaracije u CodeGen-u, #6–#8) u <c>docs/odluke.md</c>.
/// </remarks>
public static class TypeConversions
{
    // Ključ je (tip promenljive, tip vrednosti). Svaki od 5 × 5 parova je naveden,
    // da nijedan ne padne u "podrazumevano" (vidi Get).
    private static readonly Dictionary<(BaseType Target, BaseType Source), ConversionKind> Table = new()
    {
        // promenljiva INTEGER
        [(BaseType.Integer, BaseType.Integer)] = ConversionKind.Same,
        [(BaseType.Integer, BaseType.Real)] = ConversionKind.LossyCast,
        [(BaseType.Integer, BaseType.DoublePrecision)] = ConversionKind.LossyCast,
        [(BaseType.Integer, BaseType.Logical)] = ConversionKind.Implicit,
        [(BaseType.Integer, BaseType.Character)] = ConversionKind.Invalid,

        // promenljiva REAL
        [(BaseType.Real, BaseType.Integer)] = ConversionKind.Cast,
        [(BaseType.Real, BaseType.Real)] = ConversionKind.Same,
        [(BaseType.Real, BaseType.DoublePrecision)] = ConversionKind.Cast,
        [(BaseType.Real, BaseType.Logical)] = ConversionKind.Invalid,
        [(BaseType.Real, BaseType.Character)] = ConversionKind.Invalid,

        // promenljiva DOUBLE PRECISION
        [(BaseType.DoublePrecision, BaseType.Integer)] = ConversionKind.Cast,
        [(BaseType.DoublePrecision, BaseType.Real)] = ConversionKind.Cast,
        [(BaseType.DoublePrecision, BaseType.DoublePrecision)] = ConversionKind.Same,
        [(BaseType.DoublePrecision, BaseType.Logical)] = ConversionKind.Invalid,
        [(BaseType.DoublePrecision, BaseType.Character)] = ConversionKind.Invalid,

        // promenljiva LOGICAL
        [(BaseType.Logical, BaseType.Integer)] = ConversionKind.Implicit,
        [(BaseType.Logical, BaseType.Real)] = ConversionKind.Invalid,
        [(BaseType.Logical, BaseType.DoublePrecision)] = ConversionKind.Invalid,
        [(BaseType.Logical, BaseType.Logical)] = ConversionKind.Same,
        [(BaseType.Logical, BaseType.Character)] = ConversionKind.Invalid,

        // promenljiva CHARACTER
        [(BaseType.Character, BaseType.Integer)] = ConversionKind.Invalid,
        [(BaseType.Character, BaseType.Real)] = ConversionKind.Invalid,
        [(BaseType.Character, BaseType.DoublePrecision)] = ConversionKind.Invalid,
        [(BaseType.Character, BaseType.Logical)] = ConversionKind.Invalid,
        [(BaseType.Character, BaseType.Character)] = ConversionKind.Same,
    };

    /// <summary>Kako se vrednost tipa <paramref name="source"/> upisuje u promenljivu tipa <paramref name="target"/>.</summary>
    /// <exception cref="NotSupportedException">
    /// Par nije u tabeli. Dešava se samo kad se <see cref="BaseType"/> proširi (npr. <c>Complex</c>), a tabela
    /// ne dopuni: greška u alatu, ne u korisnikovom ulazu.
    /// </exception>
    public static ConversionKind Get(BaseType target, BaseType source) =>
        Table.TryGetValue((target, source), out var conversion)
            ? conversion
            : throw new NotSupportedException($"Konverzija {source} → {target} nije u tabeli TypeConversions.");

    /// <summary>Da li gfortran dozvoljava ovu dodelu (sve osim <see cref="ConversionKind.Invalid"/>).</summary>
    public static bool IsAllowed(BaseType target, BaseType source) =>
        Get(target, source) != ConversionKind.Invalid;
}
