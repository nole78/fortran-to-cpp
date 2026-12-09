using System.Collections.Immutable;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Generation;

/// <summary>
/// Issue #17: struktura izlaza sa procedurama, potpisi, rezultat funkcije, host parametri i deklaracije u
/// telu procedure. Zamenjuje testove koji su za svaku proceduru tražili F2C4002.
/// </summary>
public partial class CodeGeneratorTests
{
    private static Subroutine Sub(string name, string[] parameters, params Stmt[] body) =>
        new(name, [.. parameters], [], [.. body], [], L(10));

    private static Function Func(string name, string[] parameters, string? resultName, params Stmt[] body) =>
        new(name, [.. parameters], null, resultName, [], [.. body], [], L(10));

    private static MainProgram ProgramWith(ImmutableArray<Stmt> body, params Procedure[] contains) =>
        new("p", [], body, [.. contains], L(1));

    private NameExpr Ref(VariableSymbol variable)
    {
        var name = new NameExpr(variable.Name, L(2));
        _builder.Bind(name, variable).SetType(name, variable.Type);
        return name;
    }

    private IntLiteral Int(long value)
    {
        var literal = new IntLiteral(value, value.ToString(), L(2));
        _builder.SetType(literal, FortranType.Integer);
        return literal;
    }

    private FortranType ArrayOfThree() => FortranType.Integer.WithDims(new ArrayDim(Int(1), Int(3)));

    /// <summary>
    /// <code>
    /// program p
    /// end program p
    /// subroutine s
    /// end subroutine s
    /// </code>
    /// Redosled: zaglavlje, prototipovi, definicije, main.
    /// </summary>
    [Fact]
    public void Generate_ExternalSubroutine_ShouldEmitPrototypeDefinitionThenMain()
    {
        // Arrange
        var program = Program();
        var sub = Sub("s", []);
        _builder.DeclareUnit(program);
        _builder.DeclareUnit(sub);

        // Act
        var cpp = Generate(program, sub);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldBe(Header + "void s();\n\nvoid s()\n{\n}\n\nint main()\n{\n}\n");
    }

    /// <summary>
    /// <code>
    /// subroutine a
    /// end subroutine a
    /// program p
    /// contains
    ///   subroutine b
    ///   end subroutine b
    /// end program p
    /// </code>
    /// Prototipovi svih procedura, eksternih i internih, idu pre prve definicije.
    /// </summary>
    [Fact]
    public void Generate_ExternalAndInternalProcedures_ShouldDeclareAllPrototypesFirst()
    {
        // Arrange
        var external = Sub("a", []);
        var inner = Sub("b", []);
        var program = ProgramWith([], inner);
        _builder.DeclareUnit(external);
        var unit = _builder.DeclareUnit(program);
        _builder.DeclareUnit(inner, host: unit);

        // Act
        var cpp = Generate(external, program);

        // Assert
        cpp.ShouldNotBeNull();
        cpp.ShouldStartWith(Header + "void a();\nvoid b();\n\nvoid a()\n{\n}\n\nvoid b()\n{\n}\n\nint main()");
    }

    public static TheoryData<string> DummyKinds => ["integer", "character(len=*)", "integer array"];

    private FortranType DummyType(string kind) => kind switch
    {
        "integer" => FortranType.Integer,
        "character(len=*)" => FortranType.Character(null),
        _ => ArrayOfThree(),
    };

    // Skalar i string idu po referenci, a niz kao pogled po vrednosti
    private static string CppParameterOf(string kind, bool isConst) => (kind, isConst) switch
    {
        ("integer", false) => "int&",
        ("integer", true) => "const int&",
        ("character(len=*)", false) => "FixedString&",
        ("character(len=*)", true) => "const FixedString&",
        (_, false) => "ArrayView<int, 1>",
        (_, true) => "ArrayView<const int, 1>",
    };

    private string? GenerateSubroutineWithDummy(string kind, Intent? intent)
    {
        var length = new CharLength(null, true, L(11));
        var spec = new TypeSpec(BaseType.Character, null, length, L(11));
        var declaration = new TypeDecl(spec, [], [new EntityDecl("x", [], null, null, L(11))], L(11));
        var sub = new Subroutine("s", ["x"], [declaration], [], [], L(10));
        var program = Program();
        _builder.DeclareUnit(program);
        var unit = _builder.DeclareUnit(sub);
        _builder.DeclareVariable(unit, "x", DummyType(kind), VariableKind.Dummy, intent);
        return Generate(program, sub);
    }

