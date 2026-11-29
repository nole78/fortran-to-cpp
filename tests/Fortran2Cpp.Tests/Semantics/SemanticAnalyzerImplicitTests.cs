using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Semantics;

public class SemanticAnalyzerImplicitTests
{
    private static (SemanticModel Model, DiagnosticBag Diag) Analyze(string source)
    {
        var tree = TestParser.ParseOk(source, p => p.compilationUnit());
        var diag = new DiagnosticBag();
        var unit = (CompilationUnit)new AstBuilder("<test>", diag).Visit(tree);
        var model = new SemanticAnalyzer(diag).Analyze(unit);
        return (model, diag);
    }

    private static UnitSymbol MainUnit(SemanticModel m) => m.Units[0];


    /// <summary>Implicit none + deklarisano ime: nema dijagnostika.</summary>
    [Fact]
    public void Analyze_ImplicitNone_DeclaredName_NoDiagnostics()
    {
        // Arrange
        const string src = "program p\nimplicit none\nreal :: x\nx = 1.0\nend program p";

        // Act
        var (_, diag) = Analyze(src);

        // Assert
        diag.Count.ShouldBe(0);
    }

    /// <summary>Deklarisano ime ne dobija implicitni tip ni dijagnostiku.</summary>
    [Fact]
    public void Analyze_DeclaredName_IsNotImplicit()
    {
        // Arrange
        const string src = "program p\ninteger :: x\nx = 1\nend program p";

        // Act
        var (model, diag) = Analyze(src);

        // Assert
        diag.Any(d => d.Code == DiagnosticCodes.ImplicitlyTyped).ShouldBeFalse();
        MainUnit(model).Lookup("x")!.IsImplicitlyTyped.ShouldBeFalse();
    }

    /// <summary>Interna procedura vidi promenljive hosta (nema implicitne kopije).</summary>
    [Fact]
    public void Analyze_InternalProcedure_SeesHostVariable()
    {
        // Arrange
        const string src =
            "program p\nimplicit none\ninteger :: n\nn = 1\ncontains\nsubroutine s()\nn = 2\nend subroutine s\nend program p";

        // Act
        var (model, diag) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        MainUnit(model).Internal[0].Lookup("n").ShouldBeNull();   // nije lokalna u s, nego iz hosta
    }

    /// <summary>
    /// Funkcija bez deklaracije rezultata: tip po prvom slovu imena funkcije.
    /// <c>function f(x)</c> je real, <c>function kvadrat(x)</c> je real, <c>function nz(x)</c> je integer.
    /// </summary>
    [Theory]
    [InlineData("f", BaseType.Real)]
    [InlineData("nz", BaseType.Integer)]
    public void Analyze_FunctionWithoutResultDeclaration_ResultIsImplicit(string name, BaseType expected)
    {
        // Arrange
        var src = $"function {name}(x)\nreal :: x\n{name} = x\nend function {name}";

        // Act
        var (model, diag) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        var result = MainUnit(model).Result!;
        result.Kind.ShouldBe(VariableKind.FunctionResult);
        result.Type.Base.ShouldBe(expected);
        result.IsImplicitlyTyped.ShouldBeTrue();
    }

    /// <summary>Pod implicit none rezultat funkcije mora biti deklarisan (ili dat prefiksom).</summary>
    [Fact]
    public void Analyze_ImplicitNone_FunctionResultNotDeclared_ReportsF2C2001()
    {
        // Arrange
        const string src = "function f(x)\nimplicit none\nreal :: x\nf = x\nend function f";

        // Act
        var (_, diag) = Analyze(src);

        // Assert
        diag.Any(d => d.Code == DiagnosticCodes.UndeclaredName).ShouldBeTrue();
    }

    /// <summary>Prefiks daje tip rezultata, pa implicit none nije problem.</summary>
    [Fact]
    public void Analyze_ImplicitNone_FunctionWithPrefix_NoDiagnostics()
    {
        // Arrange
        const string src = "real function f(x)\nimplicit none\nreal :: x\nf = x\nend function f";

        // Act
        var (_, diag) = Analyze(src);

        // Assert
        diag.Count.ShouldBe(0);
    }

