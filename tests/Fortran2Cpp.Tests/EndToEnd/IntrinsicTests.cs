using CliWrap.Buffered;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit has its own class with the same name
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;
using FortranTranspiler = Fortran2Cpp.Core.Transpiler;

namespace Fortran2Cpp.Tests.EndToEnd;

/// <summary>
/// Issue #50: intrinsics, the whole path from the Fortran source (<c>Transpiler</c>) to the Verifier. The translation must have
/// the same output as gfortran. The samples <c>04_do</c>, <c>05_do_while</c> and <c>17_intrinsici</c> are checked by
/// <see cref="FreeFormSamplesTests"/>. They need gfortran and g++.
/// </summary>
[Trait("Category", "E2E")]
public sealed class IntrinsicTests : IDisposable
{
    private static readonly TimeSpan EnoughTime = TimeSpan.FromSeconds(30);
    private static readonly string RepoRoot = FindRepoRoot();

    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c intrinsics ").FullName;
    private readonly DiagnosticBag _diagnostics = new();

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    // Every case is a whole program. Values go through variables, so the compilers do not compute them in advance.
    private static readonly Dictionary<string, string> Cases = new()
    {
        ["rounding"] = """
            program p
                implicit none
                real :: x(10)
                double precision :: d
                integer :: i
                x(1) = 2.5
                x(2) = -2.5
                x(3) = 0.5
                x(4) = -0.5
                x(5) = 0.49999997
                x(6) = 1.5
                x(7) = -2.7
                x(8) = 2.7
                x(9) = -3.0
                x(10) = 8388609.0
                do i = 1, 10
                    print *, nint(x(i)), floor(x(i)), ceiling(x(i)), int(x(i))
                    d = x(i)
                    print *, nint(d), floor(d), ceiling(d), int(d)
                end do
                d = 0.49999999999999994d0
                print *, nint(d)
            end program p
            """,
        ["sign_and_abs"] = """
            program p
                implicit none
                integer :: i, j, zero
                real :: x, y, z, negative_zero
                double precision :: d, e
                i = 7
                j = -7
                zero = 0
                print *, sign(i, j), sign(j, i), sign(i, zero), sign(j, zero), sign(zero, j)
                print *, 100 - sign(i, j), sign(i + j, j - 1)
                i = sign(next(), next())
                print *, i
                x = 2.5
                y = -1.0
                z = 0.0
                negative_zero = -z
                print *, sign(x, y), sign(y, x), sign(x, z), sign(x, negative_zero), sign(z, y)
                d = 2.5d0
                e = -0.0d0
                print *, sign(d, e), sign(-d, d)
                print *, abs(j), abs(i - 100), abs(y), abs(negative_zero), abs(-d)
            contains
                integer function next()
                    print *, 'next'
                    next = -3
                end function next
            end program p
            """,
        ["mod"] = """
            program p
                implicit none
                integer :: a(4), b(4), i
                real :: x(4), y(4)
                double precision :: d
                a(1) = 7
                a(2) = -7
                a(3) = 7
                a(4) = -7
                b(1) = 3
                b(2) = 3
                b(3) = -3
                b(4) = -3
                x(1) = 7.5
                x(2) = -7.5
                x(3) = 7.5
                x(4) = -6.0
                y(1) = 2.0
                y(2) = 2.0
                y(3) = -2.0
                y(4) = 3.0
                do i = 1, 4
                    d = y(i)
                    print *, mod(a(i), b(i)), 10 * mod(a(i), b(i)) / 3, mod(a(i) + 1, b(i) * 2)
                    print *, mod(x(i), y(i)), mod(x(i), d), mod(d, x(i))
                end do
                print *, mod(a(1), mod(a(2), b(1)) + 5)
            end program p
            """,
        ["min_max"] = """
            program p
                implicit none
                integer :: i, j, k
                real :: x, y, z
                double precision :: d
                i = 3
                j = -8
                k = 5
                x = 0.1
                y = -2.5
                z = 7.0
                d = 0.05d0
                print *, max(i, j), min(i, j), max(i, j, k), min(i, j, k), max(i, j, k, 10, -20)
                print *, max(x, y), min(x, y, z), max(i + k, 2) * 3
                print *, max(x, d), min(x, d), max(x, x, d), min(d, y, x)
                print *, max(min(i, k), min(j, k))
            end program p
            """,
        ["real_math"] = """
            program p
                implicit none
                real :: x
                integer :: i
                do i = 1, 5
                    x = 0.17 * real(i)
                    print *, sqrt(x), exp(x), log(x), log10(x)
                    print *, sin(x), cos(x), tan(x), asin(x), acos(x), atan(x)
                    print *, sinh(x), cosh(x), tanh(x), atan2(x, -x), atan2(-x, x)
                    print *, sqrt(x) * 1000000.0, sqrt(real(i)) - sqrt(x) ** 2
                end do
                print *, sqrt(2.0), exp(10.0), sin(100.0), log(0.1)
            end program p
            """,
        ["double_math_and_conversions"] = """
            program p
                implicit none
                double precision :: d
                real :: x
                integer :: i
                d = 0.7d0
                x = 0.1
                i = 7
                print *, sqrt(d), exp(d), log(d), log10(d), sin(d), cos(d), tan(d)
                print *, asin(d), acos(d), atan(d), sinh(d), cosh(d), tanh(d), atan2(d, -d)
                print *, real(i) / 2, i / 2, dble(i) / 3, dble(x), real(d), int(d * 10) * 2
                print *, real(i + 1), int(i + 1), -real(i), dble(1) / 3
            end program p
            """,
        ["size_and_reductions"] = """
            program p
                implicit none
                integer :: v(-2:2), g(3, 0:3), i, j, d
                real :: r(4)
                double precision :: w(0:2)
                do i = -2, 2
                    v(i) = i * 3 - 1
                end do
                do j = 0, 3
                    do i = 1, 3
                        g(i, j) = i * 10 - j * 7
                    end do
                end do
                r(1) = 0.1
                r(2) = 1000000.0
                r(3) = 0.3
                r(4) = -1000000.0
                w(0) = 0.1d0
                w(1) = 0.2d0
                w(2) = 0.3d0
                print *, size(v), size((v)), size(v, 1), size(g), size(g, 1), size(g, 2)
                do d = 1, 2
                    print *, size(g, d)
                end do
                print *, sum(v), maxval(v), minval(v)
                print *, sum(g), maxval(g), minval(g)
                print *, sum(r), maxval(r), minval(r)
                print *, sum(w), maxval(w), minval(w)
                do i = 1, size(v)
                    print *, v(i - 3)
                end do
            end program p
            """,
        ["empty_arrays"] = """
            program p
                implicit none
                integer :: v(0), g(3, 5:4)
                real :: r(0)
                double precision :: d(2:1)
                print *, size(v), size(g), size(g, 1), size(g, 2)
                print *, sum(v), maxval(v), minval(v)
                print *, sum(g), maxval(g), minval(g)
                print *, sum(r), maxval(r), minval(r)
                print *, sum(d), maxval(d), minval(d)
            end program p
            """,
        ["reductions_with_nan_infinity_and_zeros"] = """
            program p
                implicit none
                real :: a(3), zero, nan, inf
                zero = 0.0
                nan = zero / zero
                inf = 1.0 / zero
                a(1) = nan
                a(2) = 1.0
                a(3) = 2.0
                print *, maxval(a), minval(a), sum(a)
                a(1) = 1.0
                a(2) = nan
                a(3) = 2.0
                print *, maxval(a), minval(a)
                a(1) = nan
                a(2) = nan
                a(3) = nan
                print *, maxval(a), minval(a)
                a(1) = -inf
                a(2) = -inf
                a(3) = nan
                print *, maxval(a), minval(a)
                a(1) = inf
                a(2) = nan
                a(3) = inf
                print *, maxval(a), minval(a)
                a(1) = zero
                a(2) = -zero
                a(3) = zero
                print *, maxval(a), minval(a), sum(a)
                a(1) = -zero
                a(2) = zero
                a(3) = -zero
                print *, maxval(a), minval(a), sum(a)
            end program p
            """,
        ["dummy_arrays"] = """
            program p
                implicit none
                integer :: v(0:5), g(2, 3), i, j
                do i = 0, 5
                    v(i) = i * i - 4
                end do
                do j = 1, 3
                    do i = 1, 2
                        g(i, j) = i - j
                    end do
                end do
                call whole(v, 6)
                call part(v, 4)
                call part(v, 0)
                call matrix(g)
                call flat(g, 6)
                print *, total(v, 6)
            contains
                subroutine whole(a, n)
                    integer, intent(in) :: n
                    integer, intent(in) :: a(n)
                    integer :: copy(size(a))
                    do i = 1, size(a)
                        copy(i) = a(i)
                    end do
                    print *, size(a), size(a, 1), sum(a), maxval(a), minval(a), size(copy), sum(copy)
                end subroutine whole
                subroutine part(a, n)
                    integer, intent(in) :: n
                    integer :: a(0:n - 1)
                    print *, size(a), sum(a), maxval(a), minval(a)
                end subroutine part
                subroutine matrix(a)
                    integer, intent(in) :: a(2, 0:2)
                    print *, size(a), size(a, 1), size(a, 2), sum(a)
                end subroutine matrix
                subroutine flat(a, n)
                    integer, intent(in) :: n
                    integer, intent(in) :: a(n)
                    print *, size(a), maxval(a), minval(a)
                end subroutine flat
                integer function total(a, n)
                    integer, intent(in) :: n
                    integer, intent(in) :: a(n)
                    total = sum(a) + size(a)
                end function total
            end program p
            """,
        // An internal function with an intrinsic's name shadows it, also when it takes an array
        ["internal_function_named_like_intrinsic"] = """
            program p
                implicit none
                integer :: v(3)
                v(1) = 1
                v(2) = 2
                v(3) = 3
                print *, sum(v), minval(v), max(2, 5)
            contains
                integer function sum(a)
                    integer, intent(in) :: a(3)
                    sum = a(1) * 100 + size(a)
                end function sum
                integer function max(i, j)
                    integer, intent(in) :: i, j
                    max = i - j
                end function max
            end program p
            """,
        // An external function with an intrinsic's name does not shadow it, but it is still translated and compiled
        ["external_function_named_like_intrinsic"] = """
            program p
                implicit none
                real :: v(3), sum
                integer :: i
                v(1) = 1.0
                v(2) = 2.0
                v(3) = 3.0
                i = -5
                print *, sum(v), abs(i), max(i, 2)
                call show(v)
            end program p

            subroutine show(a)
                implicit none
                real, intent(in) :: a(3)
                print *, sum(a)
            end subroutine show

            real function sum(a)
                implicit none
                real :: a(3)
                sum = -1.0
            end function sum

            integer function abs(i)
                implicit none
                integer :: i
                abs = 42
            end function abs

            integer function max(i, j)
                implicit none
                integer, intent(in) :: i, j
                max = 0
            end function max
            """,
        ["len"] = """
            program p
                implicit none
                character(len=5) :: s, names(2)
                character(len=*), parameter :: accent = 'čaj'
                s = 'ab'
                names(1) = 'x'
                print *, len(s), len((s)), len(names), len(names(1)), len(accent)
                print *, len('Pera'), len('it''s'), len(s // accent), len(label())
                call show(s)
                call show('Zdravo svete')
                call list(names)
            contains
                subroutine show(text)
                    character(len=*), intent(in) :: text
                    print *, len(text), len(text // '!'), len(text) * 2
                end subroutine show
                subroutine list(items)
                    character(len=5), intent(in) :: items(2)
                    print *, len(items), len(items(2))
                end subroutine list
                function label() result(r)
                    character(len=7) :: r
                    print *, 'label'
                    r = 'abc'
                end function label
            end program p
            """,
        // Host variables the procedure uses only through an intrinsic, and an intrinsic as an argument and a loop bound
        ["intrinsics_as_arguments_and_bounds"] = """
            program p
                implicit none
                integer :: n, v(4), i
                real :: scale = 2.0
                n = -3
                v(1) = 4
                v(2) = 1
                v(3) = 3
                v(4) = 2
                call show(abs(n))
                call show(maxval(v))
                call change(int(scale))
                do i = minval(v), maxval(v)
                    v(i) = 0
                    print *, i, sum(v)
                end do
                if (mod(n, 2) /= 0 .and. abs(n) > 2) print *, mod(n, 2) == -1
                call host()
            contains
                subroutine show(k)
                    integer, intent(in) :: k
                    print *, k
                end subroutine show
                subroutine change(k)
                    integer :: k
                    k = k + 1
                    print *, k
                end subroutine change
                subroutine host()
                    print *, abs(n), sqrt(scale), size(v), max(n, 0)
                end subroutine host
            end program p
            """,
    };

