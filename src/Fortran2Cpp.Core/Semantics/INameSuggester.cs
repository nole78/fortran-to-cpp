namespace Fortran2Cpp.Core.Semantics;

/// <summary>
/// The contract between the core and the AI layer. <c>Core</c> knows only this interface; the implementation
/// (<c>OllamaNameSuggester</c>) is in <c>Fortran2Cpp.Ai</c>, and only <c>Cli</c> wires them together.
/// <para>
/// A suggestion is only a suggestion: it does not change the <see cref="SemanticModel"/>, the <see cref="CppNameMap"/> or the diagnostics.
/// Every suggestion goes through <c>NameValidator</c> before it reaches the map.
/// </para>
/// </summary>
public interface INameSuggester
{
    /// <summary>
    /// Suggests C++ names for the variables of one unit (program or procedure, without internal ones) and for the procedure itself.
    /// The key is a symbol that may be renamed (a local variable, an argument, or <paramref name="unit"/> if it is not
    /// the program), and the value is the suggested name.
    /// It receives the active name map, so the prompt and the validation also see previously accepted suggestions.
    /// A model error, unavailability or a timeout is not an exception: an empty dictionary is returned, and the reason goes to stderr.
    /// </summary>
    Task<IReadOnlyDictionary<Symbol, string>> SuggestAsync(
        SemanticModel model, UnitSymbol unit, CppNameMap names, CancellationToken ct);
}
