using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen;

// Standardna zaglavlja koja traže intrinsici (#50, odluka „Intrinsici u CodeGen-u”).
public partial class CodeGeneratorTests
{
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
        var generator = new CodeGenerator(_diagnostics, _builder.Build(),
            new CompilationUnit("test.f90", [sub], L(1)));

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
