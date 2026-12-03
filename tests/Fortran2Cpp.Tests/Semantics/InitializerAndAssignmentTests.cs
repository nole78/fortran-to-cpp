using Fortran2Cpp.Core;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Semantics;

public class InitializerAndAssignmentTests
{
    private static DiagnosticBag Analyze(string body) =>
        Fortran2Cpp.Core.Transpiler
            .Analyze($"program p\nimplicit none\n{body}\nend program p\n", "test.f90")
            .Diagnostics;   // preimenujte u Diagnostics ako ste popravili FrontendResult

    private static bool HasTypeMismatch(DiagnosticBag diag) =>
        diag.Any(d => d.Code == DiagnosticCodes.TypeMismatch && d.Severity == Severity.Error);

    // --- integer <-> logical je dozvoljeno ---

    [Theory]
    [InlineData("integer :: n = .true.")]
    [InlineData("logical :: f = 1")]
    [InlineData("integer :: n\nn = .false.")]
    [InlineData("logical :: f\nf = 0")]
    public void Analyze_IntegerLogicalConversion_IsAllowed(string body) =>
        HasTypeMismatch(Analyze(body)).ShouldBeFalse();

    // --- nedozvoljene kombinacije ---

    [Theory]
    [InlineData("real :: x = .true.")]
    [InlineData("integer :: x = 'a'")]
    [InlineData("character(len=3) :: s = 5")]
    [InlineData("real :: x\nx = .true.")]
    [InlineData("integer :: x\nx = 'a'")]
    [InlineData("character(len=3) :: s\ns = 5")]
    public void Analyze_InvalidConversion_ReportsF2C2006(string body)
    {
        var diag = Analyze(body);
        HasTypeMismatch(diag).ShouldBeTrue();
        diag.Any(d => d.Code == "F2C2006").ShouldBeTrue();
    }

    [Theory]
    [InlineData("real :: x = 1")]
    [InlineData("integer :: n = 2.5")]
    [InlineData("real, parameter :: pi = 3.14159")]
    [InlineData("character(len=5) :: s = 'abc'")]
    public void Analyze_ValidInitializers_HasNoErrors(string body) =>
        Analyze(body).HasErrors.ShouldBeFalse();

    // --- kriterijum prihvatanja: svaki par osnovnih tipova ---

    private static readonly (BaseType Type, string Decl, string Literal)[] Kinds =
    [
        (BaseType.Integer,         "integer",           "1"),
        (BaseType.Real,            "real",              "1.0"),
        (BaseType.DoublePrecision, "double precision",  "1.0d0"),
        (BaseType.Logical,         "logical",           ".true."),
        (BaseType.Character,       "character(len=5)",  "'abc'"),
    ];

    public static IEnumerable<object[]> AllPairs() =>
        from fr in Kinds
        from to in Kinds
        select new object[] { fr.Type, to.Type };

    [Theory]
    [MemberData(nameof(AllPairs))]
    public void Analyze_AssignmentAndInitializer_ReportsF2C2006WhenConversionIsInvalid(
    BaseType from, BaseType to)
    {
        var src = Kinds.Single(k => k.Type == from);
        var dst = Kinds.Single(k => k.Type == to);

        // Get(target, source): target je promenljiva (to), source je vrednost (from)
        var expectError = TypeConversions.Get(to, from) == ConversionKind.Invalid;

        var initializer = Analyze($"{dst.Decl} :: x = {src.Literal}");
        var assignment = Analyze($"{dst.Decl} :: x\nx = {src.Literal}");

        HasTypeMismatch(initializer).ShouldBe(expectError, $"inicijalizator {from} -> {to}");
        HasTypeMismatch(assignment).ShouldBe(expectError, $"dodela {from} -> {to}");
    }
}