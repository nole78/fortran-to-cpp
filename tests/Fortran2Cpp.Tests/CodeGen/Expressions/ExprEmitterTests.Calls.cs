using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Expressions;

/// <summary>
/// Issue #17: function calls and arguments. An argument that is not a variable must compile even when the
/// parameter is <c>T&amp;</c> (compilation is checked by <c>EndToEnd/ProcedureTests</c>).
/// </summary>
public partial class ExprEmitterTests
{
    private sealed class CallFixture
    {
        private readonly SemanticModelBuilder _builder = new();
        private readonly UnitSymbol _caller;
        private int _functions;

        public CallFixture() => _caller = _builder.DeclareUnit(new MainProgram("p", [], [], [], L(1)));

        public DiagnosticBag Diagnostics { get; } = new();

        public NameExpr Variable(string name, FortranType type, Intent? intent = null)
        {
            var symbol = _caller.Lookup(name) ?? _builder.DeclareVariable(_caller, name, type,
                intent is null ? VariableKind.Local : VariableKind.Dummy, intent);
            var expr = new NameExpr(name, L(2));
            _builder.Bind(expr, symbol).SetType(expr, type);
            return expr;
        }

        public Expr Typed(Expr expr, FortranType type)
        {
            _builder.SetType(expr, type);
            return expr;
        }

        public Expr Int(long value) => Typed(new IntLiteral(value, value.ToString(), L(2)), FortranType.Integer);

        public Expr Str(string value) =>
            Typed(new StringLiteral(value, L(2)), FortranType.Character(value.Length));

        public FortranType Vector(long lower, long upper) =>
            FortranType.Integer.WithDims(new ArrayDim(Int(lower), Int(upper)));

        /// <summary><c>f(x)</c> for a function with one parameter of the given type and INTENT.</summary>
        public NameOrCall Call(FortranType parameter, Intent? intent, Expr argument)
        {
            var name = "f" + ++_functions;
            var unit = _builder.DeclareUnit(new Function(name, ["x"], null, "r", [], [], [], L(1)));
            _builder.DeclareVariable(unit, "x", parameter, VariableKind.Dummy, intent);
            var call = new NameOrCall(name, [argument], L(2));
            _builder.Bind(call, unit).SetKind(call, NameOrCallKind.FunctionCall).SetType(call, FortranType.Integer);
            return call;
        }

        public string Emit(Expr expr) => new ExprEmitter(Diagnostics, _builder.Build()).Emit(expr);
    }

    /// <summary><code>f(n)</code></summary>
    [Theory]
    [InlineData(null)]
    [InlineData(Intent.In)]
    [InlineData(Intent.InOut)]
    public void EmitCall_VariableArgument_ShouldPassItDirectly(Intent? intent)
    {
        // Arrange
        var fixture = new CallFixture();
        var call = fixture.Call(FortranType.Integer, intent, fixture.Variable("n", FortranType.Integer));

        // Act
        var cpp = fixture.Emit(call);

        // Assert
        cpp.ShouldBe("f1(n)");
        fixture.Diagnostics.ShouldBeEmpty();
    }

    /// <summary><code>f(2)</code>, a parameter without INTENT: a literal cannot bind to <c>int&amp;</c>.</summary>
    [Fact]
    public void EmitCall_LiteralForMutableParameter_ShouldWrapInTemporary()
    {
        // Arrange
        var fixture = new CallFixture();
        var call = fixture.Call(FortranType.Integer, null, fixture.Int(2));

        // Act
        var cpp = fixture.Emit(call);

        // Assert
        cpp.ShouldBe("f1(Temporary(2))");
    }

    /// <summary><code>f(2)</code>, <c>intent(in)</c>: <c>const int&amp;</c> prima literal.</summary>
    [Fact]
    public void EmitCall_LiteralForIntentInParameter_ShouldPassItDirectly()
    {
        // Arrange
        var fixture = new CallFixture();
        var call = fixture.Call(FortranType.Integer, Intent.In, fixture.Int(2));

        // Act
        var cpp = fixture.Emit(call);

        // Assert
        cpp.ShouldBe("f1(2)");
    }

    /// <summary><code>f((n))</code>: parentheses mean a copy, so <c>n</c> must not change.</summary>
    [Fact]
    public void EmitCall_ParenthesizedVariable_ShouldPassCopy()
    {
        // Arrange
        var fixture = new CallFixture();
        var n = fixture.Variable("n", FortranType.Integer);
        var argument = fixture.Typed(new ParenExpr(n, L(2)), FortranType.Integer);

        // Act
        var cpp = fixture.Emit(fixture.Call(FortranType.Integer, null, argument));

        // Assert
        cpp.ShouldBe("f1(Temporary(n))");
    }

