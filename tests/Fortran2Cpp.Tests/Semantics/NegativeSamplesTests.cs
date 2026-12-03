using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Semantics;

/// <summary>
/// Negativni uzorci u samples/negative/ imaju komentar <c>! expect: F2C....</c>.
/// Legacy type_mismatch.f90 se proverava odvojeno jer integer-to-logical conversion is allowed.
/// </summary>
public class NegativeSamplesTests
{
    private static string FindNegativeSamplesDirectory()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "samples", "negative")))
            dir = Path.GetDirectoryName(dir);

        if (dir is null)
            throw new DirectoryNotFoundException("Nema samples/negative/ iznad " + AppContext.BaseDirectory);

        return Path.Combine(dir, "samples", "negative");
    }

    public static IEnumerable<object[]> Samples()
    {
        var directory = FindNegativeSamplesDirectory();
        foreach (var file in Directory.GetFiles(directory, "*.f90")
                     .Where(file => Path.GetFileName(file) != "type_mismatch.f90")
                     .Order())
            yield return [Path.GetFileName(file), file];
    }

    /// <summary>Isti tok kao u prednjem delu transpajlera: parser → AstBuilder → detektor → analizator.</summary>
    private static DiagnosticBag Analyze(string text, string file)
    {
        var diag = new DiagnosticBag();
        var tree = TestParser.Parse(text, diag, p => p.compilationUnit(), file);
        if (diag.HasErrors) return diag;   // sa sintaksnom greškom se AST ne gradi

        var ast = (CompilationUnit)new AstBuilder(file, diag).Visit(tree);
        UnsupportedDetector.Check(ast, diag);
        new SemanticAnalyzer(diag).Analyze(ast);
        return diag;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Analyze_NegativeSample_ReportsExpectedCode(string name, string path)
    {
        // Arrange
        var text = File.ReadAllText(path);
        var first = text.Split('\n')[0].Trim();
        first.ShouldStartWith("! expect:", customMessage: $"{name}: prva linija mora biti '! expect: F2C....'");
        var expected = first["! expect:".Length..].Trim();

        // Act
        var diag = Analyze(text, name);

        // Assert
        diag.Any(d => d.Code == expected)
            .ShouldBeTrue($"{name}: očekivana šifra {expected}, dobijeno: " +
                          string.Join(", ", diag.Select(d => d.Code)));
        diag.CanGenerate.ShouldBeFalse($"{name}: kod se ne sme generisati");
    }

    [Fact]
    public void Analyze_IntegerToLogicalLegacySample_IsAllowed()
    {
        // Arrange
        var path = Path.Combine(FindNegativeSamplesDirectory(), "type_mismatch.f90");
        var text = File.ReadAllText(path);

        // Act
        var diag = Analyze(text, path);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        diag.CanGenerate.ShouldBeTrue();
    }
}