    /// <summary>
    /// <code>subroutine s(x)  ! intent(in): integer, character(len=*) ili niz</code>
    /// Niz je pogled na const elemente (odluka o dummy nizovima).
    /// </summary>
    [Theory]
    [MemberData(nameof(DummyKinds))]
    public void Generate_IntentInDummy_ShouldBeConstReference(string kind)
    {
        // Act
        var cpp = GenerateSubroutineWithDummy(kind, Intent.In);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain($"void s({CppParameterOf(kind, true)} x);");
        cpp.ShouldContain($"void s({CppParameterOf(kind, true)} x)\n{{");
    }

    /// <summary><code>subroutine s(x)  ! bez intent, intent(out) i intent(inout)</code></summary>
    [Theory]
    [InlineData("integer", null)]
    [InlineData("integer", Intent.Out)]
    [InlineData("integer", Intent.InOut)]
    [InlineData("character(len=*)", null)]
    [InlineData("integer array", Intent.InOut)]
    public void Generate_DummyThatMayChange_ShouldBeMutableReference(string kind, Intent? intent)
    {
        // Act
        var cpp = GenerateSubroutineWithDummy(kind, intent);

        // Assert
        cpp.ShouldNotBeNull();
        cpp.ShouldContain($"void s({CppParameterOf(kind, false)} x);");
        cpp.ShouldNotContain("const");
    }

    /// <summary>
    /// <code>
    /// subroutine s(x)
    ///   character(len=n) :: x      ! n je PARAMETER, pa model nema dužinu
    /// </code>
    /// Bez dužine bi parametar tiho dobio dužinu argumenta.
    /// </summary>
    [Fact]
    public void Generate_CharacterDummyWithUnknownLength_ShouldReportCodeGenUnsupported()
    {
        // Arrange
        var length = new CharLength(new NameExpr("n", L(11)), false, L(11));
        var spec = new TypeSpec(BaseType.Character, null, length, L(11));
        var declaration = new TypeDecl(spec, [], [new EntityDecl("x", [], null, null, L(11))], L(11));
        var sub = new Subroutine("s", ["x"], [declaration], [], [], L(10));
        _builder.DeclareUnit(Program());
        var unit = _builder.DeclareUnit(sub);
        _builder.DeclareVariable(unit, "x", FortranType.Character(null), VariableKind.Dummy);

        // Act
        var cpp = Generate(sub);

        // Assert
        cpp.ShouldBeNull();
        _diagnostics.ShouldHaveSingleItem().Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
    }

    /// <summary>
    /// <code>
    /// subroutine s(a, n)
    ///   integer, parameter :: low = 0
    ///   integer :: a(low:n)
    ///   integer :: n, i
    /// </code>
    /// Dummy niz dobija granice iz deklaracije, posle konstante koju koriste, a pre kasnijih deklaracija.
    /// </summary>
    [Fact]
    public void Generate_ArrayDummy_ShouldSetDeclaredBoundsInDeclarationOrder()
    {
        // Arrange
        var sub = Sub("s", ["a", "n"]);
        var unit = _builder.DeclareUnit(sub);
        var low = _builder.DeclareVariable(unit, "low", FortranType.Integer, VariableKind.NamedConstant,
            initializer: Int(0), constantValue: 0L);
        var upper = new NameExpr("n", L(12));
        _builder.DeclareVariable(unit, "a", FortranType.Integer.WithDims(new ArrayDim(Ref(low), upper)),
            VariableKind.Dummy);
        var n = _builder.DeclareVariable(unit, "n", FortranType.Integer, VariableKind.Dummy);
        _builder.DeclareVariable(unit, "i", FortranType.Integer);
        _builder.Bind(upper, n).SetType(upper, FortranType.Integer);

        // Act
        var cpp = Generate(sub);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("void s(ArrayView<int, 1> a, int& n)\n{\n"
                          + "\tconstexpr int low = 0;\n\ta.setBounds({Bounds(low, n)});\n\tint i = 0;\n}\n");
    }

