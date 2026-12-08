using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen;

/// <summary>
/// Testovi za CodeGenerator: kada se CodeGen pokreće (ugovor #8), kostur izlaza
/// (#include, using, main sa lokalnim promenljivama; odluka od 2026-12-01 i Čitljiviji generisani kod #1)
/// i prijava jedinica koje CodeGen još ne podržava (F2C4002, odluka od 2026-12-02).
/// Sadržaj deklaracija i naredbi testiraju DeclEmitterTests i StmtEmitterTests.
/// </summary>
public class CodeGeneratorTests
{
    private readonly DiagnosticBag _diagnostics = new();
    private readonly SemanticModelBuilder _builder = new();

    private const string Header = "#include \"f2c/runtime.hpp\"\n\nusing namespace f2c;\n\n";

    private static SourceSpan L(int line) => new("test.f90", line, 1, line, 1);

    private static MainProgram Program(string name = "p", int line = 1) =>
        new(name, [], [], [], L(line));

    private static Subroutine Sub(string name, int line) =>
        new(name, [], [], [], [], L(line));

    private static Function Func(string name, int line) =>
        new(name, [], null, null, [], [], [], L(line));

    private string? Generate(params ProgramUnit[] units)
    {
        var compilationUnit = new CompilationUnit("test.f90", [.. units], L(1));
        var generator = new CodeGenerator(_diagnostics, _builder.Build(), compilationUnit);
        return generator.Generate();
    }

    // ---------------------------------------------------------------------
    // Kada se CodeGen pokreće (ugovor #8)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// program p
    /// end program p
    /// </code>
    /// uz grešku ili nepodržan konstrukt koji je prijavila ranija faza. CodeGen se ne pokreće,
    /// a <c>Generate</c> vraća <c>null</c>, ne prazan string (odluka od 2026-12-02, tačka 3).
    /// </summary>
    [Theory]
    [InlineData(Severity.Error)]
    [InlineData(Severity.Unsupported)]
    public void Generate_BagBlocksGeneration_ShouldReturnNull(Severity severity)
    {
        // Arrange
        var program = Program();
        _builder.DeclareUnit(program);
        _diagnostics.Add(new Diagnostic(severity, DiagnosticCodes.SyntaxError, "ranija faza", L(1)));

        // Act
        var cpp = Generate(program);

        // Assert
        cpp.ShouldBeNull();
    }

    /// <summary>
    /// <code>
    /// program p
    /// end program p
    /// subroutine s
    /// end subroutine s
    /// </code>
    /// uz grešku iz ranije faze. Subroutine bi u CodeGen-u dala F2C4002, pa nova
    /// dijagnostika znači da je CodeGen ipak obišao jedinice.
    /// </summary>
    [Fact]
    public void Generate_BagHasError_ShouldNotVisitUnits()
    {
        // Arrange
        var program = Program();
        var sub = Sub("s", 3);
        _builder.DeclareUnit(program);
        _builder.DeclareUnit(sub);
        _diagnostics.Error(DiagnosticCodes.SyntaxError, "ranija faza", L(1));

        // Act
        Generate(program, sub);

        // Assert
        _diagnostics.Count.ShouldBe(1);
    }

    /// <summary>
    /// <code>
    /// program p
    /// end program p
    /// </code>
    /// uz upozorenje ili informaciju iz ranije faze (npr. F2C2003 za implicitni tip).
    /// </summary>
    [Theory]
    [InlineData(Severity.Warning)]
    [InlineData(Severity.Info)]
    public void Generate_BagHasOnlyWarningOrInfo_ShouldGenerateCode(Severity severity)
    {
        // Arrange
        var program = Program();
        _builder.DeclareUnit(program);
        _diagnostics.Add(new Diagnostic(severity, DiagnosticCodes.ImplicitlyTyped, "ranija faza", L(1)));

        // Act
        var cpp = Generate(program);

        // Assert
        cpp.ShouldNotBeNull();
        cpp.ShouldNotBeEmpty();
    }

    // ---------------------------------------------------------------------
    // Kostur izlaza (ugovor #12, odluke od 2026-12-01)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// program p
    /// end program p
    /// </code>
    /// </summary>
    [Fact]
    public void Generate_EmptyProgram_ShouldEmitIncludeUsingAndEmptyMain()
    {
        // Arrange
        var program = Program();
        _builder.DeclareUnit(program);

        // Act
        var cpp = Generate(program);

        // Assert
        cpp.ShouldBe(Header + "int main()\n{\n}\n");
    }