    public static TheoryData<string> CaseNames() => new(Cases.Keys);

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task VerifyMigration_IntrinsicProgram_ShouldMatchGfortran(string name)
    {
        // Arrange
        var fortranPath = Path.Combine(_workDir, name + ".f90");
        await File.WriteAllTextAsync(fortranPath, Cases[name] + "\n");
        var transpiled = FortranTranspiler.Run(fortranPath);
        transpiled.Cpp.ShouldNotBeNull(
            string.Join(Environment.NewLine, transpiled.Diagnostics.Select(d => d.ToString())));
        var cppPath = Path.Combine(_workDir, name + ".cpp");
        await File.WriteAllTextAsync(cppPath, transpiled.Cpp);
        var verifier = new Verifier(_diagnostics, EnoughTime, Path.Combine(RepoRoot, "runtime"),
            Path.Combine(_workDir, "build"));

        // Act
        var results = await verifier.VerifyMigration(fortranPath, cppPath, []);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match,
            string.Join(Environment.NewLine, _diagnostics.Select(d => d.ToString())) + transpiled.Cpp);
    }

    /// <summary>
    /// <c>size(m, d)</c> with a dimension that does not exist, known only at run time, stops the program in a Debug build,
    /// like an out-of-bounds index (runtime #5).
    /// </summary>
    [Fact]
    public async Task Run_SizeWithRuntimeDimensionOutOfRange_ShouldAbortWithMessage()
    {
        // Arrange
        const string source = """
            program p
                implicit none
                integer :: m(2, 3), d
                d = 3
                print *, 'before'
                print *, size(m, d)
            end program p
            """;
        var fortranPath = Path.Combine(_workDir, "bad_dim.f90");
        await File.WriteAllTextAsync(fortranPath, source + "\n");
        var transpiled = FortranTranspiler.Run(fortranPath);
        transpiled.Cpp.ShouldNotBeNull();
        var cppPath = Path.Combine(_workDir, "bad_dim.cpp");
        await File.WriteAllTextAsync(cppPath, transpiled.Cpp);
        var program = Path.Combine(_workDir, "program");
        var build = await CliWrap.Cli.Wrap("g++")
            .WithArguments(["-std=c++20", "-g", "-I", Path.Combine(RepoRoot, "runtime"), cppPath, "-o", program])
            .WithValidation(CliWrap.CommandResultValidation.None)
            .ExecuteBufferedAsync();
        build.ExitCode.ShouldBe(0, build.StandardError);

        // Act
        var run = await CliWrap.Cli.Wrap(program)
            .WithValidation(CliWrap.CommandResultValidation.None)
            .ExecuteBufferedAsync();

        // Assert
        run.ExitCode.ShouldNotBe(0);
        run.StandardError.ShouldContain("f2c:");
        run.StandardOutput.ShouldContain("before");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "runtime", "f2c", "runtime.hpp")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("runtime/f2c not found");
    }
}
