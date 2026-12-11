using Fortran2Cpp.Core;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Parsing;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Semantics;

public class IntrinsicsAndChecksTests
{
    private static DiagnosticBag Analyze(string source)
    {
        var tree = TestParser.ParseOk(source, p => p.compilationUnit());
        var diag = new DiagnosticBag();
        var ast = (CompilationUnit)new AstBuilder("<test>", diag).Visit(tree);
        new SemanticAnalyzer(diag).Analyze(ast);
        return diag;
    }

    private static bool Has(DiagnosticBag d, string code) => d.Any(x => x.Code == code);

    private const BaseType I = BaseType.Integer;
    private const BaseType R = BaseType.Real;
    private const BaseType D = BaseType.DoublePrecision;
    private const BaseType C = BaseType.Character;
    private const BaseType L = BaseType.Logical;

    private static FortranType Scalar(BaseType type) =>
        type == BaseType.Character ? FortranType.Character(3) : new FortranType(type, []);

    private static FortranType ArrayOf(BaseType type, int rank = 1)
    {
        var bound = new IntLiteral(3, "3", SourceSpan.None);
        return Scalar(type).WithDims([.. Enumerable.Repeat(new ArrayDim(bound, bound), rank)]);
    }

    /// <summary>Every intrinsic in the table, with every argument type gfortran 14.2 accepts.</summary>
    public static TheoryData<string, BaseType[], BaseType> ScalarCalls()
    {
        var data = new TheoryData<string, BaseType[], BaseType>();
        foreach (var type in new[] { I, R, D })
        {
            data.Add("abs", [type], type);
            data.Add("mod", [type, type], type);
            data.Add("sign", [type, type], type);
            data.Add("min", [type, type], type);
            data.Add("max", [type, type, type], type);
            data.Add("real", [type], R);
            data.Add("dble", [type], D);
            data.Add("int", [type], I);
        }

        foreach (var type in new[] { R, D })
        {
            foreach (var name in new[]
                     {
                         "sqrt", "exp", "log", "log10", "sin", "cos", "tan", "asin", "acos", "atan",
                         "sinh", "cosh", "tanh",
                     })
                data.Add(name, [type], type);
            data.Add("atan2", [type, type], type);
            data.Add("nint", [type], I);
            data.Add("floor", [type], I);
            data.Add("ceiling", [type], I);
        }

        // gfortran allows mixed REAL and DOUBLE PRECISION only for mod, min and max
        data.Add("mod", [R, D], D);
        data.Add("mod", [D, R], D);
        data.Add("min", [D, R], D);
        data.Add("max", [R, D], D);
        data.Add("max", [R, R, D], D);
        data.Add("len", [C], I);
        return data;
    }

    [Theory]
    [MemberData(nameof(ScalarCalls))]
    public void Resolve_AllowedArguments_ReturnsExpectedType(string name, BaseType[] args, BaseType expected)
    {
        // Arrange
        var types = args.Select(Scalar).ToList();

        // Act
        var result = Intrinsics.Resolve(name, types);

        // Assert
        result.Error.ShouldBeNull();
        result.Type.ShouldBe(Scalar(expected));
    }

    [Theory]
    [InlineData("size", BaseType.Integer, BaseType.Integer)]
    [InlineData("size", BaseType.Logical, BaseType.Integer)]
    [InlineData("size", BaseType.Character, BaseType.Integer)]
    [InlineData("len", BaseType.Character, BaseType.Integer)]
    [InlineData("sum", BaseType.Integer, BaseType.Integer)]
    [InlineData("sum", BaseType.Real, BaseType.Real)]
    [InlineData("sum", BaseType.DoublePrecision, BaseType.DoublePrecision)]
    [InlineData("maxval", BaseType.Integer, BaseType.Integer)]
    [InlineData("maxval", BaseType.Real, BaseType.Real)]
    [InlineData("minval", BaseType.DoublePrecision, BaseType.DoublePrecision)]
    public void Resolve_ArrayArgument_ReturnsScalar(string name, BaseType element, BaseType expected)
    {
        // Arrange
        var array = ArrayOf(element);

        // Act
        var result = Intrinsics.Resolve(name, [array]);

        // Assert
        result.Error.ShouldBeNull();
        result.Type!.Base.ShouldBe(expected);
        result.Type.IsArray.ShouldBeFalse();
    }

    /// <summary><c>sqrt(v)</c> is an elemental operation: the result is an array of the same rank.</summary>
    [Theory]
    [InlineData("sqrt", 1)]
    [InlineData("abs", 2)]
    [InlineData("int", 1)]
    public void Resolve_ElementalOnArray_KeepsRank(string name, int rank)
    {
        // Arrange
        var array = ArrayOf(R, rank);

        // Act
        var result = Intrinsics.Resolve(name, [array]);

        // Assert
        result.Type!.Rank.ShouldBe(rank);
    }

