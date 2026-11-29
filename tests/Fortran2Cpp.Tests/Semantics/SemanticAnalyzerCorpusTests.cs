using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Semantics;

/// <summary>
/// Semantika proverena na prostim programima iz korpusa (01–05): jedinica, tabela simbola
/// (ime, tip, vrsta) i to da ispravni programi nemaju nijednu dijagnostiku.
/// </summary>
public class SemanticAnalyzerCorpusTests
{
    /// <summary>Rezultat analize jednog programa iz korpusa.</summary>
    private sealed record Analyzed(CompilationUnit Ast, SemanticModel Model, DiagnosticBag Diagnostics);

    private static Analyzed AnalyzeSample(string fileName)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "samples", "free-form")))
            dir = Path.GetDirectoryName(dir);

        if (dir is null)
            throw new DirectoryNotFoundException("Nema samples/free-form/ iznad " + AppContext.BaseDirectory);

        var text = File.ReadAllText(Path.Combine(dir, "samples", "free-form", fileName));

        var tree = TestParser.ParseOk(text, p => p.compilationUnit(), fileName);
        var diag = new DiagnosticBag();
        var ast = (CompilationUnit)new AstBuilder(fileName, diag).Visit(tree);
        var model = new SemanticAnalyzer(diag).Analyze(ast);
        return new Analyzed(ast, model, diag);
    }

    private static string Describe(Analyzed r) =>
        string.Join("; ", r.Diagnostics.Select(d => d.ToString()));

    private static void ShouldHaveIntegerLocals(UnitSymbol unit, params string[] names)
    {
        unit.Variables.Select(v => v.Name).ShouldBe(names, ignoreOrder: true);
        foreach (var v in unit.Variables)
        {
            v.Type.Base.ShouldBe(BaseType.Integer);
            v.Type.IsArray.ShouldBeFalse();
            v.Kind.ShouldBe(VariableKind.Local);
            v.IsImplicitlyTyped.ShouldBeFalse();
        }
    }

    /// <summary>01_hello: program bez promenljiva.</summary>
    [Fact]
    public void Analyze_Hello_HasProgramUnitWithoutVariables()
    {
        // Arrange + Act
        var r = AnalyzeSample("01_hello.f90");

        // Assert
        r.Diagnostics.Count.ShouldBe(0, Describe(r));
        var unit = r.Model.Units.ShouldHaveSingleItem();
        unit.Name.ShouldBe("hello");
        unit.Kind.ShouldBe(UnitKind.Program);
        unit.Variables.ShouldBeEmpty();
    }

    /// <summary>02_aritmetika: integer :: a, b, c.</summary>
    [Fact]
    public void Analyze_Arithmetic_DeclaresThreeIntegers()
    {
        // Arrange + Act
        var r = AnalyzeSample("02_aritmetika.f90");

        // Assert
        r.Diagnostics.Count.ShouldBe(0, Describe(r));
        ShouldHaveIntegerLocals(r.Model.Units[0], "a", "b", "c");
    }

    /// <summary>03_if: integer :: x; uslovi su logical.</summary>
    [Fact]
    public void Analyze_If_DeclaresIntegerAndAcceptsConditions()
    {
        // Arrange + Act
        var r = AnalyzeSample("03_if.f90");

        // Assert
        r.Diagnostics.Count.ShouldBe(0, Describe(r));
        ShouldHaveIntegerLocals(r.Model.Units[0], "x");
    }

    /// <summary>04_do: integer :: i, s; promenljiva petlje, mod, exit i cycle unutar petlje.</summary>
    [Fact]
    public void Analyze_Do_DeclaresLoopVariablesAndResolvesMod()
    {
        // Arrange + Act
        var r = AnalyzeSample("04_do.f90");

        // Assert
        r.Diagnostics.Count.ShouldBe(0, Describe(r));
        ShouldHaveIntegerLocals(r.Model.Units[0], "i", "s");
    }

    /// <summary>05_do_while: integer :: n, steps; do while sa logičkim uslovom.</summary>
    [Fact]
    public void Analyze_DoWhile_DeclaresIntegers()
    {
        // Arrange + Act
        var r = AnalyzeSample("05_do_while.f90");

        // Assert
        r.Diagnostics.Count.ShouldBe(0, Describe(r));
        ShouldHaveIntegerLocals(r.Model.Units[0], "n", "steps");
    }

    /// <summary>
    /// Svaki entitet iz deklaracije u 02_aritmetika je vezan za svoju promenljivu
    /// (David čita simbol po čvoru deklaracije).
    /// </summary>
    [Fact]
    public void Analyze_Arithmetic_EveryDeclaredEntityIsBoundToVariable()
    {
        // Arrange
        var r = AnalyzeSample("02_aritmetika.f90");
        var entities = r.Ast.Units[0].Decls
            .OfType<TypeDecl>()
            .SelectMany(d => d.Entities)
            .ToList();

        // Act
        var variables = entities.Select(e => r.Model.GetVariable(e)).ToList();

        // Assert
        variables.Select(v => v.Name).ShouldBe(["a", "b", "c"]);
        variables.ShouldAllBe(v => v.Owner == r.Model.Units[0]);
    }
}
