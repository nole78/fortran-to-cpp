using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Semantics;

public class CppNameMapTests
{
    private static (SemanticModel Model, CppNameMap Map) Build(string source)
    {
        var tree = TestParser.ParseOk(source, p => p.compilationUnit());
        var diag = new DiagnosticBag();
        var unit = (CompilationUnit)new AstBuilder("<test>", diag).Visit(tree);
        var model = new SemanticAnalyzer(diag).Analyze(unit);
        return (model, CppNameMap.Build(model));
    }

    private static string NameOf(SemanticModel model, CppNameMap map, int unitIndex, string fortranName) =>
        map.Get(model.Units[unitIndex].Lookup(fortranName)!);

    [Theory]
    [InlineData("int", "int_")]
    [InlineData("new", "new_")]
    [InlineData("class", "class_")]
    [InlineData("main", "main_")]
    [InlineData("concat", "concat_")]
    [InlineData("ipow", "ipow_")]
    public void Build_ReservedName_GetsUnderscoreSuffix(string fortran, string expected)
    {
        // Arrange
        var src = $"program p\nimplicit none\ninteger :: {fortran}\n{fortran} = 1\nend program p";

        // Act
        var (model, map) = Build(src);

        // Assert
        NameOf(model, map, 0, fortran).ShouldBe(expected);
    }

    [Fact]
    public void Build_OrdinaryNames_StayUnchanged()
    {
        // Arrange
        const string src = "program p\nimplicit none\ninteger :: n\nreal :: x\nn = 1\nx = 2.0\nend program p";

        // Act
        var (model, map) = Build(src);

        // Assert
        NameOf(model, map, 0, "n").ShouldBe("n");
        NameOf(model, map, 0, "x").ShouldBe("x");
    }

    [Fact]
    public void Build_SuffixedNameAlreadyDeclared_PicksNextFreeName()
    {
        // Arrange: "int" must become something other than "int_", because that name already exists
        const string src = "program p\nimplicit none\ninteger :: int, int_\nint = 1\nint_ = 2\nend program p";

        // Act
        var (model, map) = Build(src);

        // Assert
        NameOf(model, map, 0, "int_").ShouldBe("int_");
        NameOf(model, map, 0, "int").ShouldBe("int_2");
    }

    [Fact]
    public void Build_HostAndInternalProcedure_ShareScope()
    {
        // Arrange: the internal procedure has its own "int_", the host has "int"
        const string src = """
            program p
            implicit none
            integer :: int
            int = 1
            call s()
            contains
            subroutine s()
            integer :: int_
            int_ = 2
            end subroutine s
            end program p
            """;

        // Act
        var (model, map) = Build(src);

        // Assert
        var host = NameOf(model, map, 0, "int");
        var inner = map.Get(model.Units[0].Internal.Single().Lookup("int_")!);
        host.ShouldNotBe(inner);
    }

    [Fact]
    public void Build_FunctionResult_KeepsFunctionName()
    {
        // Arrange
        const string src = """
            program p
            implicit none
            real :: y
            y = sq(2.0)
            contains
            function sq(x) result(sq)
            real :: x, sq
            sq = x * x
            end function sq
            end program p
            """;

        // Act
        var (model, map) = Build(src);

        // Assert
        var fn = model.Units[0].Internal.Single();
        map.Get(fn.Lookup("sq")!).ShouldBe("sq");
    }

    [Fact]
    public void Build_EveryVariableHasName()
    {
        // Arrange
        const string src = "program p\ninteger :: int\nint = 1\nk = 2\nend program p";   // k is implicit

        // Act
        var (model, map) = Build(src);

        // Assert
        foreach (var v in model.Units.SelectMany(u => u.Variables))
            map.TryGet(v, out _).ShouldBeTrue($"'{v.Name}' nema ime");
    }

    [Fact]
    public void Replace_ChangesNameAndKeepsOldNameTaken()
    {
        // Arrange
        var (model, map) = Build("program p\nimplicit none\ninteger :: n, m\nn = 1\nm = 2\nend program p");
        var n = model.Units[0].Lookup("n")!;
        var m = model.Units[0].Lookup("m")!;

        // Act
        map.Replace(n, "count");

        // Assert
        map.Get(n).ShouldBe("count");
        map.Get(m).ShouldBe("m");
        map.IsTaken(m, "count").ShouldBeTrue();
        map.IsTaken(m, "n").ShouldBeTrue();
        map.IsTaken(m, "total").ShouldBeFalse();
    }

