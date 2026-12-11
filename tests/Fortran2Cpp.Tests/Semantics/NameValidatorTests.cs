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
        // Arrange: the internal procedure sees "total" from the host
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
        var suggestions = new Dictionary<Symbol, string>   // Dictionary keeps insertion order as long as nothing is removed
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

        // Act: a suggestion for "u" from the internal procedure, while the main program is validated
        var result = NameValidator.Validate(main, Suggest(inner, ("u", "unit_value")), map);

        // Assert
        result.Rejected.Count.ShouldBe(1);
        map.Get(inner.Lookup("u")!).ShouldBe("u");
    }

    /// <summary>A suggestion for the procedure <c>helper</c> itself while its own unit is processed.</summary>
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

    /// <summary>The main program must not rename a procedure it calls; only that procedure's own unit does.</summary>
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

    /// <summary>The program is not in the map (in C++ it is <c>main</c>), so it is not renamed.</summary>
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
    /// A procedure name must not be the name of a variable anywhere in the file: <c>total</c> is in the main program, and <c>u</c>
    /// in the procedure itself (a local variable would shadow the function).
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

    /// <summary>Once a procedure got a new name, a variable in another unit cannot take it.</summary>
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

    /// <summary>A procedure and its argument in the same response must not get the same name.</summary>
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
