using CliWrap.Buffered;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit has its own class with the same name
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;
using FortranTranspiler = Fortran2Cpp.Core.Transpiler;

namespace Fortran2Cpp.Tests.EndToEnd;

/// <summary>
/// Issue #51: a DO loop with a REAL or DOUBLE PRECISION variable, the whole path from the Fortran source (<c>Transpiler</c>)
/// to the Verifier. The trip count and the variable's value after the loop must be the same as gfortran's.
/// The expected values were obtained with gfortran 14.2. They need gfortran and g++.
/// </summary>
[Trait("Category", "E2E")]
public sealed class RealDoLoopTests : IDisposable
{
    private static readonly TimeSpan EnoughTime = TimeSpan.FromSeconds(30);
    private static readonly string RepoRoot = FindRepoRoot();

    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c real do ").FullName;
    private readonly DiagnosticBag _diagnostics = new();

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    // A loop with bounds given also through variables. Prints the trip count and the variable after the loop.
    private static string Counting(string decl, string a, string b, string? c = null)
    {
        var step = c is null ? "" : $", c";
        var cDecl = c is null ? "" : $"\n    c = {c}";
        return $"""
            program p
                implicit none
                {decl} :: x, a, b, c
                integer :: n
                a = {a}
                b = {b}{cDecl}
                n = 0
                do x = a, b{step}
                    n = n + 1
                end do
                print *, n, x
            end program p
            """;
    }

    // The same bounds as literals
    private static string Literals(string decl, string a, string b, string? c = null)
    {
        var step = c is null ? "" : $", {c}";
        return $"""
            program p
                implicit none
                {decl} :: x
                integer :: n
                n = 0
                do x = {a}, {b}{step}
                    n = n + 1
                end do
                print *, n, x
            end program p
            """;
    }

    public static TheoryData<string, string, string> CountCases() => new()
    {
        { "real_up", Counting("real", "0.0", "1.0", "0.1"), "11 1.10000014" },
        { "real_down", Counting("real", "1.0", "0.0", "-0.3"), "4 -0.200000048" },
        { "real_empty", Counting("real", "0.5", "0.0"), "0 0.500000000" },
        { "double_up", Counting("double precision", "0.0d0", "1.0d0", "0.1d0"), "11 1.0999999999999999" },
        { "issue_formula_1", Counting("real", "-2.0", "-1.2", "0.1"), "8 -1.19999981" },
        { "issue_formula_2", Counting("real", "-2.0", "-0.5", "0.3"), "6 -0.200000107" },
        { "issue_formula_3", Counting("double precision", "-2.0d0", "-1.5d0", "0.1d0"), "6" },
        { "issue_formula_4", Counting("double precision", "-2.0d0", "-0.8d0", "0.1d0"), "12" },
        { "float_not_double", Counting("real", "-3.0", "-2.0", "0.1"), "11" },
        { "literal_up", Literals("real", "0.0", "1.0", "0.1"), "11 1.10000014" },
        { "literal_empty", Literals("real", "0.5", "0.0"), "0 0.500000000" },
        { "literal_double_with_real_literals", Literals("double precision", "0.0", "1.0", "0.1"), "10 1.0000000149011612" },
    };

