namespace Fortran2Cpp.Core.Semantics;

/// <summary>
/// Ugovor između jezgra i AI sloja. <c>Core</c> zna samo ovaj interfejs; implementacija
/// (<c>OllamaNameSuggester</c>) je u <c>Fortran2Cpp.Ai</c>, a spaja ih samo <c>Cli</c>.
/// <para>
/// Predlog je samo predlog: ne menja <see cref="SemanticModel"/>, <see cref="CppNameMap"/> ni dijagnostike.
/// Svaki predlog prolazi <c>NameValidator</c> pre nego što dospe u mapu.
/// </para>
/// </summary>
public interface INameSuggester
{
    /// <summary>
    /// Predlaže C++ imena za promenljive jedne jedinice (program ili procedura, bez internih) i za samu proceduru.
    /// Ključ je simbol koji sme da se preimenuje (lokalna promenljiva, argument ili <paramref name="unit"/> ako nije
    /// program), vrednost je predloženo ime.
    /// Dobija aktivnu mapu imena da prompt i validacija vide i ranije prihvaćene predloge.
    /// Greška modela, nedostupnost ili timeout nisu izuzetak: vraća se prazan rečnik, a razlog ide na stderr.
    /// </summary>
    Task<IReadOnlyDictionary<Symbol, string>> SuggestAsync(
        SemanticModel model, UnitSymbol unit, CppNameMap names, CancellationToken ct);
}
