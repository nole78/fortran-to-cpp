using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Generation;

/// <summary>
/// Tests for CodeGenerator: when CodeGen runs (contract #8), the output skeleton
/// (#include, using, main with local variables; decision from 2026-12-01 and More readable generated code #1)
/// and procedures (issue #17, in <c>CodeGeneratorTests.Procedures.cs</c>).
/// The content of declarations and statements is tested by DeclEmitterTests and StmtEmitterTests.
/// </summary>
public partial class CodeGeneratorTests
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
        var model = _builder.Build();
        var generator = new CodeGenerator(_diagnostics, model, compilationUnit, CppNameMap.Build(model));
        return generator.Generate();
    }

    // ---------------------------------------------------------------------
    // When CodeGen runs (contract #8)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <code>
    /// program p
    /// end program p
    /// </code>
    /// with an error or an unsupported construct reported by an earlier phase. CodeGen does not run,
    /// and <c>Generate</c> returns <c>null</c>, not an empty string (decision from 2026-12-02, item 3).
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
    /// with an error from an earlier phase. The subroutine is deliberately not in the model, so walking the units would throw.
    /// </summary>
    [Fact]
    public void Generate_BagHasError_ShouldNotVisitUnits()
    {
        // Arrange
        var program = Program();
        var sub = Sub("s", 3);
        _builder.DeclareUnit(program);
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
    /// with a warning or information from an earlier phase (e.g. F2C2003 for an implicit type).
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
    // Output skeleton (contract #12, decisions from 2026-12-01)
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
    /// A program without variables: no namespace block and no declarations, straight to int main().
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
    /// Program variables are local in main(), without an anonymous namespace
    /// (decisions, More readable generated code #1). What is in the declaration is checked by DeclEmitterTests.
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
    /// Declarations are at the start of main, separated from the statements by a blank line.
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
    ///   ! i is used without a declaration, so it gets the implicit type INTEGER
    /// end program p
    /// </code>
    /// An implicitly typed variable has no TypeDecl in the AST, yet it must be declared
    /// in main, because declarations are made from UnitSymbol.Variables (contract #5).
    /// </summary>
    [Fact]
    public void Generate_ProgramWithOnlyImplicitVariable_ShouldDeclareItInsideMain()
    {
        // Arrange: Decls is empty, and it exists only in the model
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
    // Samples from acceptance criterion #14 (snapshot)
    // ---------------------------------------------------------------------

    private string? Generate(SampleAst sample) =>
        new CodeGenerator(_diagnostics, sample.Model, sample.Unit, CppNameMap.Build(sample.Model)).Generate();

    /// <summary>
    /// <c>samples/free-form/01_hello.f90</c> (AST in <see cref="Phase1Samples.Hello"/>).
    /// A program without variables: no namespace block, one Print in main.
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
    /// <c>samples/free-form/02_aritmetika.f90</c> (AST in <see cref="Phase1Samples.Aritmetika"/>), translated
    /// twice with the same instance. Every <c>Generate</c> starts from an empty output, so the second call must not
    /// append code to the first (consecutive calls for several files).
    /// </summary>
    [Fact]
    public void Generate_CalledTwiceOnSameInstance_ShouldReturnSameCode()
    {
        // Arrange
        var sample = Phase1Samples.Aritmetika();
        var generator = new CodeGenerator(_diagnostics, sample.Model, sample.Unit, CppNameMap.Build(sample.Model));

        // Act
        var first = generator.Generate();
        var second = generator.Generate();

        // Assert
        first.ShouldNotBeNull();
        second.ShouldBe(first);
    }

    /// <summary>
    /// <c>samples/free-form/02_aritmetika.f90</c> (AST in <see cref="Phase1Samples.Aritmetika"/>).
    /// Integer <c>**</c> goes through <c>ipow</c> (runtime decisions #10), and the order from the tree is kept.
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
    /// <c>samples/free-form/07_tipovi.f90</c> (AST in <see cref="Phase1Samples.Tipovi"/>).
    /// All assignments have the same base type, so there is no static_cast; a string goes into FixedString without a cast.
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
    // Samples from the acceptance criterion of issue #15 (control flow)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <c>samples/free-form/03_if.f90</c> (AST in <see cref="Phase1Samples.If"/>).
    /// IF / ELSE IF / ELSE is one chain, and a one-line IF is a plain <c>if</c> with one branch.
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
    /// <c>samples/free-form/04_do.f90</c> (AST in <see cref="Phase1Samples.Do"/>).
    /// A negative step counts down, <c>CYCLE</c> is <c>continue</c>, and <c>EXIT</c> is <c>break</c>.
    /// </summary>
    [Fact]
    public Task Generate_Sample04Do_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Do();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("i >= 1");
        cpp.ShouldContain("if ((i % 2) == 0)");
        cpp.ShouldContain("continue;");
        cpp.ShouldContain("break;");
        return Verify(cpp);
    }

    /// <summary>
    /// <c>samples/free-form/05_do_while.f90</c> (AST u <see cref="Phase1Samples.DoWhile"/>).
    /// </summary>
    [Fact]
    public Task Generate_Sample05DoWhile_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.DoWhile();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("while (n != 1)");
        cpp.ShouldContain("if ((n % 2) == 0)");
        return Verify(cpp);
    }

    /// <summary>
    /// <c>samples/free-form/06_logika.f90</c> (AST in <see cref="Phase1Samples.Logika"/>).
    /// Logical expressions and comparisons bind weaker than <c>&lt;&lt;</c> in C++, so a PRINT item must not
    /// fall apart: <c>Print() &lt;&lt; p &amp;&amp; q</c> would be <c>(Print() &lt;&lt; p) &amp;&amp; q</c>.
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
    /// <c>samples/free-form/13_veliko_malo.f90</c> (AST in <see cref="Phase1Samples.VelikoMalo"/>).
    /// DO WHILE is <c>while</c>, and names are lowercase (contract #2).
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
    /// <c>samples/free-form/14_zbir/main.f90</c> (AST in <see cref="Phase1Samples.Zbir"/>).
    /// A DO loop whose upper bound is a variable read from input, with a READ in the body.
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
    // Sample from the acceptance criterion of issue #16 (arrays)
    // ---------------------------------------------------------------------

    /// <summary>
    /// <c>samples/free-form/08_nizovi.f90</c> (AST in <see cref="Phase1Samples.Nizovi"/>).
    /// A lower bound of 1 gives the short form, and <c>a(0:2)</c> gives <c>Bounds</c>; the whole array goes directly into Print.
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
