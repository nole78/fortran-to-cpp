using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Generation;

/// <summary>
/// „Čitljiviji generisani kod” #1: interna procedura dobija host promenljive koje koristi, i one koje
/// koriste procedure koje poziva, redom kao u <c>UnitSymbol.Variables</c> programa.
/// </summary>
public class HostVariableAnalyzerTests
{
    private readonly SemanticModelBuilder _builder = new();
    private readonly UnitSymbol _program;
    private readonly VariableSymbol _a;
    private readonly VariableSymbol _b;
    private readonly VariableSymbol _unused;

    public HostVariableAnalyzerTests()
    {
        _program = _builder.DeclareUnit(new MainProgram("p", [], [], [], L(1)));
        _a = _builder.DeclareVariable(_program, "a", FortranType.Integer);
        _b = _builder.DeclareVariable(_program, "b", FortranType.Integer);
        _unused = _builder.DeclareVariable(_program, "unused", FortranType.Integer);
    }

    private static SourceSpan L(int line) => new("test.f90", line, 1, line, 1);

    private NameExpr Ref(VariableSymbol variable)
    {
        var name = new NameExpr(variable.Name, L(2));
        _builder.Bind(name, variable).SetType(name, variable.Type);
        return name;
    }

    private static CallStmt Call(string name) => new(name, [], L(2));

    private UnitSymbol Internal(string name, params Stmt[] body) =>
        _builder.DeclareUnit(new Subroutine(name, [], [], [.. body], [], L(2)), _program);

    private HostVariableAnalyzer Analyze() => new(_builder.Build(), _program);

    /// <summary><code>print *, b  /  a = b</code> u internoj proceduri: redosled je po deklaraciji u programu.</summary>
    [Fact]
    public void Of_ProcedureUsingHostVariables_ShouldReturnThemInDeclarationOrder()
    {
        // Arrange
        var procedure = Internal("s", new PrintStmt([Ref(_b)], L(3)), new Assignment(Ref(_a), Ref(_b), L(4)));

        // Act
        var hosts = Analyze().Of(procedure);

        // Assert
        hosts.ShouldBe([_a, _b]);
    }

    /// <summary><c>outer</c> zove <c>middle</c>, a on <c>inner</c>, koji koristi <c>a</c>.</summary>
    [Fact]
    public void Of_ProcedureCallingProcedures_ShouldIncludeTheirHostVariablesTransitively()
    {
        // Arrange
        var toMiddle = Call("middle");
        var toInner = Call("inner");
        var outer = Internal("outer", toMiddle);
        var middle = Internal("middle", toInner);
        var inner = Internal("inner", new PrintStmt([Ref(_a)], L(3)));
        _builder.Bind(toMiddle, middle).Bind(toInner, inner);

        // Act
        var hosts = Analyze().Of(outer);

        // Assert
        hosts.ShouldBe([_a]);
    }

    /// <summary><c>ping</c> i <c>pong</c> zovu jedan drugog; analiza se završava i oba dobijaju oba.</summary>
    [Fact]
    public void Of_CyclicCalls_ShouldTerminateWithUnion()
    {
        // Arrange
        var toPong = Call("pong");
        var toPing = Call("ping");
        var ping = Internal("ping", new PrintStmt([Ref(_a)], L(3)), toPong);
        var pong = Internal("pong", new PrintStmt([Ref(_b)], L(5)), toPing);
        _builder.Bind(toPong, pong).Bind(toPing, ping);

        // Act
        var analyzer = Analyze();

        // Assert
        analyzer.Of(ping).ShouldBe([_a, _b]);
        analyzer.Of(pong).ShouldBe([_a, _b]);
    }

    /// <summary><code>do a = 1, 2</code>: promenljiva petlje je vezana za sam DO čvor.</summary>
    [Fact]
    public void Of_HostVariableAsLoopVariable_ShouldIncludeIt()
    {
        // Arrange
        var loop = new DoLoop(null, "a", new IntLiteral(1, "1", L(3)), new IntLiteral(2, "2", L(3)), null, [], L(3));
        _builder.Bind(loop, _a);
        var procedure = Internal("s", loop);

        // Act
        var hosts = Analyze().Of(procedure);

        // Assert
        hosts.ShouldBe([_a]);
    }

    /// <summary><code>integer :: tmp(b)</code>: granica lokalnog niza koristi host promenljivu.</summary>
    [Fact]
    public void Of_HostVariableInLocalArrayBound_ShouldIncludeIt()
    {
        // Arrange
        var procedure = Internal("s");
        var bound = Ref(_b);
        _builder.DeclareVariable(procedure, "tmp",
            FortranType.Integer.WithDims(new ArrayDim(new IntLiteral(1, "1", L(3)), bound)));

        // Act
        var hosts = Analyze().Of(procedure);

        // Assert
        hosts.ShouldBe([_b]);
    }

    /// <summary>
    /// <c>middle</c> ima svoju <c>a</c>, a host <c>a</c> samo prosleđuje, pa joj treba drugo ime.
    /// </summary>
    [Fact]
    public void NameIn_UnitWithOwnVariableOfSameName_ShouldRenameHostVariable()
    {
        // Arrange
        var middle = Internal("middle");
        _builder.DeclareVariable(middle, "a", FortranType.Integer);

        // Act
        var analyzer = Analyze();

        // Assert
        analyzer.NameIn(middle, _a).ShouldBe("a_host");
        analyzer.NameIn(middle, _b).ShouldBe("b");
        analyzer.NameIn(_program, _a).ShouldBe("a");
    }

    /// <summary>
    /// <c>middle</c> ima svoje <c>a</c> i <c>a_host</c>, pa alias host <c>a</c> uzima sledeće slobodno ime iz
    /// <see cref="CppNameMap"/> (#75).
    /// </summary>
    [Fact]
    public void NameIn_AliasNameAlreadyDeclared_ShouldPickNextFreeName()
    {
        // Arrange
        var middle = Internal("middle");
        _builder.DeclareVariable(middle, "a", FortranType.Integer);
        _builder.DeclareVariable(middle, "a_host", FortranType.Integer);

        // Act
        var name = Analyze().NameIn(middle, _a);

        // Assert
        name.ShouldBe("a_host2");
    }

    /// <summary>Host promenljiva čije je ime C++ ključna reč (<c>new</c>) ide pod imenom iz mape.</summary>
    [Fact]
    public void NameIn_HostVariableIsCppKeyword_ShouldUseNameFromMap()
    {
        // Arrange
        var keyword = _builder.DeclareVariable(_program, "new", FortranType.Integer);
        var procedure = Internal("s", new PrintStmt([Ref(keyword)], L(3)));

        // Act
        var name = Analyze().NameIn(procedure, keyword);

        // Assert
        name.ShouldBe("new_");
    }

    /// <summary>Isti alias u potpisu i na mestu poziva: <c>NameIn</c> za isti par uvek daje isto ime.</summary>
    [Fact]
    public void NameIn_CalledTwice_ShouldReturnSameAlias()
    {
        // Arrange
        var middle = Internal("middle");
        _builder.DeclareVariable(middle, "a", FortranType.Integer);
        var analyzer = Analyze();

        // Act
        var first = analyzer.NameIn(middle, _a);
        var second = analyzer.NameIn(middle, _a);

        // Assert
        second.ShouldBe(first);
    }
}