    [Theory]
    [InlineData("mod", new[] { I, R })]
    [InlineData("mod", new[] { D, I })]
    [InlineData("max", new[] { I, D })]
    [InlineData("min", new[] { R, I })]
    [InlineData("max", new[] { R, R, I })]
    [InlineData("sign", new[] { I, R })]
    [InlineData("sign", new[] { R, D })]
    [InlineData("atan2", new[] { R, D })]
    [InlineData("atan2", new[] { R, I })]
    [InlineData("atan2", new[] { I, I })]
    [InlineData("sqrt", new[] { I })]
    [InlineData("sin", new[] { I })]
    [InlineData("nint", new[] { I })]
    [InlineData("floor", new[] { I })]
    [InlineData("ceiling", new[] { I })]
    [InlineData("abs", new[] { L })]
    [InlineData("abs", new[] { C })]
    [InlineData("real", new[] { L })]
    [InlineData("int", new[] { C })]
    [InlineData("mod", new[] { C, C })]
    [InlineData("max", new[] { L, L })]
    [InlineData("max", new[] { C, I })]
    [InlineData("size", new[] { I })]
    [InlineData("len", new[] { I })]
    [InlineData("len", new[] { R })]
    [InlineData("sum", new[] { I })]
    [InlineData("maxval", new[] { R })]
    [InlineData("minval", new[] { I })]
    public void Resolve_ArgumentsGfortranRejects_ReturnsError(string name, BaseType[] args)
    {
        // Arrange
        var types = args.Select(Scalar).ToList();

        // Act
        var result = Intrinsics.Resolve(name, types);

        // Assert
        result.Error.ShouldNotBeNull();
        result.IsUnsupported.ShouldBeFalse();
        result.IsCountError.ShouldBeFalse();
    }

    /// <summary>Valid Fortran that the tool does not translate.</summary>
    [Theory]
    [InlineData("max", false)]
    [InlineData("min", false)]
    [InlineData("maxval", true)]
    [InlineData("minval", true)]
    public void Resolve_StringArguments_IsUnsupported(string name, bool isArray)
    {
        // Arrange
        List<FortranType> args = isArray ? [ArrayOf(C)] : [Scalar(C), Scalar(C)];

        // Act
        var result = Intrinsics.Resolve(name, args);

        // Assert
        result.IsUnsupported.ShouldBeTrue();
        result.Type!.Base.ShouldBe(C);
    }

    [Theory]
    [InlineData("max", 1)]
    [InlineData("max", 17)]
    [InlineData("sqrt", 2)]
    [InlineData("size", 3)]
    public void Resolve_ArgumentCountOutOfRange_IsCountError(string name, int count)
    {
        // Arrange
        var args = Enumerable.Repeat(FortranType.Real, count).ToList();

        // Act
        var result = Intrinsics.Resolve(name, args);

        // Assert
        result.IsCountError.ShouldBeTrue();
    }

    /// <summary>
    /// Acceptance criterion #50: no intrinsic in the table gives F2C3001. The name goes through the parser
    /// (<c>real</c> is also a keyword).
    /// </summary>
    [Theory]
    [InlineData("abs(i)")]
    [InlineData("mod(i, 2)")]
    [InlineData("min(i, 2)")]
    [InlineData("max(i, 2, 3)")]
    [InlineData("sign(i, 2)")]
    [InlineData("sqrt(x)")]
    [InlineData("exp(x)")]
    [InlineData("log(x)")]
    [InlineData("log10(x)")]
    [InlineData("sin(x)")]
    [InlineData("cos(x)")]
    [InlineData("tan(x)")]
    [InlineData("asin(x)")]
    [InlineData("acos(x)")]
    [InlineData("atan(x)")]
    [InlineData("atan2(x, x)")]
    [InlineData("sinh(x)")]
    [InlineData("cosh(x)")]
    [InlineData("tanh(x)")]
    [InlineData("real(i)")]
    [InlineData("dble(i)")]
    [InlineData("int(x)")]
    [InlineData("nint(x)")]
    [InlineData("floor(x)")]
    [InlineData("ceiling(x)")]
    [InlineData("size(m)")]
    [InlineData("size(m, 2)")]
    [InlineData("size(m, i)")]
    [InlineData("len(s)")]
    [InlineData("sum(v)")]
    [InlineData("maxval(v)")]
    [InlineData("minval(m)")]
    public void Analyze_IntrinsicFromTable_ReportsNothing(string call)
    {
        // Arrange
        var src = Program($"print *, {call}");

        // Act
        var diag = Analyze(src);

        // Assert
        diag.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("mod(5, 2.0)")]
    [InlineData("max(1, 2.0d0)")]
    [InlineData("sign(x, 2.0d0)")]
    [InlineData("sqrt(i)")]
    [InlineData("size(i)")]
    [InlineData("len(i)")]
    [InlineData("sum(x)")]
    [InlineData("size(m, 3)")]
    [InlineData("size(m, 0)")]
    [InlineData("size(m, 1 + 2)")]
    [InlineData("size(v, 2)")]
    [InlineData("size(m, x)")]
    [InlineData("max(v, m)")]
    public void Analyze_InvalidIntrinsicArguments_ReportsF2C2006(string call)
    {
        // Arrange
        var src = Program($"print *, {call}");

        // Act
        var diag = Analyze(src);

        // Assert
        diag.ShouldHaveSingleItem().Code.ShouldBe(DiagnosticCodes.TypeMismatch);
        diag.Single().Severity.ShouldBe(Severity.Error);
    }

