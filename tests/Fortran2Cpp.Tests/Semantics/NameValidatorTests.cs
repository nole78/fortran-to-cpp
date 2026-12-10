using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Semantics;

public class NameValidatorTests
{
    private const string Program = """
        program p
        implicit none
        integer :: n, m, total
        integer, parameter :: k = 3
        n = 1
        m = 2
        total = n + m + k
        call helper(total)
        contains
        subroutine helper(t)
        integer :: t
        integer :: u
        u = t
        end subroutine helper
        end program p
        """;

    private static (SemanticModel Model, CppNameMap Map) Build(string source = Program)
    {
        var tree = TestParser.ParseOk(source, p => p.compilationUnit());
        var diag = new DiagnosticBag();
        var unit = (CompilationUnit)new AstBuilder("<test>", diag).Visit(tree);
        var model = new SemanticAnalyzer(diag).Analyze(unit);
        return (model, CppNameMap.Build(model));
    }

    private static Dictionary<Symbol, string> Suggest(UnitSymbol unit, params (string Var, string Name)[] items) =>
        items.ToDictionary(i => (Symbol)unit.Lookup(i.Var)!, i => i.Name);

    [Fact]
    public void Validate_GoodSuggestion_UpdatesMap()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];

        // Act
        var result = NameValidator.Validate(main, Suggest(main, ("n", "counter")), map);

        // Assert
        result.Accepted.ShouldBe(1);
        result.Rejected.ShouldBeEmpty();
        map.Get(main.Lookup("n")!).ShouldBe("counter");
    }

    [Theory]
    [InlineData("int")]
    [InlineData("class")]
    [InlineData("ipow")]
    [InlineData("main")]
    public void Validate_KeywordOrRuntimeName_IsRejected(string name)
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];

        // Act
        var result = NameValidator.Validate(main, Suggest(main, ("n", name)), map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
        map.Get(main.Lookup("n")!).ShouldBe("n");
    }

    [Theory]
    [InlineData("Counter")]
    [InlineData("1abc")]
    [InlineData("two words")]
    [InlineData("a-b")]
    [InlineData("")]
    public void Validate_BadForm_IsRejected(string name)
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];

        // Act
        var result = NameValidator.Validate(main, Suggest(main, ("n", name)), map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
        map.Get(main.Lookup("n")!).ShouldBe("n");
    }

    [Fact]
    public void Validate_TooLong_IsRejected()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];
        var name = new string('a', NameValidator.MaxLength + 1);

        // Act
        var result = NameValidator.Validate(main, Suggest(main, ("n", name)), map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
    }

    [Fact]
    public void Validate_ClashWithLocal_IsRejected()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];

        // Act
        var result = NameValidator.Validate(main, Suggest(main, ("n", "m")), map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
        map.Get(main.Lookup("n")!).ShouldBe("n");
    }

    [Fact]
    public void Validate_ClashWithHostVariable_IsRejected()
    {
        // Arrange: interna procedura vidi "total" iz hosta
        var (model, map) = Build();
        var inner = model.Units[0].Internal.Single();

        // Act
        var result = NameValidator.Validate(inner, Suggest(inner, ("u", "total")), map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
        map.Get(inner.Lookup("u")!).ShouldBe("u");
    }

    [Fact]
    public void Validate_ClashWithProcedureName_IsRejected()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];

        // Act
        var result = NameValidator.Validate(main, Suggest(main, ("n", "helper")), map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
    }

    [Fact]
    public void Validate_TwoSuggestionsSameName_RejectsTheSecond()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];
        var suggestions = new Dictionary<Symbol, string>   // Dictionary čuva redosled dodavanja dok se ništa ne briše
        {
            [main.Lookup("n")!] = "value",
            [main.Lookup("m")!] = "value",
        };

        // Act
        var result = NameValidator.Validate(main, suggestions, map);

        // Assert
        result.Accepted.ShouldBe(1);
        result.Rejected.Count.ShouldBe(1);
        map.Get(main.Lookup("n")!).ShouldBe("value");
        map.Get(main.Lookup("m")!).ShouldBe("m");
    }

    [Fact]
    public void Validate_FourGoodOneBad_KeepsTheGoodOnes()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];
        var suggestions = Suggest(main, ("n", "first"), ("m", "int"), ("total", "sum_all"));

        // Act
        var result = NameValidator.Validate(main, suggestions, map);

        // Assert
        result.Accepted.ShouldBe(2);
        result.Rejected.Count.ShouldBe(1);
        map.Get(main.Lookup("n")!).ShouldBe("first");
        map.Get(main.Lookup("m")!).ShouldBe("m");
        map.Get(main.Lookup("total")!).ShouldBe("sum_all");
    }

    [Fact]
    public void Validate_NamedConstant_IsRejected()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];

        // Act
        var result = NameValidator.Validate(main, Suggest(main, ("k", "size")), map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
        map.Get(main.Lookup("k")!).ShouldBe("k");
    }

    [Fact]
    public void Validate_SymbolFromAnotherUnit_IsRejected()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];
        var inner = main.Internal.Single();

        // Act: predlog za "u" iz interne procedure, a validira se glavni program
        var result = NameValidator.Validate(main, Suggest(inner, ("u", "unit_value")), map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
        map.Get(inner.Lookup("u")!).ShouldBe("u");
    }

    /// <summary>Predlog za samu proceduru <c>helper</c> dok se obrađuje njena jedinica.</summary>
    [Fact]
    public void Validate_OwnProcedure_UpdatesMap()
    {
        // Arrange
        var (model, map) = Build();
        var helper = model.Units[0].Internal.Single();

        // Act
        var result = NameValidator.Validate(helper, new Dictionary<Symbol, string> { [helper] = "print_total" }, map);

        // Assert
        result.Accepted.ShouldBe(1);
        result.Rejected.ShouldBeEmpty();
        map.Get(helper).ShouldBe("print_total");
    }

    /// <summary>Glavni program ne sme da preimenuje proceduru koju poziva; to radi samo njena jedinica.</summary>
    [Fact]
    public void Validate_ProcedureFromAnotherUnit_IsRejected()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];
        var helper = main.Internal.Single();

        // Act
        var result = NameValidator.Validate(main, new Dictionary<Symbol, string> { [helper] = "print_total" }, map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
        map.Get(helper).ShouldBe("helper");
    }

    /// <summary>Program nije u mapi (u C++-u je <c>main</c>), pa se ne preimenuje.</summary>
    [Fact]
    public void Validate_MainProgram_IsRejected()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];

        // Act
        var result = NameValidator.Validate(main, new Dictionary<Symbol, string> { [main] = "program_main" }, map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
    }

    /// <summary>
    /// Ime procedure ne sme da bude ime promenljive nigde u fajlu: <c>total</c> je u glavnom programu, a <c>u</c>
    /// u samoj proceduri (lokalna promenljiva bi zaklonila funkciju).
    /// </summary>
    [Theory]
    [InlineData("total")]
    [InlineData("u")]
    [InlineData("int")]
    public void Validate_ProcedureNameTakenOrReserved_IsRejected(string name)
    {
        // Arrange
        var (model, map) = Build();
        var helper = model.Units[0].Internal.Single();

        // Act
        var result = NameValidator.Validate(helper, new Dictionary<Symbol, string> { [helper] = name }, map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
        map.Get(helper).ShouldBe("helper");
    }

    /// <summary>Kad je procedura dobila novo ime, promenljiva u drugoj jedinici ne može da ga uzme.</summary>
    [Fact]
    public void Validate_VariableAfterProcedureRename_NewProcedureNameIsRejected()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];
        var helper = main.Internal.Single();
        NameValidator.Validate(helper, new Dictionary<Symbol, string> { [helper] = "print_total" }, map);

        // Act
        var result = NameValidator.Validate(main, Suggest(main, ("n", "print_total")), map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
        map.Get(main.Lookup("n")!).ShouldBe("n");
    }

    /// <summary>Procedura i njen argument u istom odgovoru ne smeju da dobiju isto ime.</summary>
    [Fact]
    public void Validate_ProcedureAndVariableSameNameInOneAnswer_RejectsTheSecond()
    {
        // Arrange
        var (model, map) = Build();
        var helper = model.Units[0].Internal.Single();
        var suggestions = new Dictionary<Symbol, string>
        {
            [helper] = "show",
            [helper.Lookup("t")!] = "show",
        };

        // Act
        var result = NameValidator.Validate(helper, suggestions, map, apply: false);

        // Assert
        result.Accepted.ShouldBe(1);
        result.Rejected.ShouldHaveSingleItem().Symbol.ShouldBe(helper.Lookup("t"));
    }

    [Fact]
    public void Validate_EmptySuggestions_ChangesNothing()
    {
        // Arrange
        var (model, map) = Build();
        var main = model.Units[0];

        // Act
        var result = NameValidator.Validate(main, new Dictionary<Symbol, string>(), map);

        // Assert
        result.Accepted.ShouldBe(0);
        result.Rejected.ShouldBeEmpty();
        map.Get(main.Lookup("n")!).ShouldBe("n");
    }
}