    /// <summary>
    /// <code>
    /// program p
    /// end program p
    /// </code>
    /// Program bez promenljivih: nema namespace bloka ni deklaracija, odmah int main().
    /// </summary>
    [Fact]
    public void Generate_ProgramWithoutVariables_ShouldNotEmitNamespace()
    {
        // Arrange
        var program = Program();
        _builder.DeclareUnit(program);

        // Act
        var cpp = Generate(program);

        // Assert
        cpp.ShouldNotBeNull();
        cpp.ShouldNotContain("namespace\n");
    }

    /// <summary>
    /// <code>
    /// program p
    ///   integer :: i
    /// end program p
    /// </code>
    /// Promenljive programa su lokalne u main(), bez anonimnog namespace-a
    /// (odluke, Čitljiviji generisani kod #1). Šta je u deklaraciji proverava DeclEmitterTests.
    /// </summary>
    [Fact]
    public void Generate_ProgramWithVariable_ShouldDeclareItInsideMainWithoutNamespace()
    {
        // Arrange
        var program = Program();
        var unit = _builder.DeclareUnit(program);
        _builder.DeclareVariable(unit, "i", FortranType.Integer, declaredAt: L(2));

        // Act
        var cpp = Generate(program);

        // Assert
        cpp.ShouldNotBeNull();
        cpp.ShouldStartWith(Header + "int main()\n{\n\tint i = 0;\n");
        cpp.ShouldNotContain("namespace\n");
    }

    /// <summary>
    /// <code>
    /// program p
    ///   integer :: i
    ///   i = 1
    /// end program p
    /// </code>
    /// Deklaracije su na početku main-a, a od naredbi ih deli prazan red.
    /// </summary>
    [Fact]
    public void Generate_ProgramWithVariableAndStatement_ShouldSeparateDeclarationsWithEmptyLine()
    {
        // Arrange
        var target = new NameExpr("i", L(3));
        var one = new IntLiteral(1, "1", L(3));
        var program = new MainProgram("p", [], [new Assignment(target, one, L(3))], [], L(1));
        var unit = _builder.DeclareUnit(program);
        var i = _builder.DeclareVariable(unit, "i", FortranType.Integer, declaredAt: L(2));
        _builder.Bind(target, i).SetType(target, FortranType.Integer).SetType(one, FortranType.Integer);

        // Act
        var cpp = Generate(program);

        // Assert
        cpp.ShouldBe(Header + "int main()\n{\n\tint i = 0;\n\n\ti = 1;\n}\n");
    }

    /// <summary>
    /// <code>
    /// program p
    ///   ! i se koristi bez deklaracije, pa dobija implicitni tip INTEGER
    /// end program p
    /// </code>
    /// Implicitno tipizovana promenljiva nema TypeDecl u AST-u, a ipak mora da bude deklarisana
    /// u main-u, jer se deklaracije prave iz UnitSymbol.Variables (ugovor #5).
    /// </summary>
    [Fact]
    public void Generate_ProgramWithOnlyImplicitVariable_ShouldDeclareItInsideMain()
    {
        // Arrange: Decls je prazan, i postoji samo u modelu
        var program = Program();
        var unit = _builder.DeclareUnit(program);
        _builder.DeclareVariable(unit, "i", FortranType.Integer, isImplicitlyTyped: true, declaredAt: L(2));

        // Act
        var cpp = Generate(program);

        // Assert
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("int main()\n{\n\tint i = 0;\n");
    }

    // ---------------------------------------------------------------------
    // Jedinice koje CodeGen još ne podržava (F2C4002)
    // ---------------------------------------------------------------------

    public static TheoryData<string> ProcedureKinds => ["subroutine", "function"];

    private static Procedure Procedure(string kind, int line) =>
        kind == "subroutine" ? Sub("s", line) : Func("f", line);

    /// <summary>
    /// <code>
    /// program p
    /// end program p
    /// subroutine s          ! ili: function f()
    /// end subroutine s
    /// </code>
    /// Eksterna procedura je ispravan Fortran koji CodeGen još ne prevodi (#17).
    /// </summary>
    [Theory]
    [MemberData(nameof(ProcedureKinds))]
    public void Generate_ExternalProcedure_ShouldReportCodeGenUnsupportedNode(string kind)
    {
        // Arrange
        var program = Program();
        var procedure = Procedure(kind, 3);
        _builder.DeclareUnit(program);
        _builder.DeclareUnit(procedure);

        // Act
        Generate(program, procedure);

        // Assert
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        diagnostic.Severity.ShouldBe(Severity.Unsupported);
        diagnostic.Span.ShouldBe(procedure.Span);
    }