    /// <summary><code>f(2)</code> for an <c>intent(out)</c> parameter: gfortran does not compile it.</summary>
    [Theory]
    [InlineData(Intent.Out)]
    [InlineData(Intent.InOut)]
    public void EmitCall_LiteralForOutputParameter_ShouldReportCodeGenUnsupported(Intent intent)
    {
        // Arrange
        var fixture = new CallFixture();
        var call = fixture.Call(FortranType.Integer, intent, fixture.Int(2));

        // Act
        fixture.Emit(call);

        // Assert
        var diagnostic = fixture.Diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
        diagnostic.Severity.ShouldBe(Severity.Unsupported);
    }

    /// <summary><code>f(n)</code> where <c>n</c> is the caller's <c>intent(in)</c>, and the parameter has no INTENT.</summary>
    [Fact]
    public void EmitCall_IntentInArgumentForPlainParameter_ShouldKeepSameVariable()
    {
        // Arrange
        var fixture = new CallFixture();
        var n = fixture.Variable("n", FortranType.Integer, Intent.In);

        // Act
        var cpp = fixture.Emit(fixture.Call(FortranType.Integer, null, n));

        // Assert
        cpp.ShouldBe("f1(const_cast<int&>(n))");
    }

    /// <summary><code>f('ab')</code> for <c>character(len=*)</c> and <c>character(len=4)</c>.</summary>
    [Theory]
    [InlineData(null, "f1(FixedString(2, \"ab\"))")]
    [InlineData(2L, "f1(FixedString(2, \"ab\"))")]
    public void EmitCall_StringLiteral_ShouldBuildFixedString(long? length, string expected)
    {
        // Arrange
        var fixture = new CallFixture();
        var call = fixture.Call(FortranType.Character(length), Intent.In, fixture.Str("ab"));

        // Act
        var cpp = fixture.Emit(call);

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary>
    /// <code>f('ab')</code> for <c>character(len=4)</c> (gfortran reads past the literal) and a variable of another length
    /// (<c>FixedString&amp;</c> would carry the argument's length, not the parameter's).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmitCall_StringOfWrongLength_ShouldReportCodeGenUnsupported(bool variable)
    {
        // Arrange
        var fixture = new CallFixture();
        var argument = variable
            ? fixture.Variable("s", FortranType.Character(8))
            : fixture.Str("ab");

        // Act
        fixture.Emit(fixture.Call(FortranType.Character(4), null, argument));

        // Assert
        fixture.Diagnostics.ShouldHaveSingleItem().Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
    }

    /// <summary>
    /// <code>f(v)</code> for <c>v(0:2)</c> and a parameter with the same or other bounds: the whole array is passed, and the
    /// procedure gives it its bounds.
    /// </summary>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 3)]
    [InlineData(1, 2)]
    public void EmitCall_WholeArray_ShouldPassItRegardlessOfBounds(long lower, long upper)
    {
        // Arrange
        var fixture = new CallFixture();
        var v = fixture.Variable("v", fixture.Vector(0, 2));

        // Act
        var cpp = fixture.Emit(fixture.Call(fixture.Vector(lower, upper), null, v));

        // Assert
        cpp.ShouldBe("f1(v)");
        fixture.Diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <code>f(v)</code> where <c>v</c> is the caller's <c>intent(in)</c> array (a view of const elements).
    /// </summary>
    [Theory]
    [InlineData(Intent.In, "f1(v)")]
    [InlineData(null, "f1(v.asMutable())")]
    public void EmitCall_IntentInArray_ShouldStayReadOnlyOnlyForIntentIn(Intent? parameter, string expected)
    {
        // Arrange
        var fixture = new CallFixture();
        var v = fixture.Variable("v", fixture.Vector(1, 3), Intent.In);

        // Act
        var cpp = fixture.Emit(fixture.Call(fixture.Vector(1, 3), parameter, v));

        // Assert
        cpp.ShouldBe(expected);
    }

    /// <summary><code>f(v)</code> for an <c>intent(in)</c> array and an <c>intent(inout)</c> parameter.</summary>
    [Fact]
    public void EmitCall_IntentInArrayForOutputParameter_ShouldReportCodeGenUnsupported()
    {
        // Arrange
        var fixture = new CallFixture();
        var v = fixture.Variable("v", fixture.Vector(1, 3), Intent.In);

        // Act
        fixture.Emit(fixture.Call(fixture.Vector(1, 3), Intent.InOut, v));

        // Assert
        fixture.Diagnostics.ShouldHaveSingleItem().Code.ShouldBe(DiagnosticCodes.CodeGenUnsupportedNode);
    }
}
