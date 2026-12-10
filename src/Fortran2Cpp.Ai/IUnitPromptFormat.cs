using Fortran2Cpp.Core.Semantics;
using Microsoft.Extensions.AI;

namespace Fortran2Cpp.Ai;

/// <summary>
/// Šta se šalje modelu i kako se čita odgovor. Odvojeno od klijenta da bi se klijent
/// i prompt sa JSON šemom radili nezavisno (i da test može da ubaci lažni format).
/// </summary>
public interface IUnitPromptFormat
{
    /// <summary>Šema odgovora koja se zadaje modelu (Ollama <c>format</c>).</summary>
    ChatResponseFormat ResponseFormat { get; }

    /// <summary>Deo ključa keša koji se ne vidi u porukama iz <see cref="Build"/> (retry šablon, šema odgovora).</summary>
    string CacheKey { get; }

    /// <summary>Poruke za jednu jedinicu, uz trenutno važeća C++ imena.</summary>
    IList<ChatMessage> Build(SemanticModel model, UnitSymbol unit, CppNameMap names);

    /// <summary>Poruka kojom se modelu kaže zašto je deo predloga odbijen (jedan dodatni pokušaj).</summary>
    ChatMessage BuildRetry(SemanticModel model, UnitSymbol unit, CppNameMap names, IReadOnlyList<RejectedName> rejected);

    /// <summary>Pretvara tekst odgovora u predloge. Smeće vraća kao prazan rečnik, ne baca izuzetak.</summary>
    IReadOnlyDictionary<Symbol, string> Parse(string response, SemanticModel model, UnitSymbol unit, CppNameMap names);
}