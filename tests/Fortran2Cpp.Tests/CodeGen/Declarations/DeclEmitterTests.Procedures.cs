using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Declarations;

/// <summary>Issue #17: declarations in a procedure body.</summary>
public partial class DeclEmitterTests
{
    private UnitSymbol Procedure() => _builder.DeclareUnit(new Subroutine("s", [], [], [], [], L(1)));

    public static TheoryData<BaseType, string> SavedDeclarations => new()
    {
        { BaseType.Integer, "static int x = 1;\n" },
        { BaseType.Character, "static FixedString x(5, \"a\");\n" },
    };

    /// <summary><code>integer :: x = 1</code> in a procedure has SAVE.</summary>
    [Theory]
    [MemberData(nameof(SavedDeclarations))]
    public void Emit_InitializedLocalInProcedure_ShouldBeStatic(BaseType type, string expected)
    {
        // Arrange
        var initializer = type == BaseType.Integer ? Int(1) : Str("a");
        TypeLiteral(initializer);
        var symbol = _builder.DeclareVariable(Procedure(), "x", TypeOf(type), initializer: initializer);

        // Act
        CreateEmitter().Emit(symbol);

        // Assert
        _writer.GetCode().ShouldBe(expected);
    }

    /// <summary>
    /// <code>integer, parameter :: m = n</code>, where <c>n</c> is a program constant. In an internal procedure
    /// <c>n</c> is a parameter, so <c>m</c> cannot be <c>constexpr</c>.
    /// </summary>
    [Fact]
    public void Emit_ConstantUsingHostConstant_ShouldBeConst()
    {
        // Arrange
        var host = _builder.DeclareVariable(_program, "n", FortranType.Integer, VariableKind.NamedConstant,
            initializer: Int(2), constantValue: 2L);
        var initializer = new NameExpr("n", L(2));
        _builder.Bind(initializer, host).SetType(initializer, FortranType.Integer);
        var symbol = _builder.DeclareVariable(Procedure(), "m", FortranType.Integer, VariableKind.NamedConstant,
            initializer: initializer, constantValue: 2L);

        // Act
        CreateEmitter().Emit(symbol);

        // Assert
        _writer.GetCode().ShouldBe("const int m = n;\n");
    }
}