    [Theory]
    [MemberData(nameof(CountCases))]
    public async Task Run_RealLoopTripCount_ShouldMatchGfortran(string name, string source, string expectedStart)
    {
        // Arrange
        var (fortranPath, cppPath) = await Translate(name, source);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, []);
        var run = await BuildAndRun(cppPath);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match,
            string.Join(Environment.NewLine, _diagnostics.Select(d => d.ToString())));
        string.Join(' ', run.StandardOutput.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries))
            .ShouldStartWith(expectedStart);
        _diagnostics.ShouldBeEmpty();
    }

    private static readonly Dictionary<string, string> Cases = new()
    {
        ["integer_variable_step"] = """
            program p
                implicit none
                real :: x
                integer :: k
                k = 3
                do x = 1, 10, k
                    print *, x
                end do
                print *, x
            end program p
            """,
        ["step_modified_in_body"] = """
            program p
                implicit none
                real :: x, s
                integer :: n
                s = 0.25
                n = 0
                do x = 0.0, 1.0, s
                    s = 1.0
                    n = n + 1
                end do
                print *, n, x
            end program p
            """,
        ["end_modified_in_body"] = """
            program p
                implicit none
                real :: x, b
                integer :: n
                b = 1.0
                n = 0
                do x = 0.0, b, 0.1
                    b = 0.0
                    n = n + 1
                end do
                print *, n, x, b
            end program p
            """,
        ["end_reads_loop_variable"] = """
            program p
                implicit none
                real :: x
                integer :: n
                n = 0
                x = 2.0
                do x = 1.0, x + 5.0
                    n = n + 1
                end do
                print *, n, x
            end program p
            """,
        ["cycle"] = """
            program p
                implicit none
                real :: x
                integer :: n
                n = 0
                do x = 0.0, 1.0, 0.1
                    if (x < 0.5) cycle
                    n = n + 1
                end do
                print *, n, x
            end program p
            """,
        ["exit"] = """
            program p
                implicit none
                real :: x
                do x = 0.0, 1.0, 0.1
                    if (x > 0.5) exit
                end do
                print *, x
            end program p
            """,
        ["nested"] = """
            program p
                implicit none
                real :: x, y
                integer :: n
                n = 0
                do x = 0.0, 0.5, 0.1
                    do y = 1.0, 0.0, -0.25
                        n = n + 1
                    end do
                end do
                print *, n, x, y
            end program p
            """,
        ["negative_step_from_variable"] = """
            program p
                implicit none
                real :: x, s
                integer :: n
                s = -0.3
                n = 0
                do x = 1.0, 0.0, s
                    n = n + 1
                end do
                print *, n, x
            end program p
            """,
        ["double_end_from_function"] = """
            program p
                implicit none
                double precision :: x
                integer :: n
                n = 0
                do x = 0.0d0, sqrt(4.0d0), 0.5d0
                    n = n + 1
                end do
                print *, n, x
            end program p
            """,
    };

    public static TheoryData<string> CaseNames() => new(Cases.Keys.ToArray());

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task VerifyMigration_RealLoopCase_ShouldMatchGfortran(string caseName)
    {
        // Arrange
        var (fortranPath, cppPath) = await Translate(caseName, Cases[caseName]);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, []);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match,
            string.Join(Environment.NewLine, _diagnostics.Select(d => d.ToString())));
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>A step from a variable and the value after the loop: <c>1 4 7 10</c>, then <c>13</c>.</summary>
    [Fact]
    public async Task Run_RealLoopStepFromVariable_ShouldPrintValuesAndLeaveNextValue()
    {
        // Arrange
        var (_, cppPath) = await Translate("step_values", Cases["integer_variable_step"]);

        // Act
        var run = await BuildAndRun(cppPath);

        // Assert
        run.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim())
            .ToArray().ShouldBe(["1.00000000", "4.00000000", "7.00000000", "10.0000000", "13.0000000"]);
    }

    private async Task<(string Fortran, string Cpp)> Translate(string name, string source)
    {
        var fortranPath = Path.Combine(_workDir, name + ".f90");
        await File.WriteAllTextAsync(fortranPath, source + "\n");

        var result = FortranTranspiler.Run(fortranPath);
        result.Cpp.ShouldNotBeNull(string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.ToString())));

        var cppPath = Path.Combine(_workDir, name + ".cpp");
        await File.WriteAllTextAsync(cppPath, result.Cpp);
        return (fortranPath, cppPath);
    }

    private async Task<CliWrap.Buffered.BufferedCommandResult> BuildAndRun(string cppPath)
    {
        var program = Path.Combine(_workDir, "program");
        var build = await CliWrap.Cli.Wrap("g++")
            .WithArguments(["-std=c++20", "-g", "-I", Path.Combine(RepoRoot, "runtime"), cppPath, "-o", program])
            .WithValidation(CliWrap.CommandResultValidation.None)
            .ExecuteBufferedAsync();
        build.ExitCode.ShouldBe(0, build.StandardError);

        return await CliWrap.Cli.Wrap(program)
            .WithValidation(CliWrap.CommandResultValidation.None)
            .ExecuteBufferedAsync();
    }

    private Verifier CreateVerifier() =>
        new(_diagnostics, EnoughTime, Path.Combine(RepoRoot, "runtime"), Path.Combine(_workDir, "build"));

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "runtime", "f2c", "runtime.hpp")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("runtime/f2c not found");
    }
}
