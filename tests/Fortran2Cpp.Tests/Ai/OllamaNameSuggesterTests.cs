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
    /// <summary>A fake client: the test sets the behavior, there is no Ollama.</summary>
    private sealed class FakeChatClient(Func<CancellationToken, Task<ChatResponse>> reply) : IChatClient
    {
        public int Calls { get; private set; }
        public List<IReadOnlyList<ChatMessage>> Requests { get; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            Requests.Add(messages.ToArray());
            return reply(cancellationToken);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    /// <summary>Reads every response as "the variable name n becomes the response text".</summary>
    private sealed class FakeFormat(string cacheKey = "fake") : IUnitPromptFormat
    {
        public ChatResponseFormat ResponseFormat => ChatResponseFormat.Json;

        public string CacheKey => cacheKey;

        public ChatMessage BuildRetry(
            SemanticModel model, UnitSymbol unit, CppNameMap names, IReadOnlyList<RejectedName> rejected) =>
            new(ChatRole.User, "retry: " + string.Join(", ", rejected.Select(r => r.Name)));

        public IList<ChatMessage> Build(SemanticModel model, UnitSymbol unit, CppNameMap names) =>
            [new ChatMessage(ChatRole.User, "prompt " + string.Join(",", unit.Variables.Select(names.Get)))];

        public IReadOnlyDictionary<Symbol, string> Parse(
            string response, SemanticModel model, UnitSymbol unit, CppNameMap names)
        {
            var suggestions = new Dictionary<Symbol, string>();
            foreach (var item in response.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var separator = item.IndexOf('=');
                var symbolName = separator < 0 ? "n" : item[..separator];
                var suggestedName = separator < 0 ? item : item[(separator + 1)..];
                var symbol = unit.Lookup(symbolName);
                if (symbol is not null)
                    suggestions[symbol] = suggestedName;
            }
            return suggestions;
        }
    }

    private static (SemanticModel Model, UnitSymbol Unit) Analyze()
    {
        var tree = TestParser.ParseOk("program p\nimplicit none\ninteger :: n, m\nn = 1\nm = 2\nend program p", p => p.compilationUnit());
        var diag = new DiagnosticBag();
        var unit = (CompilationUnit)new AstBuilder("<test>", diag).Visit(tree);
        var model = new SemanticAnalyzer(diag).Analyze(unit);
        return (model, model.Units[0]);
    }

    private static OllamaNameSuggester Suggester(FakeChatClient client, List<string> warnings, TimeSpan? timeout = null, string? cache = null, string cacheKey = "fake") =>
        new(client, new FakeFormat(cacheKey), new AiOptions { Timeout = timeout ?? TimeSpan.FromSeconds(5), CacheDirectory = cache }, warnings.Add);

    [Fact]
    public async Task SuggestAsync_ModelAnswers_ReturnsParsedSuggestions()
    {
        // Arrange
        var (model, unit) = Analyze();
        var warnings = new List<string>();
        var client = new FakeChatClient(_ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "counter"))));

        // Act
        var result = await Suggester(client, warnings).SuggestAsync(model, unit, CppNameMap.Build(model), CancellationToken.None);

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
        var result = await Suggester(client, warnings).SuggestAsync(model, unit, CppNameMap.Build(model), CancellationToken.None);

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
            .SuggestAsync(model, unit, CppNameMap.Build(model), CancellationToken.None);

        // Assert
        result.ShouldBeEmpty();
        warnings.Count.ShouldBe(1);
    }

    [Fact]
    public async Task SuggestAsync_ModelTooSlow_WarningNamesUnitAndSuggestsAiTimeout()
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
        await Suggester(client, warnings, TimeSpan.FromMilliseconds(50))
            .SuggestAsync(model, unit, CppNameMap.Build(model), CancellationToken.None);

        // Assert
        var warning = warnings.ShouldHaveSingleItem();
        warning.ShouldContain($"'{unit.Name}'");
        warning.ShouldContain("--ai-timeout");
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
        var act = () => Suggester(client, []).SuggestAsync(model, unit, CppNameMap.Build(model), cts.Token);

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
    public async Task SuggestAsync_FirstAnswerRejected_RetryKeepsValidNamesAndIncludesAssistantTurn()
    {
        // Arrange: n is valid, m gets a C++ keyword and must be fixed in the retry
        var (model, unit) = Analyze();
        var client = Replies("n=counter,m=int", "m=total");
        var names = CppNameMap.Build(model);

        // Act
        var result = await Suggester(client, []).SuggestAsync(model, unit, names, CancellationToken.None);

        // Assert
        client.Calls.ShouldBe(2);
        result[unit.Lookup("n")!].ShouldBe("counter");
        result[unit.Lookup("m")!].ShouldBe("total");
        client.Requests[1].ShouldContain(message =>
            message.Role == ChatRole.Assistant && message.Text == "n=counter,m=int");
        client.Requests[1].Last().Text.ShouldContain("retry");
    }

    [Fact]
    public async Task SuggestAsync_SecondAnswerAlsoBad_StopsAfterOneRetry()
    {
        // Arrange
        var (model, unit) = Analyze();
        var client = Replies("int", "class");

        // Act
        await Suggester(client, []).SuggestAsync(model, unit, CppNameMap.Build(model), CancellationToken.None);

        // Assert: more rounds make no sense; the final rejection is NameValidator's job
        client.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task SuggestAsync_ChangedPromptContext_DoesNotUseOldCacheEntry()
    {
        // Arrange
        var (model, unit) = Analyze();
        var dir = Path.Combine(Path.GetTempPath(), "f2c-cache-context-test-" + Guid.NewGuid());
        var client = Replies("counter", "next_counter");
        var names = CppNameMap.Build(model);

        try
        {
            // Act
            var suggester = Suggester(client, [], cache: dir);
            await suggester.SuggestAsync(model, unit, names, CancellationToken.None);
            names.Replace(unit.Lookup("n")!, "existing_name");
            var again = await suggester.SuggestAsync(model, unit, names, CancellationToken.None);

            // Assert
            client.Calls.ShouldBe(2);
            again[unit.Lookup("n")!].ShouldBe("next_counter");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task SuggestAsync_ChangedRetryTemplateOrSchema_DoesNotUseOldCacheEntry()
    {
        // Arrange: the same messages, but a different format CacheKey (e.g. a changed retry.txt)
        var (model, unit) = Analyze();
        var dir = Path.Combine(Path.GetTempPath(), "f2c-cache-key-test-" + Guid.NewGuid());
        var client = Replies("counter", "next_counter");
        var names = CppNameMap.Build(model);

        try
        {
            // Act
            await Suggester(client, [], cache: dir, cacheKey: "retry v1").SuggestAsync(model, unit, names, CancellationToken.None);
            var again = await Suggester(client, [], cache: dir, cacheKey: "retry v2").SuggestAsync(model, unit, names, CancellationToken.None);

            // Assert
            client.Calls.ShouldBe(2);
            again[unit.Lookup("n")!].ShouldBe("next_counter");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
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
            var names = CppNameMap.Build(model);
            await suggester.SuggestAsync(model, unit, names, CancellationToken.None);
            var again = await suggester.SuggestAsync(model, unit, names, CancellationToken.None);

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