    /// <summary>
    /// Parametar bez deklaracije dobija tip po prvom slovu: i, n → integer; h, x → real.
    /// <c>subroutine s(i, h)</c>
    /// </summary>
    [Theory]
    [InlineData("i", BaseType.Integer)]
    [InlineData("n", BaseType.Integer)]
    [InlineData("h", BaseType.Real)]
    [InlineData("o", BaseType.Real)]
    public void Analyze_UndeclaredParam_TypedByFirstLetter(string name, BaseType expected)
    {
        // Arrange
        var src = $"subroutine s({name})\nend subroutine s";

        // Act
        var (model, diag) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        var v = MainUnit(model).Lookup(name)!;
        v.Type.Base.ShouldBe(expected);
        v.Kind.ShouldBe(VariableKind.Dummy);
        v.IsImplicitlyTyped.ShouldBeTrue();
    }

    /// <summary>Svaki implicitni parametar se prijavljuje kao Info F2C2003, a ne kao greška.</summary>
    [Fact]
    public void Analyze_UndeclaredParams_ReportInfoPerParam()
    {
        // Arrange
        const string src = "subroutine s(x, n)\nend subroutine s";

        // Act
        var (_, diag) = Analyze(src);

        // Assert
        var infos = diag.Where(d => d.Code == DiagnosticCodes.ImplicitlyTyped).ToList();
        infos.Count.ShouldBe(2);
        infos.ShouldAllBe(d => d.Severity == Severity.Info);
        diag.HasErrors.ShouldBeFalse();
    }

    /// <summary>Implicitni parametri ulaze u UnitSymbol.Variables i Params, redom iz zaglavlja.</summary>
    [Fact]
    public void Analyze_UndeclaredParams_AreInVariablesAndParams()
    {
        // Arrange
        const string src = "subroutine s(x, n)\nend subroutine s";

        // Act
        var (model, _) = Analyze(src);

        // Assert
        MainUnit(model).Variables.Select(v => v.Name).ShouldBe(["x", "n"]);
        MainUnit(model).Params.Select(v => v.Name).ShouldBe(["x", "n"]);
    }

    /// <summary>Delimično deklarisani parametri: deklarisan zadržava svoj tip, ostali su implicitni.</summary>
    [Fact]
    public void Analyze_PartlyDeclaredParams_DeclaredKeepsItsType()
    {
        // Arrange
        const string src = "subroutine s(a, b)\ndouble precision :: a\nend subroutine s";

        // Act
        var (model, _) = Analyze(src);

        // Assert
        var u = MainUnit(model);
        u.Lookup("a")!.Type.Base.ShouldBe(BaseType.DoublePrecision);
        u.Lookup("a")!.IsImplicitlyTyped.ShouldBeFalse();
        u.Lookup("b")!.IsImplicitlyTyped.ShouldBeTrue();
    }

    /// <summary>Pod implicit none nedeklarisan parametar je greška F2C2001 (promenljiva ipak postoji).</summary>
    [Fact]
    public void Analyze_ImplicitNone_UndeclaredParam_ReportsF2C2001()
    {
        // Arrange
        const string src = "subroutine s(x)\nimplicit none\nend subroutine s";

        // Act
        var (model, diag) = Analyze(src);

        // Assert
        diag.Any(d => d.Code == DiagnosticCodes.UndeclaredName).ShouldBeTrue();
        diag.Any(d => d.Code == DiagnosticCodes.ImplicitlyTyped).ShouldBeFalse();
        MainUnit(model).Lookup("x").ShouldNotBeNull();
    }

    /// <summary>Interna procedura nasleđuje implicit none od hosta (nedeklarisan parametar je greška).</summary>
    [Fact]
    public void Analyze_InternalProcedureParam_InheritsImplicitNone()
    {
        // Arrange
        const string src =
            "program p\nimplicit none\ncontains\nsubroutine s(k)\nend subroutine s\nend program p";

        // Act
        var (_, diag) = Analyze(src);

        // Assert
        diag.Any(d => d.Code == DiagnosticCodes.UndeclaredName).ShouldBeTrue();
    }

    /// <summary>Bez implicit none u hostu, parametar interne procedure je običan implicitni.</summary>
    [Fact]
    public void Analyze_InternalProcedureParam_WithoutImplicitNone_IsImplicit()
    {
        // Arrange
        const string src =
            "program p\ncontains\nsubroutine s(k)\nend subroutine s\nend program p";

        // Act
        var (model, diag) = Analyze(src);

        // Assert
        diag.HasErrors.ShouldBeFalse();
        MainUnit(model).Internal[0].Lookup("k")!.Type.Base.ShouldBe(BaseType.Integer);
    }
}
