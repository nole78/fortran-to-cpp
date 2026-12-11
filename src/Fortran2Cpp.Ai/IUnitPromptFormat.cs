using Fortran2Cpp.Core.Semantics;
using Microsoft.Extensions.AI;

namespace Fortran2Cpp.Ai;

/// <summary>
/// What is sent to the model and how the response is read. Kept separate from the client so the client
/// and the prompt with its JSON schema can be developed independently (and so a test can inject a fake format).
/// </summary>
public interface IUnitPromptFormat
{
    /// <summary>The response schema given to the model (Ollama <c>format</c>).</summary>
    ChatResponseFormat ResponseFormat { get; }

    /// <summary>The part of the cache key that is not visible in the messages from <see cref="Build"/> (retry template, response schema).</summary>
    string CacheKey { get; }

    /// <summary>Messages for one unit, together with the currently valid C++ names.</summary>
    IList<ChatMessage> Build(SemanticModel model, UnitSymbol unit, CppNameMap names);

    /// <summary>The message that tells the model why part of its suggestions was rejected (one extra attempt).</summary>
    ChatMessage BuildRetry(SemanticModel model, UnitSymbol unit, CppNameMap names, IReadOnlyList<RejectedName> rejected);

    /// <summary>Turns the response text into suggestions. Returns garbage as an empty dictionary; does not throw.</summary>
    IReadOnlyDictionary<Symbol, string> Parse(string response, SemanticModel model, UnitSymbol unit, CppNameMap names);
}