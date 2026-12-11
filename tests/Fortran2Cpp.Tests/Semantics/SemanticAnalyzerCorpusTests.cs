using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Semantics;

/// <summary>
/// Semantics checked on simple programs from the corpus (01–05): the unit, the symbol table
/// (name, type, kind), and that valid programs have no diagnostics at all.
/// </summary>
public class SemanticAnalyzerCorpusTests
{
    /// <summary>The analysis result of one corpus program.</summary>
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

    /// <summary>01_hello: a program without variables.</summary>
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

    /// <summary>03_if: integer :: x; the conditions are logical.</summary>
    [Fact]
    public void Analyze_If_DeclaresIntegerAndAcceptsConditions()
    {
        // Arrange + Act
        var r = AnalyzeSample("03_if.f90");

        // Assert
        r.Diagnostics.Count.ShouldBe(0, Describe(r));
        ShouldHaveIntegerLocals(r.Model.Units[0], "x");
    }

    /// <summary>04_do: integer :: i, s; the loop variable, mod, exit and cycle inside the loop.</summary>
    [Fact]
    public void Analyze_Do_DeclaresLoopVariablesAndResolvesMod()
    {
        // Arrange + Act
        var r = AnalyzeSample("04_do.f90");

        // Assert
        r.Diagnostics.Count.ShouldBe(0, Describe(r));
        ShouldHaveIntegerLocals(r.Model.Units[0], "i", "s");
    }

    /// <summary>05_do_while: integer :: n, steps; do while with a logical condition.</summary>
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
    /// Every entity from a declaration in 02_aritmetika is bound to its variable
    /// (the back end reads the symbol by the declaration node).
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