    [Theory]
    [InlineData("max(s, s)")]
    [InlineData("minval(names)")]
    public void Analyze_StringMinMax_ReportsUnsupportedArgument(string call)
    {
        // Arrange
        var src = Program($"print *, {call}");

        // Act
        var diag = Analyze(src);

        // Assert
        diag.ShouldHaveSingleItem().Code.ShouldBe(DiagnosticCodes.UnsupportedArgument);
        diag.Single().Severity.ShouldBe(Severity.Unsupported);
    }

    // The whole analysis, with the model and the first call <name>(...) in the program and procedures
    private static (FrontendResult Result, NameOrCall Call) AnalyzeCall(string source, string name)
    {
        var result = Fortran2Cpp.Core.Transpiler.Analyze(source, "<test>");
        var call = result.Ast!.Units
            .SelectMany(unit => unit.Contains.AsEnumerable<ProgramUnit>().Prepend(unit))
            .SelectMany(unit => unit.Body)
            .OfType<Assignment>()
            .Select(assignment => assignment.Value)
            .OfType<NameOrCall>()
            .First(c => c.Name == name);
        return (result, call);
    }

    /// <summary>
    /// <code>
    /// program p
    ///     x = sum(v)
    /// end program p
    /// real function sum(a)
    /// </code>
    /// Like gfortran: an external function without EXTERNAL does not shadow the intrinsic, even when the caller declares its type.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("real :: sum")]
    public void Analyze_ExternalFunctionNamedLikeIntrinsic_ShouldBindIntrinsic(string declaration)
    {
        // Arrange
        var src = $"""
            program p
                real :: v(3), x
                {declaration}
                x = sum(v)
            end program p
            real function sum(a)
                real :: a(3)
                sum = -1.0
            end function sum
            """;

        // Act
        var (result, call) = AnalyzeCall(src, "sum");

        // Assert
        result.Model!.GetNameOrCallKind(call).ShouldBe(NameOrCallKind.IntrinsicCall);
        result.Model.GetSymbol(call).ShouldBeNull();
        result.Diagnostics.CanGenerate.ShouldBeTrue();
    }

    /// <summary><code>integer function abs(i)</code> outside CONTAINS, as <c>-Wintrinsic-shadow</c>.</summary>
    [Fact]
    public void Analyze_ExternalFunctionNamedLikeIntrinsic_ShouldWarnAtDeclaration()
    {
        // Arrange
        const string src = "program p\nend program p\ninteger function abs(i)\nabs = i\nend function abs";

        // Act
        var diag = Analyze(src);

        // Assert
        var warning = diag.Where(d => d.Severity == Severity.Warning).ShouldHaveSingleItem();
        warning.Code.ShouldBe(DiagnosticCodes.IntrinsicShadow);
        warning.Span.StartLine.ShouldBe(3);
        diag.CanGenerate.ShouldBeTrue();
    }

    /// <summary>An internal function <c>sum</c> still shadows the intrinsic, without a warning.</summary>
    [Fact]
    public void Analyze_InternalFunctionNamedLikeIntrinsic_ShouldCallFunction()
    {
        // Arrange
        const string src = """
            program p
                integer :: k
                k = abs(2)
            contains
                integer function abs(i)
                    integer :: i
                    abs = i
                end function abs
            end program p
            """;

        // Act
        var (result, call) = AnalyzeCall(src, "abs");

        // Assert
        result.Model!.GetNameOrCallKind(call).ShouldBe(NameOrCallKind.FunctionCall);
        result.Diagnostics.ShouldNotContain(d => d.Code == DiagnosticCodes.IntrinsicShadow);
    }

