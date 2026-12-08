using CliWrap.Buffered;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit ima svoju klasu istog imena
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;
using FortranTranspiler = Fortran2Cpp.Core.Transpiler;

namespace Fortran2Cpp.Tests.EndToEnd;

/// <summary>
/// Issue #17: potprogrami, funkcije i STOP, ceo put od Fortran izvora (<c>Transpiler</c>) do Verifier-a.
/// Prevod mora da ima isti izlaz i izlazni kod kao gfortran. Traže gfortran i g++.
/// </summary>
[Trait("Category", "E2E")]
public sealed class ProcedureTests : IDisposable
{
    private static readonly TimeSpan EnoughTime = TimeSpan.FromSeconds(30);
    private static readonly string RepoRoot = FindRepoRoot();

    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c procedures ").FullName;
    private readonly DiagnosticBag _diagnostics = new();

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    // Svaki slučaj je ceo program
    private static readonly Dictionary<string, string> Cases = new()
    {
        ["host_variables_transitive"] = """
            program p
                implicit none
                integer :: total, calls
                integer, parameter :: step = 5
                total = 0
                calls = 0
                call outer()
                call outer()
                print *, total, calls
            contains
                subroutine outer()
                    call inner()
                    calls = calls + 1
                end subroutine outer
                subroutine inner()
                    integer, parameter :: twice = step * 2
                    total = total + step + twice
                end subroutine inner
            end program p
            """,
        ["host_variable_shadowed_by_caller"] = """
            program p
                implicit none
                integer :: n
                n = 1
                call middle(10)
                print *, n
            contains
                subroutine middle(m)
                    integer, intent(in) :: m
                    integer :: n
                    n = m
                    call bump()
                    print *, n
                end subroutine middle
                subroutine bump()
                    n = n + 100
                end subroutine bump
            end program p
            """,
        ["save_keeps_value"] = """
            program p
                implicit none
                print *, next(), next(), next()
                call count_words()
                call count_words()
            contains
                integer function next()
                    integer :: last = 0
                    last = last + 1
                    next = last
                end function next
                subroutine count_words()
                    character(len=4) :: word = 'ab'
                    integer :: seen(2) = 0
                    seen(1) = seen(1) + 1
                    print *, word, seen(1)
                    word = 'cdef'
                end subroutine count_words
            end program p
            """,
        ["arguments_that_are_not_variables"] = """
            program p
                implicit none
                integer :: a
                logical :: flag
                a = 3
                flag = .true.
                call show(2)
                call change(a + 1)
                call change((a))
                call change(-a)
                print *, a
                call change(a)
                print *, a
                call toggle(.not. flag)
                print *, flag
                print *, twice(21) + twice(a)
            contains
                subroutine change(x)
                    integer :: x
                    x = x * 10
                    print *, x
                end subroutine change
                subroutine show(x)
                    integer :: x
                    print *, x
                end subroutine show
                subroutine toggle(b)
                    logical :: b
                    b = .not. b
                    print *, b
                end subroutine toggle
                integer function twice(x)
                    integer :: x
                    twice = x * 2
                end function twice
            end program p
            """,
        ["strings"] = """
            program p
                implicit none
                character(len=6) :: name
                name = 'Ana'
                call show('abc')
                call show(name)
                call show(name // '!')
                call show((name))
                call pad('xyzwvuts')
                call overwrite(name)
                print *, name, '|'
                print *, shout('hej'), '|'
            contains
                subroutine show(s)
                    character(len=*), intent(in) :: s
                    print *, s, '|'
                end subroutine show
                subroutine pad(s)
                    character(len=5) :: s
                    print *, s, '|'
                end subroutine pad
                subroutine overwrite(s)
                    character(len=*) :: s
                    s = 'Milica Petrovic'
                end subroutine overwrite
                character(len=8) function shout(s)
                    character(len=*), intent(in) :: s
                    shout = s // '!'
                end function shout
            end program p
            """,
        ["intent_in_passed_on"] = """
            program p
                implicit none
                integer :: v(3), i
                do i = 1, 3
                    v(i) = i
                end do
                call outer(7, v)
            contains
                subroutine outer(n, a)
                    integer, intent(in) :: n
                    integer, intent(in) :: a(3)
                    call show(n)
                    call show(a(2))
                    call show_all(a)
                end subroutine outer
                subroutine show(x)
                    integer :: x
                    print *, x
                end subroutine show
                subroutine show_all(x)
                    integer :: x(3)
                    print *, x
                end subroutine show_all
            end program p
            """,
        ["array_with_same_bounds"] = """
            program p
                implicit none
                integer :: v(0:4), i
                do i = 0, 4
                    v(i) = i * i
                end do
                call double_all(v)
                call double_element(v(3))
                print *, v
            contains
                subroutine double_all(a)
                    integer, intent(inout) :: a(0:4)
                    integer :: i
                    do i = 0, 4
                        a(i) = a(i) * 2
                    end do
                end subroutine double_all
                subroutine double_element(x)
                    integer :: x
                    x = x * 2
                end subroutine double_element
            end program p
            """,
        ["loop_bounds_changed_by_calls"] = """
            program p
                implicit none
                integer :: i, n, m, x
                n = 3
                do i = 1, n
                    call grow()
                    print *, i, n
                end do
                m = 3
                do i = 1, m
                    x = bump(m)
                    print *, i, m
                end do
                i = 4
                do i = 1, peek()
                    print *, i
                end do
            contains
                subroutine grow()
                    n = n + 1
                end subroutine grow
                integer function bump(k)
                    integer :: k
                    k = k + 1
                    bump = k
                end function bump
                integer function peek()
                    peek = i
                end function peek
            end program p
            """,
        ["return_and_external_procedures"] = """
            program p
                implicit none
                integer :: square
                call report(0)
                call report(5)
                print *, square(4), square(square(2))
            end program p

            subroutine report(n)
                implicit none
                integer, intent(in) :: n
                integer :: clamp
                if (n == 0) then
                    print *, 'nula'
                    return
                end if
                print *, clamp(n)
            end subroutine report

            integer function square(x)
                implicit none
                integer, intent(in) :: x
                square = x * x
            end function square

            integer function clamp(x)
                implicit none
                integer, intent(in) :: x
                clamp = x
                if (x > 3) then
                    clamp = 3
                    return
                end if
                clamp = -clamp
            end function clamp
            """,
    };

