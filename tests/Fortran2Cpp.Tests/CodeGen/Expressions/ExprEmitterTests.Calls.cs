using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.CodeGen.Expressions;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.CodeGen.Expressions;

/// <summary>
/// Issue #17: poziv funkcije i argumenti. Argument koji nije promenljiva mora da se kompajlira i kad je
/// parametar <c>T&amp;</c> (kompajliranje proverava <c>EndToEnd/ProcedureTests</c>).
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

        /// <summary><c>f(x)</c> za funkciju sa jednim parametrom datog tipa i INTENT-a.</summary>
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

    /// <summary><code>f(2)</code>, parametar bez INTENT-a: literal ne može da se veže za <c>int&amp;</c>.</summary>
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

    /// <summary><code>f((n))</code>: zagrade znače kopiju, pa <c>n</c> ne sme da se promeni.</summary>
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

    /// <summary><code>f(2)</code> za <c>intent(out)</c> parametar: gfortran to ne kompajlira.</summary>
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

    /// <summary><code>f(n)</code> gde je <c>n</c> <c>intent(in)</c> pozivaoca, a parametar bez INTENT-a.</summary>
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

    /// <summary><code>f('ab')</code> za <c>character(len=*)</c> i <c>character(len=4)</c>.</summary>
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
    /// <code>f('ab')</code> za <c>character(len=4)</c> (gfortran čita iza literala) i promenljiva druge dužine
    /// (<c>FixedString&amp;</c> bi nosio dužinu argumenta, a ne parametra).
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
    /// <code>f(v)</code> za <c>v(0:2)</c> i parametar sa istim ili drugim granicama: ide ceo niz, a granice mu
    /// daje procedura.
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
    /// <code>f(v)</code> gde je <c>v</c> <c>intent(in)</c> niz pozivaoca (pogled na const elemente).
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

    /// <summary><code>f(v)</code> za <c>intent(in)</c> niz i <c>intent(inout)</c> parametar.</summary>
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