    /// <summary>
    /// <code>
    /// integer function f()
    ///   f = 1
    /// end function f
    /// </code>
    /// Rezultat je lokalna promenljiva sa imenom funkcije, inicijalizovana na nulu i vraćena na kraju.
    /// </summary>
    [Theory]
    [InlineData(null, "f")]
    [InlineData("r", "r")]
    public void Generate_Function_ShouldDeclareAndReturnResult(string? resultName, string variable)
    {
        // Arrange
        var target = new NameExpr(variable, L(11));
        var function = Func("f", [], resultName, new Assignment(target, Int(1), L(11)));
        var unit = _builder.DeclareUnit(function);
        var result = _builder.DeclareVariable(unit, variable, FortranType.Integer, VariableKind.FunctionResult);
        _builder.Bind(target, result).SetType(target, FortranType.Integer);

        // Act
        var cpp = Generate(function);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain($"int f()\n{{\n\tint {variable} = 0;\n\n\t{variable} = 1;\n\treturn {variable};\n}}\n");
    }

    /// <summary>
    /// <code>
    /// function f() result(r)
    ///   return
    /// end function f
    /// </code>
    /// RETURN na kraju tela već vraća rezultat, pa se <c>return</c> ne ponavlja.
    /// </summary>
    [Fact]
    public void Generate_FunctionEndingWithReturn_ShouldReturnOnce()
    {
        // Arrange
        var function = Func("f", [], "r", new ReturnStmt(L(11)));
        var unit = _builder.DeclareUnit(function);
        _builder.DeclareVariable(unit, "r", FortranType.Integer, VariableKind.FunctionResult);

        // Act
        var cpp = Generate(function);

        // Assert
        cpp.ShouldNotBeNull();
        cpp.Split("return r;").Length.ShouldBe(2);
    }

    /// <summary><code>function f()  ! rezultat je niz</code></summary>
    [Fact]
    public void Generate_ArrayValuedFunction_ShouldReportCodeGenUnsupported()
    {
        // Arrange
        var function = Func("f", [], null);
        var unit = _builder.DeclareUnit(function);
        _builder.DeclareVariable(unit, "f", ArrayOfThree(), VariableKind.FunctionResult);

        // Act
        var cpp = Generate(function);

        // Assert
        cpp.ShouldBeNull();
        _diagnostics.ShouldHaveSingleItem().Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
    }

    /// <summary>
    /// <code>
    /// program p
    ///   integer :: n
    /// contains
    ///   subroutine s(x)
    ///     integer :: x
    ///     x = n
    ///   end subroutine s
    /// end program p
    /// </code>
    /// Host promenljiva je parametar po referenci posle Fortran parametara, a ostaje deklarisana u main-u.
    /// </summary>
    [Fact]
    public void Generate_InternalProcedureUsingHostVariable_ShouldTakeItAfterOwnParameters()
    {
        // Arrange
        var x = new NameExpr("x", L(11));
        var n = new NameExpr("n", L(11));
        var inner = Sub("s", ["x"], new Assignment(x, n, L(11)));
        var program = ProgramWith([], inner);
        var unit = _builder.DeclareUnit(program);
        var hostN = _builder.DeclareVariable(unit, "n", FortranType.Integer);
        var procedure = _builder.DeclareUnit(inner, host: unit);
        var dummy = _builder.DeclareVariable(procedure, "x", FortranType.Integer, VariableKind.Dummy);
        _builder.Bind(x, dummy).SetType(x, FortranType.Integer).Bind(n, hostN).SetType(n, FortranType.Integer);

        // Act
        var cpp = Generate(program);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("void s(int& x, int& n);");
        cpp.ShouldContain("int main()\n{\n\tint n = 0;\n");
    }

    /// <summary>
    /// <code>
    /// subroutine s
    ///   integer :: count = 0     ! SAVE
    ///   integer :: t
    /// </code>
    /// </summary>
    [Fact]
    public void Generate_ProcedureWithSavedLocal_ShouldDeclareItStatic()
    {
        // Arrange
        var sub = Sub("s", []);
        var unit = _builder.DeclareUnit(sub);
        _builder.DeclareVariable(unit, "count", FortranType.Integer, initializer: Int(0));
        _builder.DeclareVariable(unit, "t", FortranType.Integer);

        // Act
        var cpp = Generate(sub);

        // Assert
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("\tstatic int count = 0;\n\tint t = 0;\n");
    }