    /// <summary>
    /// program p
    ///   call {name}()
    /// contains
    ///   subroutine {name}()
    ///   end subroutine
    /// end program
    /// </summary>
    [Theory]
    [InlineData("delete", "delete_")]
    [InlineData("template", "template_")]
    [InlineData("concat", "concat_")]
    [InlineData("show", "show")]
    public void Build_ProcedureName_ReservedGetsUnderscoreSuffix(string fortran, string expected)
    {
        // Arrange
        var src = $"program p\nimplicit none\ncall {fortran}()\ncontains\nsubroutine {fortran}()\nend subroutine {fortran}\nend program p";

        // Act
        var (model, map) = Build(src);

        // Assert
        map.Get(model.Units[0].Internal.Single()).ShouldBe(expected);
    }

    /// <summary>
    /// program p
    ///   integer :: x
    /// contains
    ///   subroutine delete()
    ///     integer :: delete_
    ///   end subroutine
    /// end program
    /// </summary>
    [Fact]
    public void Build_ProcedureSuffixUsedByVariableAnywhere_PicksNextFreeName()
    {
        // Arrange: delete_ is a variable in the procedure itself, and the function is visible in the whole file
        const string src = """
            program p
            implicit none
            integer :: x
            x = 1
            call delete()
            contains
            subroutine delete()
            integer :: delete_
            delete_ = 2
            end subroutine delete
            end program p
            """;

        // Act
        var (model, map) = Build(src);

        // Assert
        var procedure = model.Units[0].Internal.Single();
        map.Get(procedure).ShouldBe("delete_2");
        map.Get(procedure.Lookup("delete_")!).ShouldBe("delete_");
    }

    /// <summary>
    /// function new(k)   ! no RESULT: the result is called new
    ///   integer :: new
    /// </summary>
    [Fact]
    public void Build_FunctionWithoutResultClause_ResultFollowsFunctionName()
    {
        // Arrange
        const string src = """
            program p
            implicit none
            print *, new(1)
            contains
            function new(k)
            integer, intent(in) :: k
            integer :: new
            new = k
            end function new
            end program p
            """;

        // Act
        var (model, map) = Build(src);

        // Assert
        var function = model.Units[0].Internal.Single();
        map.Get(function).ShouldBe("new_");
        map.Get(function.Result!).ShouldBe("new_");
    }

    /// <summary>
    /// function sq(x)   ! no RESULT
    ///   real :: x, sq
    /// </summary>
    [Fact]
    public void Replace_FunctionWithoutResultClause_ShouldRenameResultToo()
    {
        // Arrange
        var (model, map) = Build(FunctionWithoutResult);
        var function = model.Units[0].Internal.Single();

        // Act
        map.Replace(function, "square");

        // Assert
        map.Get(function).ShouldBe("square");
        map.Get(function.Result!).ShouldBe("square");
    }

    /// <summary>The same program as in <see cref="Replace_FunctionWithoutResultClause_ShouldRenameResultToo"/>.</summary>
    [Fact]
    public void Replace_Procedure_NewAndOldNameShouldBeTakenForVariables()
    {
        // Arrange
        var (model, map) = Build(FunctionWithoutResult);
        var y = model.Units[0].Lookup("y")!;

        // Act
        map.Replace(model.Units[0].Internal.Single(), "square");

        // Assert
        map.IsTaken(y, "square").ShouldBeTrue();
        map.IsTaken(y, "sq").ShouldBeTrue();
    }

    /// <summary>
    /// program p
    ///   integer :: total
    /// end program
    /// subroutine s()
    ///   integer :: k
    /// end subroutine
    /// </summary>
    [Theory]
    [InlineData("total", true)]        // a variable in another unit tree
    [InlineData("k", true)]            // a variable of the procedure itself
    [InlineData("p", false)]           // the program is main, so its name is not taken
    [InlineData("helper", false)]
    public void IsTaken_ProcedureName_ShouldCheckVariablesInWholeFile(string name, bool expected)
    {
        // Arrange
        const string src = """
            program p
            implicit none
            integer :: total
            total = 1
            call s()
            end program p
            subroutine s()
            implicit none
            integer :: k
            k = 2
            end subroutine s
            """;
        var (model, map) = Build(src);
        var procedure = model.Units.Single(u => u.Kind == UnitKind.Subroutine);

        // Act
        var taken = map.IsTaken(procedure, name);

        // Assert
        taken.ShouldBe(expected);
    }