    public static TheoryData<string> CaseNames() => new(
        "host_variables_transitive", "host_variable_shadowed_by_caller", "save_keeps_value",
        "arguments_that_are_not_variables", "strings", "intent_in_passed_on", "array_with_same_bounds",
        "loop_bounds_changed_by_calls", "return_and_external_procedures");

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task VerifyMigration_ProcedureCase_ShouldMatchGfortran(string caseName)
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

    /// <summary>
    /// <c>STOP 2</c> iz <c>samples/free-form/11_stop.f90</c>: izlazni kod 2 i <c>STOP 2</c> na stderr, kao
    /// gfortran (runtime #9). Posle STOP-a se ništa ne ispisuje.
    /// </summary>
    [Fact]
    public async Task Run_StopWithCode_ShouldExitWithCodeAndWriteItToStderr()
    {
        // Arrange
        var source = await File.ReadAllTextAsync(Path.Combine(RepoRoot, "samples", "free-form", "11_stop.f90"));
        var (_, cppPath) = await Translate("stop_code", source);

        // Act
        var run = await BuildAndRun(cppPath);

        // Assert
        run.ExitCode.ShouldBe(2);
        run.StandardError.Trim().ShouldBe("STOP 2");
        run.StandardOutput.ShouldNotContain("ovo se ne ispisuje");
    }

    /// <summary>
    /// <c>STOP</c> bez koda i <c>STOP 'tekst'</c> iz potprograma, i STOP iz funkcije usred izraza.
    /// </summary>
    [Theory]
    [InlineData("stop")]
    [InlineData("stop 'kraj rada'")]
    [InlineData("stop 3")]
    public async Task VerifyMigration_StopInProcedure_ShouldMatchGfortran(string stop)
    {
        // Arrange
        var source = $"""
            program p
                implicit none
                print *, 'pre'
                print *, quit(1)
                print *, 'posle'
            contains
                integer function quit(x)
                    integer, intent(in) :: x
                    quit = x
                    {stop}
                end function quit
            end program p
            """;
        var (fortranPath, cppPath) = await Translate("stop_in_procedure", source);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, []);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match,
            string.Join(Environment.NewLine, _diagnostics.Select(d => d.ToString())));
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

    private async Task<BufferedCommandResult> BuildAndRun(string cppPath)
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
        return dir?.FullName ?? throw new DirectoryNotFoundException("runtime/f2c nije pronađen");
    }
}
