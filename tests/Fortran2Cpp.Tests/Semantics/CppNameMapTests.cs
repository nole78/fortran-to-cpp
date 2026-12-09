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
        // Arrange: "int" mora da postane nešto što nije "int_", jer to ime već postoji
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
        // Arrange: interna procedura ima svoje "int_", host ima "int"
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
        const string src = "program p\ninteger :: int\nint = 1\nk = 2\nend program p";   // k je implicitno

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

    [Theory]
    [InlineData("int", true)]
    [InlineData("main", true)]
    [InlineData("rpow", true)]
    [InlineData("total", false)]
    public void IsReserved_KnownNames_ReturnsExpected(string name, bool expected) =>
        CppNameMap.IsReserved(name).ShouldBe(expected);
}