    /// <summary>
    /// <code>
    /// program p
    /// end program p
    /// subroutine s          ! ili: function f()
    /// end subroutine s
    /// </code>
    /// Bez procedure C++ ne bi bio potpun prevod, pa <c>Generate</c> vraća <c>null</c>
    /// (odluka od 2026-12-02, tačka 3).
    /// </summary>
    [Theory]
    [MemberData(nameof(ProcedureKinds))]
    public void Generate_ExternalProcedure_ShouldReturnNull(string kind)
    {
        // Arrange
        var program = Program();
        var procedure = Procedure(kind, 3);
        _builder.DeclareUnit(program);
        _builder.DeclareUnit(procedure);

        // Act
        var cpp = Generate(program, procedure);

        // Assert
        cpp.ShouldBeNull();
    }

    /// <summary>
    /// <code>
    /// program p
    /// contains
    ///   subroutine s        ! ili: function f()
    ///   end subroutine s
    /// end program p
    /// </code>
    /// Interna procedura (CONTAINS u programu) je takođe ispravan Fortran koji CodeGen
    /// još ne prevodi (#17), pa ne sme tiho da nestane iz izlaza.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProcedureKinds))]
    public void Generate_ProgramWithInternalProcedure_ShouldReportCodeGenUnsupportedNode(string kind)
    {
        // Arrange
        var inner = Procedure(kind, 3);
        var program = new MainProgram("p", [], [], [inner], L(1));
        var unit = _builder.DeclareUnit(program);
        _builder.DeclareUnit(inner, host: unit);

        // Act
        var cpp = Generate(program);

        // Assert
        cpp.ShouldBeNull();
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        diagnostic.Severity.ShouldBe(Severity.Unsupported);
        diagnostic.Span.ShouldBe(inner.Span);
    }

    /// <summary>
    /// <code>
    /// program p
    /// contains
    ///   subroutine s
    ///   end subroutine s
    ///   function f()
    ///   end function f
    /// end program p
    /// </code>
    /// Jedan prolaz prijavljuje sve nepodržane čvorove (odluka od 2026-12-02, tačka 2).
    /// </summary>
    [Fact]
    public void Generate_ProgramWithSeveralInternalProcedures_ShouldReportEach()
    {
        // Arrange
        var sub = Sub("s", 3);
        var func = Func("f", 5);
        var program = new MainProgram("p", [], [], [sub, func], L(1));
        var unit = _builder.DeclareUnit(program);
        _builder.DeclareUnit(sub, host: unit);
        _builder.DeclareUnit(func, host: unit);

        // Act
        Generate(program);

        // Assert
        _diagnostics.Select(d => d.Span).ShouldBe([sub.Span, func.Span]);
    }

    /// <summary>
    /// <code>
    /// subroutine a
    /// end subroutine a
    /// program p
    /// end program p
    /// subroutine b
    /// end subroutine b
    /// </code>
    /// Prijavljuje se svaka nepodržana jedinica, ne samo prva.
    /// </summary>
    [Fact]
    public void Generate_SeveralExternalProcedures_ShouldReportEach()
    {
        // Arrange
        var first = Sub("a", 1);
        var program = Program(line: 3);
        var second = Sub("b", 5);
        _builder.DeclareUnit(first);
        _builder.DeclareUnit(program);
        _builder.DeclareUnit(second);

        // Act
        Generate(first, program, second);

        // Assert
        _diagnostics.Select(d => d.Span).ShouldBe([first.Span, second.Span]);
    }

    // ---------------------------------------------------------------------
    // Uzorci iz kriterijuma prihvatanja #14 (snapshot)
    // ---------------------------------------------------------------------

    private string? Generate(SampleAst sample) =>
        new CodeGenerator(_diagnostics, sample.Model, sample.Unit).Generate();