    /// <summary>
    /// <code>
    /// program p
    ///   integer :: square          ! tip eksterne funkcije
    ///   print *, square(2)
    /// end program p
    /// </code>
    /// Lokalna promenljiva <c>square</c> bi u C++-u zaklonila funkciju, pa se ne deklariše.
    /// </summary>
    [Fact]
    public void Generate_TypeDeclarationOfExternalFunction_ShouldNotDeclareVariable()
    {
        // Arrange
        var function = Func("square", ["x"], "r");
        var call = new NameOrCall("square", [Int(2)], L(3));
        var program = ProgramWith([new PrintStmt([call], L(3))]);
        var unit = _builder.DeclareUnit(program);
        _builder.DeclareVariable(unit, "square", FortranType.Integer);
        var callee = _builder.DeclareUnit(function);
        _builder.DeclareVariable(callee, "x", FortranType.Integer, VariableKind.Dummy, Intent.In);
        _builder.DeclareVariable(callee, "r", FortranType.Integer, VariableKind.FunctionResult);
        _builder.Bind(call, callee).SetKind(call, NameOrCallKind.FunctionCall).SetType(call, FortranType.Integer);

        // Act
        var cpp = Generate(program, function);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("int main()\n{\n\tPrint() << square(2);\n}\n");
    }

    /// <summary>
    /// <code>
    /// program p
    /// contains
    ///   subroutine s
    ///   end subroutine s
    /// end program p
    /// subroutine s
    /// end subroutine s
    /// </code>
    /// Obe bi u C++-u bile ista funkcija.
    /// </summary>
    [Fact]
    public void Generate_InternalAndExternalWithSameName_ShouldReportCodeGenUnsupported()
    {
        // Arrange
        var inner = Sub("s", []);
        var external = Sub("s", []);
        var program = ProgramWith([], inner);
        var unit = _builder.DeclareUnit(program);
        _builder.DeclareUnit(inner, host: unit);
        _builder.DeclareUnit(external);

        // Act
        var cpp = Generate(program, external);

        // Assert
        cpp.ShouldBeNull();
        _diagnostics.ShouldHaveSingleItem().Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
    }

    // ---------------------------------------------------------------------
    // Uzorci iz kriterijuma prihvatanja issue-a #17 (snapshot)
    // ---------------------------------------------------------------------

    /// <summary><c>samples/free-form/09_potprogram.f90</c> (<see cref="Phase1Samples.Potprogram"/>).</summary>
    [Fact]
    public Task Generate_Sample09Potprogram_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Potprogram();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("void zameni(int& x, int& y);");
        cpp.ShouldContain("zameni(a, b);");
        cpp.ShouldContain("pozdrav();");
        return Verify(cpp);
    }

    /// <summary><c>samples/free-form/10_funkcija.f90</c> (<see cref="Phase1Samples.Funkcija"/>).</summary>
    [Fact]
    public Task Generate_Sample10Funkcija_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Funkcija();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("int fakt(const int& n);");
        cpp.ShouldContain("double kvadrat(const double& x);");
        cpp.ShouldContain("return fakt;");
        cpp.Split("return r;").Length.ShouldBe(2);
        return Verify(cpp);
    }

    /// <summary><c>samples/free-form/11_stop.f90</c> (<see cref="Phase1Samples.Stop"/>).</summary>
    [Fact]
    public Task Generate_Sample11Stop_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Stop();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("stop(2);");
        cpp.ShouldNotContain("f2c::stop");
        return Verify(cpp);
    }

    /// <summary><c>samples/free-form/12_nastavak_i_komentari.f90</c> (<see cref="Phase1Samples.Nastavak"/>).</summary>
    [Fact]
    public Task Generate_Sample12NastavakIKomentari_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Nastavak();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("Print() << \"zbir =\" << c << \"gotovo\";");
        return Verify(cpp);
    }

    /// <summary>
    /// <c>samples/free-form/16_rekurzija.f90</c> (<see cref="Phase1Samples.Rekurzija"/>).
    /// Rekurzivna funkcija dobija host promenljivu <c>pozivi</c> kao parametar i prosleđuje je sama sebi.
    /// </summary>
    [Fact]
    public Task Generate_Sample16Rekurzija_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Rekurzija();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("int faktorijel(const int& n, int& pozivi);");
        cpp.ShouldContain("void odbrojavanje(const int& n);");
        cpp.ShouldContain("faktorijel(n - 1, pozivi)");
        cpp.ShouldContain("return;");
        return Verify(cpp);
    }
}
