using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Generation;

// Standardna zaglavlja koja traže intrinsici (#50, odluka „Intrinsici u CodeGen-u”).
public partial class CodeGeneratorTests
{
    /// <summary>
    /// <c>samples/free-form/17_intrinsici.f90</c> (<see cref="Phase1Samples.Intrinsici"/>).
    /// <c>mod</c> je <c>%</c> u zagradama, celobrojni <c>sign</c> je runtime <c>intSign</c>, redukcije su metode niza,
    /// a zaglavlja su samo ona koja kod koristi.
    /// </summary>
    [Fact]
    public Task Generate_Sample17Intrinsici_ShouldMatchSnapshot()
    {
        // Arrange
        var sample = Phase1Samples.Intrinsici();

        // Act
        var cpp = Generate(sample);

        // Assert
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        cpp.ShouldContain("#include \"f2c/runtime.hpp\"\n#include <algorithm>\n#include <cmath>\n#include <cstdlib>\n");
        cpp.ShouldContain("10 * (i % 3)");
        cpp.ShouldContain("std::fmod(");
        cpp.ShouldContain("intSign(5, i)");
        cpp.ShouldContain("static_cast<int>(std::lround(y))");
        cpp.ShouldContain("k.sum()");
        cpp.ShouldContain("static_cast<int>(g.size(2))");
        // runtime mod više ne postoji; jedini "mod(" je u std::fmod
        cpp.Replace("std::fmod(", "").ShouldNotContain("mod(");
        return Verify(cpp);
    }

    // print *, <intrinsic>(a)
    private PrintStmt PrintIntrinsic(string name, BaseType type, UnitSymbol unit)
    {
        var variable = _builder.DeclareVariable(unit, "a", new FortranType(type, []));
        var a = new NameExpr("a", L(2));
        var call = new NameOrCall(name, [a], L(2));
        _builder.Bind(a, variable)
            .SetType(a, new FortranType(type, []))
            .SetType(call, new FortranType(type, []))
            .SetKind(call, NameOrCallKind.IntrinsicCall);
        return new PrintStmt([call], L(2));
    }

    /// <summary>
    /// <code>
    /// program p
    ///     real :: a
    ///     print *, sqrt(a)
    /// end program p
    /// </code>
    /// </summary>
    [Fact]
    public void Generate_ProgramWithMathIntrinsic_ShouldIncludeCmathAfterRuntime()
    {
        // Arrange
        var program = Program();
        var unit = _builder.DeclareUnit(program);
        var print = PrintIntrinsic("sqrt", BaseType.Real, unit);
        var withBody = program with { Body = [print] };
        _builder.Bind(withBody, unit);

        // Act
        var cpp = Generate(withBody);

        // Assert
        cpp.ShouldNotBeNull();
        cpp.ShouldStartWith("#include \"f2c/runtime.hpp\"\n#include <cmath>\n\nusing namespace f2c;\n\n");
    }

    /// <summary>
    /// <code>
    /// subroutine s()
    ///     integer :: a
    ///     print *, abs(a)
    /// end subroutine s
    /// </code>
    /// Zaglavlje koje traži procedura ide na vrh fajla, a sledeći <c>Generate</c> ga ne udvaja.
    /// </summary>
    [Fact]
    public void Generate_IntrinsicInProcedureTwice_ShouldIncludeHeaderOnce()
    {
        // Arrange
        var declared = Sub("s", 1);
        var unit = _builder.DeclareUnit(declared);
        var sub = declared with { Body = [PrintIntrinsic("abs", BaseType.Integer, unit)] };
        _builder.Bind(sub, unit);
        var model = _builder.Build();
        var generator = new CodeGenerator(_diagnostics, model,
            new CompilationUnit("test.f90", [sub], L(1)), CppNameMap.Build(model));

        // Act
        var first = generator.Generate();
        var second = generator.Generate();

        // Assert
        first.ShouldNotBeNull();
        first.ShouldStartWith("#include \"f2c/runtime.hpp\"\n#include <cstdlib>\n\n");
        second.ShouldBe(first);
    }

    /// <summary>
    /// <code>
    /// program p
    /// end program p
    /// </code>
    /// </summary>
    [Fact]
    public void Generate_ProgramWithoutIntrinsics_ShouldIncludeOnlyRuntime()
    {
        // Arrange
        var program = Program();
        _builder.DeclareUnit(program);

        // Act
        var cpp = Generate(program);

        // Assert
        cpp.ShouldNotBeNull();
        cpp.ShouldStartWith(Header);
    }
}