    [Fact]
    public void Analyze_ExternalFunctionWithOwnName_ShouldCallFunctionWithoutWarning()
    {
        // Arrange
        const string src = """
            program p
                integer :: k, twice
                k = twice(2)
            end program p
            integer function twice(i)
                integer :: i
                twice = 2 * i
            end function twice
            """;

        // Act
        var (result, call) = AnalyzeCall(src, "twice");

        // Assert
        result.Model!.GetNameOrCallKind(call).ShouldBe(NameOrCallKind.FunctionCall);
        result.Diagnostics.ShouldNotContain(d => d.Severity == Severity.Warning);
    }

    /// <summary><code>r = abs(i - 1)</code> in the body of an external function <c>abs</c> is a recursive call.</summary>
    [Fact]
    public void Analyze_RecursionInExternalFunctionNamedLikeIntrinsic_ShouldCallItself()
    {
        // Arrange
        const string src = """
            program p
            end program p
            recursive function abs(i) result(r)
                integer :: i, r
                r = abs(i - 1)
            end function abs
            """;

        // Act
        var (result, call) = AnalyzeCall(src, "abs");

        // Assert
        result.Model!.GetNameOrCallKind(call).ShouldBe(NameOrCallKind.FunctionCall);
    }

    /// <summary>
    /// With EXTERNAL, gfortran calls the user's function. EXTERNAL is not supported, so there is no translation
    /// and the call cannot silently go to the intrinsic.
    /// </summary>
    [Theory]
    [InlineData("integer, external :: abs\nk = abs(-5)")]
    [InlineData("external abs\nk = abs(-5)")]
    public void Analyze_ExternalDeclarationOfIntrinsicName_ShouldBlockGeneration(string body)
    {
        // Arrange
        var src = $"program p\n{body}\nend program p\ninteger function abs(i)\nabs = 42\nend function abs";

        // Act
        var result = Fortran2Cpp.Core.Transpiler.Analyze(src, "<test>");

        // Assert
        result.Diagnostics.CanGenerate.ShouldBeFalse();
        result.Diagnostics.ShouldContain(d => d.Code == DiagnosticCodes.UnsupportedStatement);
    }

    private static string Program(string statement) => $"""
        program p
            implicit none
            integer :: i, v(3), m(2, 3)
            real :: x
            character(len=3) :: s, names(2)
            {statement}
        end program p

        """;

    [Fact]
    public void Resolve_WrongArgCount_IsCountError()
    {
        // Arrange + Act
        var result = Intrinsics.Resolve("mod", [FortranType.Integer]);

        // Assert
        result.IsCountError.ShouldBeTrue();
    }

    /// <summary><c>x = 1</c> for a dummy with intent(in).</summary>
    [Fact]
    public void Analyze_AssignToIntentIn_ReportsF2C2008()
    {
        // Arrange
        const string src = "subroutine s(a)\ninteger, intent(in) :: a\na = 1\nend subroutine s";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.AssignToIntentIn).ShouldBeTrue();
    }

    [Fact]
    public void Analyze_AssignToIntentOut_IsAllowed()
    {
        // Arrange
        const string src = "subroutine s(a)\ninteger, intent(out) :: a\na = 1\nend subroutine s";

        // Act + Assert
        Analyze(src).HasErrors.ShouldBeFalse();
    }

    [Fact]
    public void Analyze_ReadIntoParameter_ReportsF2C2004()
    {
        // Arrange
        const string src = "program p\ninteger, parameter :: n = 1\nread *, n\nend program p";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.AssignToParameter).ShouldBeTrue();
    }

    [Fact]
    public void Analyze_DoVariableIsIntentIn_ReportsF2C2008()
    {
        // Arrange
        const string src = "subroutine s(i)\ninteger, intent(in) :: i\ndo i = 1, 3\nend do\nend subroutine s";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.AssignToIntentIn).ShouldBeTrue();
    }

    [Fact]
    public void Analyze_ExitOutsideLoop_ReportsF2C2009()
    {
        // Arrange
        const string src = "program p\nexit\nend program p";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.ExitOutsideLoop).ShouldBeTrue();
    }

    [Fact]
    public void Analyze_ExitInsideLoopNestedInIf_IsAllowed()
    {
        // Arrange
        const string src = "program p\ndo\nif (.true.) then\nexit\nend if\nend do\nend program p";

        // Act + Assert
        Analyze(src).HasErrors.ShouldBeFalse();
    }

    [Fact]
    public void Analyze_StopWithRealCode_ReportsF2C2006()
    {
        // Arrange
        const string src = "program p\nstop 1.5\nend program p";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.TypeMismatch).ShouldBeTrue();
    }

    [Fact]
    public void Analyze_ArraysOfDifferentRank_ReportsF2C2006()
    {
        // Arrange
        const string src = "program p\nreal :: a(3), b(3, 3), c(3)\nc = a + b\nend program p";

        // Act + Assert
        Has(Analyze(src), DiagnosticCodes.TypeMismatch).ShouldBeTrue();
    }
}
