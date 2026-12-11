using System.Text.RegularExpressions;
using Fortran2Cpp.Ai;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Microsoft.Extensions.AI;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Ai;

public class NamePromptFormatTests
{
    private const string Source = """
        program p
        implicit none
        integer :: n, total
        integer, parameter :: k = 3
        n = 1
        total = n + k
        call helper(total)
        contains
        subroutine helper(t)
        integer, intent(in) :: t
        integer :: u
        u = t
        end subroutine helper
        end program p
        """;

    private static (SemanticModel Model, NamePromptFormat Format) Setup()
    {
        var tree = TestParser.ParseOk(Source, p => p.compilationUnit());
        var diag = new DiagnosticBag();
        var unit = (CompilationUnit)new AstBuilder("<test>", diag).Visit(tree);
        return (new SemanticAnalyzer(diag).Analyze(unit), new NamePromptFormat(Source));
    }

    private static string UserText(IList<ChatMessage> messages) => messages.Single(m => m.Role == ChatRole.User).Text;

    private static CppNameMap Names(SemanticModel model) => CppNameMap.Build(model);

    /// <summary>The id the model saw for a variable (v1, v2...), from the prompt.</summary>
    private static string IdOf(string prompt, string name) =>
        Regex.Match(prompt, $@"(v\d+): {name} \(").Groups[1].Value;

    [Fact]
    public void Build_MainProgram_ListsRenamableVariablesAndTakenNames()
    {
        // Arrange
        var (model, format) = Setup();

        // Act
        var text = UserText(format.Build(model, model.Units[0], Names(model)));

        // Assert
        text.ShouldContain("n (INTEGER, local)");
        text.ShouldContain("total (INTEGER, local)");
        text.ShouldNotContain("k (INTEGER");        // a PARAMETER constant is not renamed
        text.ShouldContain("Names already in use:");
        text.ShouldContain("helper");                // the procedure name is taken
        text.ShouldContain("n = 1");                 // the unit's source is in the prompt
    }

    [Fact]
    public void Build_UsesNamesAlreadyAssignedInCppNameMap()
    {
        // Arrange
        var (model, format) = Setup();
        var main = model.Units[0];
        var names = Names(model);
        names.Replace(main.Lookup("n")!, "counter");

        // Act
        var text = UserText(format.Build(model, main, names));

        // Assert
        text.ShouldContain("counter");
        text.ShouldContain("Names already in use:");
    }

    [Fact]
    public void Build_Procedure_SendsOnlyItsOwnSourceAndArgumentsWithIntent()
    {
        // Arrange
        var (model, format) = Setup();
        var helper = model.Units[0].Internal.Single();

        // Act
        var text = UserText(format.Build(model, helper, Names(model)));

        // Assert
        text.ShouldContain("t (INTEGER, argument, intent in)");
        text.ShouldContain("u = t");
        text.ShouldNotContain("n = 1");
    }

    [Fact]
    public void Build_Procedure_ListsProcedureItselfAsP1()
    {
        // Arrange
        var (model, format) = Setup();
        var helper = model.Units[0].Internal.Single();

        // Act
        var text = UserText(format.Build(model, helper, Names(model)));

        // Assert
        text.ShouldContain("p1: helper (SUBROUTINE)");
    }

    [Fact]
    public void Build_MainProgram_DoesNotListProgramAsRenamable()
    {
        // Arrange
        var (model, format) = Setup();

        // Act
        var text = UserText(format.Build(model, model.Units[0], Names(model)));

        // Assert
        text.ShouldNotContain("p1:");
    }

    /// <summary>The list of taken names has the C++ name of the other procedure, not the Fortran name.</summary>
    [Fact]
    public void Build_RenamedProcedure_TakenNamesUseCppName()
    {
        // Arrange
        var (model, format) = Setup();
        var names = Names(model);
        names.Replace(model.Units[0].Internal.Single(), "print_total");

        // Act
        var text = UserText(format.Build(model, model.Units[0], names));

        // Assert
        text.ShouldContain("print_total");
    }

    [Fact]
    public void Parse_ProcedureId_MapsToUnitSymbol()
    {
        // Arrange
        var (model, format) = Setup();
        var helper = model.Units[0].Internal.Single();
        const string json = """{"renames":[{"id":"p1","name":"print_total"}]}""";

        // Act
        var result = format.Parse(json, model, helper, Names(model));

        // Assert
        result.ShouldHaveSingleItem().Key.ShouldBe(helper);
        result[helper].ShouldBe("print_total");
    }

    [Fact]
    public void BuildRetry_RejectedProcedure_MentionsP1()
    {
        // Arrange
        var (model, format) = Setup();
        var helper = model.Units[0].Internal.Single();
        var rejected = new[] { new RejectedName(helper, "delete", "is a C++ keyword") };

        // Act
        var text = format.BuildRetry(model, helper, Names(model), rejected).Text;

        // Assert
        text.ShouldContain("p1: 'delete' - is a C++ keyword");
    }

    [Fact]
    public void Parse_ValidJson_MapsIdsToSymbols()
    {
        // Arrange
        var (model, format) = Setup();
        var main = model.Units[0];
        var names = Names(model);
        var prompt = UserText(format.Build(model, main, names));
        var json = $$"""{"renames":[{"id":"{{IdOf(prompt, "total")}}","name":"sum_all"}]}""";

        // Act
        var result = format.Parse(json, model, main, names);

        // Assert
        result.Count.ShouldBe(1);
        result[main.Lookup("total")!].ShouldBe("sum_all");
    }

    [Fact]
    public void Parse_FencesAndTextAroundJson_AreIgnored()
    {
        // Arrange
        var (model, format) = Setup();
        var main = model.Units[0];
        var names = Names(model);
        var id = IdOf(UserText(format.Build(model, main, names)), "n");
        var answer = $"Evo predloga:\n```json\n{{\"renames\":[{{\"id\":\"{id}\",\"name\":\"count\"}}]}}\n```\nGotovo.";

        // Act
        var result = format.Parse(answer, model, main, names);

        // Assert
        result[main.Lookup("n")!].ShouldBe("count");
    }

    [Theory]
    [InlineData("")]
    [InlineData("nema json-a")]
    [InlineData("{ this is not json }")]
    [InlineData("""{"renames": "not an array"}""")]
    [InlineData("""{"renames":[{"id":"v99","name":"x"}]}""")]       // nepoznat id
    [InlineData("""{"renames":[{"id":"v1","name":42}]}""")]         // the name is not text
    [InlineData("""{"renames":[{"name":"x"}]}""")]                  // no id
    public void Parse_Garbage_ReturnsEmpty(string answer)
    {
        // Arrange
        var (model, format) = Setup();

        // Act
        var result = format.Parse(answer, model, model.Units[0], Names(model));

        // Assert
        result.ShouldBeEmpty();
    }

    [Fact]
    public void BuildRetry_MentionsIdRejectedNameAndReason()
    {
        // Arrange
        var (model, format) = Setup();
        var main = model.Units[0];
        var names = Names(model);
        var id = IdOf(UserText(format.Build(model, main, names)), "n");
        var rejected = new[] { new RejectedName(main.Lookup("n")!, "int", "is a C++ keyword") };

        // Act
        var text = format.BuildRetry(model, main, names, rejected).Text;

        // Assert
        text.ShouldContain($"{id}: 'int' - is a C++ keyword");
    }
}