    /// <summary>
    /// <c>samples/free-form/01_hello.f90</c> (AST u <see cref="Phase1Samples.Hello"/>).
    /// Program bez promenljivih: bez namespace bloka, jedan Print u main-u.
    /// </summary>
    [Fact]
    public Task Generate_Sample01Hello_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Hello();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("Print() << \"Zdravo, svete\";");
        cpp.ShouldNotContain("namespace\n");
        return Verify(cpp);
    }

    /// <summary>
    /// <c>samples/free-form/02_aritmetika.f90</c> (AST u <see cref="Phase1Samples.Aritmetika"/>), preveden
    /// dvaput istom instancom. Svaki <c>Generate</c> počinje od praznog izlaza, pa drugi poziv ne sme da
    /// dopiše kod na prvi (uzastopni pozivi za više fajlova).
    /// </summary>
    [Fact]
    public void Generate_CalledTwiceOnSameInstance_ShouldReturnSameCode()
    {
        // Arrange
        var sample = Phase1Samples.Aritmetika();
        var generator = new CodeGenerator(_diagnostics, sample.Model, sample.Unit);

        // Act
        var first = generator.Generate();
        var second = generator.Generate();

        // Assert
        first.ShouldNotBeNull();
        second.ShouldBe(first);
    }

    /// <summary>
    /// <c>samples/free-form/02_aritmetika.f90</c> (AST u <see cref="Phase1Samples.Aritmetika"/>).
    /// Celobrojni <c>**</c> ide kroz <c>ipow</c> (odluke o runtime-u #10), a redosled iz stabla ostaje.
    /// </summary>
    [Fact]
    public Task Generate_Sample02Aritmetika_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Aritmetika();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("c = a / b;");
        cpp.ShouldContain("ipow(2, ipow(3, 2))");
        cpp.ShouldContain("-ipow(a, 2)");
        cpp.ShouldNotContain("rpow");
        return Verify(cpp);
    }

    /// <summary>
    /// <c>samples/free-form/07_tipovi.f90</c> (AST u <see cref="Phase1Samples.Tipovi"/>).
    /// Sve dodele su istog osnovnog tipa, pa nema static_cast-a; string ide u FixedString bez cast-a.
    /// </summary>
    [Fact]
    public Task Generate_Sample07Tipovi_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Tipovi();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("ime = \"Anja\";");
        cpp.ShouldContain("Print() << n << x << y;");
        cpp.ShouldNotContain("static_cast");
        return Verify(cpp);
    }

    /// <summary>
    /// <c>samples/free-form/15_pravougaonik/main.f90</c> (AST u <see cref="Phase1Samples.Pravougaonik"/>).
    /// </summary>
    [Fact]
    public Task Generate_Sample15Pravougaonik_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Pravougaonik();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("Read() >> a >> b;");
        return Verify(cpp);
    }

    // ---------------------------------------------------------------------
    // Uzorci iz kriterijuma prihvatanja issue-a #15 (kontrola toka)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <c>samples/free-form/03_if.f90</c> (AST u <see cref="Phase1Samples.If"/>).
    /// IF / ELSE IF / ELSE je jedan lanac, a jednolinijski IF je običan <c>if</c> sa jednom granom.
    /// </summary>
    [Fact]
    public Task Generate_Sample03If_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.If();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("if (x > 10)");
        cpp.ShouldContain("else if (x > 3)");
        cpp.ShouldContain("if (x != 5)");
        return Verify(cpp);
    }

    /// <summary>
    /// <c>samples/free-form/06_logika.f90</c> (AST u <see cref="Phase1Samples.Logika"/>).
    /// Logički izrazi i poređenja su u C++-u slabiji od <c>&lt;&lt;</c>, pa stavka PRINT-a ne sme da se
    /// raspadne: <c>Print() &lt;&lt; p &amp;&amp; q</c> bi bio <c>(Print() &lt;&lt; p) &amp;&amp; q</c>.
    /// </summary>
    [Fact]
    public Task Generate_Sample06Logika_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Logika();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("Print() << (p && q);");
        cpp.ShouldContain("(!p) && q");
        cpp.ShouldContain("<< (x >= 4) << (x <= 3) << (x == 4) << (x != 4);");
        return Verify(cpp);
    }

    /// <summary>
    /// <c>samples/free-form/13_veliko_malo.f90</c> (AST u <see cref="Phase1Samples.VelikoMalo"/>).
    /// DO WHILE je <c>while</c>, a imena su mala slova (ugovor #2).
    /// </summary>
    [Fact]
    public Task Generate_Sample13VelikoMalo_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.VelikoMalo();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("while (counter < 3)");
        cpp.ShouldContain("if (counter == 3)");
        return Verify(cpp);
    }

    /// <summary>
    /// <c>samples/free-form/14_zbir/main.f90</c> (AST u <see cref="Phase1Samples.Zbir"/>).
    /// DO petlja čija je gornja granica promenljiva pročitana sa ulaza, sa READ-om u telu.
    /// </summary>
    [Fact]
    public Task Generate_Sample14Zbir_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Zbir();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("Read() >> x;");
        cpp.ShouldContain("s = s + x;");
        return Verify(cpp);
    }

    // ---------------------------------------------------------------------
    // Uzorak iz kriterijuma prihvatanja issue-a #16 (nizovi)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <c>samples/free-form/08_nizovi.f90</c> (AST u <see cref="Phase1Samples.Nizovi"/>).
    /// Donja granica 1 daje kratak oblik, a <c>a(0:2)</c> <c>Bounds</c>; ceo niz ide direktno u Print.
    /// </summary>
    [Fact]
    public Task Generate_Sample08Nizovi_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Nizovi();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("Array<int, 1> v(5);");
        cpp.ShouldContain("Array<double, 1> a({Bounds(0, 2)});");
        cpp.ShouldContain("Array<double, 2> m(2, 3);");
        cpp.ShouldContain("v(i) = i * i;");
        cpp.ShouldContain("Print() << v;");
        cpp.ShouldContain("m(i, j) = static_cast<double>(i + (10 * j));");
        return Verify(cpp);
    }
}