    private const string FunctionWithoutResult = """
        program p
        implicit none
        real :: y
        y = sq(2.0)
        print *, y
        contains
        function sq(x)
        real :: x, sq
        sq = x * x
        end function sq
        end program p
        """;

    [Theory]
    [InlineData("int", true)]
    [InlineData("main", true)]
    [InlineData("rpow", true)]
    [InlineData("total", false)]
    public void IsReserved_KnownNames_ReturnsExpected(string name, bool expected) =>
        CppNameMap.IsReserved(name).ShouldBe(expected);

    // ---------------------------------------------------------------------
    // Names introduced by CodeGen (Generated, #75)
    // ---------------------------------------------------------------------

    private const string LoopProgram = "program p\nimplicit none\ninteger :: i, n\nn = 1\nend program p";

    [Fact]
    public void Generated_FreeName_ShouldReturnBaseName()
    {
        // Arrange
        var (model, map) = Build(LoopProgram);

        // Act
        var name = map.Generated(model.Units[0], new object(), "i_stop");

        // Assert
        name.ShouldBe("i_stop");
    }

    [Fact]
    public void Generated_SameBaseForDifferentOwners_ShouldNumberNextName()
    {
        // Arrange
        var (model, map) = Build(LoopProgram);
        var unit = model.Units[0];

        // Act
        var first = map.Generated(unit, new object(), "i_stop");
        var second = map.Generated(unit, new object(), "i_stop");
        var third = map.Generated(unit, new object(), "i_stop");

        // Assert
        (first, second, third).ShouldBe(("i_stop", "i_stop2", "i_stop3"));
    }

    [Fact]
    public void Generated_SameOwnerAndBase_ShouldReturnSameName()
    {
        // Arrange
        var (model, map) = Build(LoopProgram);
        var owner = new object();

        // Act
        var first = map.Generated(model.Units[0], owner, "i_stop");
        var again = map.Generated(model.Units[0], owner, "i_stop");

        // Assert
        again.ShouldBe(first);
    }

    [Theory]
    [InlineData("n", "n2")]            // a variable from Fortran
    [InlineData("int", "int2")]        // a C++ keyword
    [InlineData("s", "s2")]            // a procedure name in the file
    public void Generated_TakenBaseName_ShouldPickNextFreeName(string baseName, string expected)
    {
        // Arrange
        var (model, map) = Build(LoopProgram.Replace("end program p", "contains\nsubroutine s()\nend subroutine s\nend program p"));

        // Act
        var name = map.Generated(model.Units[0], new object(), baseName);

        // Assert
        name.ShouldBe(expected);
    }

    [Fact]
    public void Generated_Name_ShouldBeTakenForReplace()
    {
        // Arrange
        var (model, map) = Build(LoopProgram);
        var n = model.Units[0].Lookup("n")!;

        // Act
        map.Generated(model.Units[0], new object(), "i_stop");

        // Assert
        map.IsTaken(n, "i_stop").ShouldBeTrue();
    }

    [Fact]
    public void Generated_InInternalProcedure_ShouldShareScopeWithHost()
    {
        // Arrange
        var (model, map) = Build(
            "program p\nimplicit none\ninteger :: i\ni = 1\ncontains\nsubroutine s()\ninteger :: k\nk = 1\nend subroutine s\nend program p");
        var program = model.Units[0];
        var internalProcedure = program.Internal[0];

        // Act
        var inHost = map.Generated(program, new object(), "k_stop");
        var inInternal = map.Generated(internalProcedure, new object(), "k_stop");

        // Assert
        (inHost, inInternal).ShouldBe(("k_stop", "k_stop2"));
    }

    /// <summary>Two nodes with the same content (equal records) are two owners, as in the <c>SemanticModel</c> (contract #3).</summary>
    [Fact]
    public void Generated_EqualRecordOwners_ShouldGetDifferentNames()
    {
        // Arrange
        var (model, map) = Build(LoopProgram);
        var span = new SourceSpan("test.f90", 2, 1, 2, 1);
        var first = new IntLiteral(1, "1", span);
        var second = new IntLiteral(1, "1", span);

        // Act
        var a = map.Generated(model.Units[0], first, "i_stop");
        var b = map.Generated(model.Units[0], second, "i_stop");

        // Assert
        first.ShouldBe(second);
        (a, b).ShouldBe(("i_stop", "i_stop2"));
    }
}
