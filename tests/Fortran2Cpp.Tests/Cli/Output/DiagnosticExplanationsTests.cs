using Fortran2Cpp.Cli.Output;
using Fortran2Cpp.Core.Diagnostics;
using Shouldly;

namespace Fortran2Cpp.Tests.Cli.Output;

/// <summary>
/// Code explanations are <c>docs/diagnostics/&lt;code&gt;.md</c>, embedded in the tool as resources (issue #79).
/// Every code has a file, every file matches a code, and the title is the same as <c>[Description]</c>.
/// </summary>
public sealed class DiagnosticExplanationsTests
{
    private static string DocsFolder => Path.Combine(CliTestHelpers.RepoRoot, "docs", "diagnostics");

    public static TheoryData<string> Codes() => new(DiagnosticCodes.All().Select(e => e.Code));

    [Theory]
    [MemberData(nameof(Codes))]
    public void TryGet_EveryCode_ShouldReturnEmbeddedExplanation(string code)
    {
        // Act
        var explanation = DiagnosticExplanations.TryGet(code);

        // Assert
        explanation.ShouldNotBeNull($"{code} has no embedded explanation (docs/diagnostics/{code}.md)");
        explanation.Code.ShouldBe(code);
        explanation.Markdown.ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public void TryGet_EveryCode_ShouldHaveSameTitleAsDescription(string code)
    {
        // Arrange
        DiagnosticCodes.TryGetTitle(code, out var expectedTitle).ShouldBeTrue();

        // Act
        var explanation = DiagnosticExplanations.TryGet(code)!;

        // Assert
        explanation.Title.ShouldBe(expectedTitle);
        explanation.Markdown.ShouldStartWith($"# {code}: {expectedTitle}\n");
    }

    [Fact]
    public void DocsFolder_EveryFile_ShouldMatchACode()
    {
        // Arrange
        var codes = DiagnosticCodes.All().Select(e => e.Code).ToHashSet(StringComparer.Ordinal);

        // Act
        var files = Directory.GetFiles(DocsFolder, "*.md").Select(Path.GetFileNameWithoutExtension).ToArray();

        // Assert
        files.ShouldAllBe(name => codes.Contains(name!), "docs/diagnostics contains a file that is not a code from DiagnosticCodes");
        files.Length.ShouldBe(codes.Count);
    }

    [Fact]
    public void All_Always_ShouldContainNothingButKnownCodes()
    {
        // Act
        var embedded = DiagnosticExplanations.All.Keys.ToArray();

        // Assert
        embedded.Length.ShouldBe(DiagnosticCodes.All().Count);
    }

    [Fact]
    public void TryGet_UnknownCode_ShouldReturnNull()
    {
        // Act
        var explanation = DiagnosticExplanations.TryGet("F2C0000");

        // Assert
        explanation.ShouldBeNull();
    }

    [Fact]
    public void TryGet_LowercaseCode_ShouldFindExplanation()
    {
        // Act
        var explanation = DiagnosticExplanations.TryGet("f2c3003");

        // Assert
        explanation.ShouldNotBeNull();
        explanation.Code.ShouldBe("F2C3003");
    }

    [Fact]
    public void Help_ArraySection_ShouldBeFirstSentenceOfHelpSection()
    {
        // Act
        var explanation = DiagnosticExplanations.TryGet("F2C3003")!;

        // Assert
        explanation.Help.ShouldBe("Declare arrays with explicit bounds and at most two dimensions, and write array ranges as loops over the elements");
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public void Help_EveryCode_ShouldBeOneLineWhenPresent(string code)
    {
        // Act
        var help = DiagnosticExplanations.TryGet(code)!.Help;

        // Assert
        if (help is not null)
        {
            help.ShouldNotContain('\n');
            help.ShouldNotBeNullOrWhiteSpace();
            help.ShouldNotEndWith(".");
        }
    }

    [Fact]
    public void Help_CodeWithoutHelpSection_ShouldBeNull()
    {
        // Act
        var explanation = DiagnosticExplanations.TryGet("F2C1002")!;

        // Assert
        explanation.Markdown.ShouldNotContain("## Help");
        explanation.Help.ShouldBeNull();
    }
}
