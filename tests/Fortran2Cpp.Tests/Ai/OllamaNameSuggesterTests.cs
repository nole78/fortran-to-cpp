using Fortran2Cpp.Ai;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Microsoft.Extensions.AI;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Ai;

public class OllamaNameSuggesterTests
{
    /// <summary>Lažni klijent: ponašanje zadaje test, Ollame nema.</summary>
    private sealed class FakeChatClient(Func<CancellationToken, Task<ChatResponse>> reply) : IChatClient
    {
        public int Calls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            return reply(cancellationToken);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    /// <summary>Svaki odgovor čita kao „ime promenljive n postaje tekst odgovora“.</summary>
    private sealed class FakeFormat : IUnitPromptFormat
    {
        public ChatResponseFormat ResponseFormat => ChatResponseFormat.Json;

        public ChatMessage BuildRetry(SemanticModel model, UnitSymbol unit, IReadOnlyList<RejectedName> rejected) =>
            new(ChatRole.User, "retry: " + string.Join(", ", rejected.Select(r => r.Name)));

        public IList<ChatMessage> Build(SemanticModel model, UnitSymbol unit) =>
            [new ChatMessage(ChatRole.User, "prompt")];

        public IReadOnlyDictionary<Symbol, string> Parse(string response, SemanticModel model, UnitSymbol unit) =>
            new Dictionary<Symbol, string> { [unit.Lookup("n")!] = response };
    }

    private static (SemanticModel Model, UnitSymbol Unit) Analyze()
    {
        var tree = TestParser.ParseOk("program p\nimplicit none\ninteger :: n\nn = 1\nend program p", p => p.compilationUnit());
        var diag = new DiagnosticBag();
        var unit = (CompilationUnit)new AstBuilder("<test>", diag).Visit(tree);
        var model = new SemanticAnalyzer(diag).Analyze(unit);
        return (model, model.Units[0]);
    }

    private static OllamaNameSuggester Suggester(FakeChatClient client, List<string> warnings, TimeSpan? timeout = null, string? cache = null) =>
        new(client, new FakeFormat(), new AiOptions { Timeout = timeout ?? TimeSpan.FromSeconds(5), CacheDirectory = cache }, warnings.Add);

    [Fact]
    public async Task SuggestAsync_ModelAnswers_ReturnsParsedSuggestions()
    {
        // Arrange
        var (model, unit) = Analyze();
        var warnings = new List<string>();
        var client = new FakeChatClient(_ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "counter"))));

        // Act
        var result = await Suggester(client, warnings).SuggestAsync(model, unit, CancellationToken.None);

        // Assert
        result[unit.Lookup("n")!].ShouldBe("counter");
        warnings.ShouldBeEmpty();
    }

    [Fact]
    public async Task SuggestAsync_ClientThrows_ReturnsEmptyAndWarns()
    {
        // Arrange
        var (model, unit) = Analyze();
        var warnings = new List<string>();
        var client = new FakeChatClient(_ => throw new HttpRequestException("connection refused"));

        // Act
        var result = await Suggester(client, warnings).SuggestAsync(model, unit, CancellationToken.None);

        // Assert
        result.ShouldBeEmpty();
        warnings.Count.ShouldBe(1);
        warnings[0].ShouldContain("connection refused");
    }

    [Fact]
    public async Task SuggestAsync_ModelTooSlow_ReturnsEmptyAndWarns()
    {
        // Arrange
        var (model, unit) = Analyze();
        var warnings = new List<string>();
        var client = new FakeChatClient(async ct =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "late"));
        });

        // Act
        var result = await Suggester(client, warnings, TimeSpan.FromMilliseconds(50))
            .SuggestAsync(model, unit, CancellationToken.None);

        // Assert
        result.ShouldBeEmpty();
        warnings.Count.ShouldBe(1);
    }

    [Fact]
    public async Task SuggestAsync_CallerCancels_PropagatesCancellation()
    {
        // Arrange
        var (model, unit) = Analyze();
        var client = new FakeChatClient(async ct =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "late"));
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        // Act
        var act = () => Suggester(client, []).SuggestAsync(model, unit, cts.Token);

        // Assert
        await Should.ThrowAsync<OperationCanceledException>(act);
    }

    private static FakeChatClient Replies(params string[] answers)
    {
        var i = 0;
        return new FakeChatClient(_ => Task.FromResult(
            new ChatResponse(new ChatMessage(ChatRole.Assistant, answers[Math.Min(i++, answers.Length - 1)]))));
    }

    [Fact]
    public async Task SuggestAsync_FirstAnswerRejected_AsksOnceMoreAndUsesNewAnswer()
    {
        // Arrange: "int" je C++ ključna reč, validator ga odbija
        var (model, unit) = Analyze();
        var client = Replies("int", "counter");

        // Act
        var result = await Suggester(client, []).SuggestAsync(model, unit, CancellationToken.None);

        // Assert
        client.Calls.ShouldBe(2);
        result[unit.Lookup("n")!].ShouldBe("counter");
    }

    [Fact]
    public async Task SuggestAsync_SecondAnswerAlsoBad_StopsAfterOneRetry()
    {
        // Arrange
        var (model, unit) = Analyze();
        var client = Replies("int", "class");

        // Act
        await Suggester(client, []).SuggestAsync(model, unit, CancellationToken.None);

        // Assert: više krugova nema smisla; konačno odbijanje je posao NameValidator-a
        client.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task SuggestAsync_SameInputTwice_SecondComesFromCache()
    {
        // Arrange
        var (model, unit) = Analyze();
        var dir = Path.Combine(Path.GetTempPath(), "f2c-cache-test-" + Guid.NewGuid());
        var client = Replies("counter");

        try
        {
            // Act
            var suggester = Suggester(client, [], cache: dir);
            await suggester.SuggestAsync(model, unit, CancellationToken.None);
            var again = await suggester.SuggestAsync(model, unit, CancellationToken.None);

            // Assert
            client.Calls.ShouldBe(1);
            again[unit.Lookup("n")!].ShouldBe("counter");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
