using CliWrap.Buffered;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit has its own class with the same name
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;
using FortranTranspiler = Fortran2Cpp.Core.Transpiler;

namespace Fortran2Cpp.Tests.EndToEnd;

/// <summary>
/// Issue #17: subroutines, functions and STOP, the whole path from the Fortran source (<c>Transpiler</c>) to the Verifier.
/// The translation must have the same output and exit code as gfortran. They need gfortran and g++.
/// </summary>
[Trait("Category", "E2E")]
public sealed class ProcedureTests : IDisposable
{
    private static readonly TimeSpan EnoughTime = TimeSpan.FromSeconds(30);
    private static readonly string RepoRoot = FindRepoRoot();

    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c procedures ").FullName;
    private readonly DiagnosticBag _diagnostics = new();

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    // Every case is a whole program
    private static readonly Dictionary<string, string> Cases = new()
    {
        ["string_parameters"] = """
            program p
                implicit none
                character(len=4), parameter :: padded = 'ab'
                character(len=1), parameter :: cut = 'xy'
                character(len=*), parameter :: greeting = 'Zdravo'
                character(len=*), parameter :: joined = padded // '|' // greeting
                character(len=*), parameter :: accent = 'čaj'
                character(len=*), parameter :: quoted = 'it''s'
                character(len=10) :: copy
                copy = joined
                print *, '[', padded, ']', '[', cut, ']', '[', greeting, ']'
                print *, '[', joined, ']', '[', copy, ']', '[', accent, ']'
                call show(greeting)
                call show(quoted)
                call host()
                if (padded == 'ab') print *, 'equal'
            contains
                subroutine show(text)
                    character(len=*), intent(in) :: text
                    print *, '[', text, ']'
                end subroutine show
                subroutine host()
                    character(len=*), parameter :: twice = greeting // greeting
                    print *, '[', twice, ']', '[', padded, ']'
                end subroutine host
            end program p
            """,
        ["recursion"] = """
            program p
                implicit none
                integer :: i, a(5), outer
                do i = 1, 5
                    a(i) = i
                end do
                print *, total(a, 5), outer(4)
                call frames(3)
                call ping(4)
            contains
                recursive integer function total(v, n) result(s)
                    integer, intent(in) :: n
                    integer, intent(in) :: v(n)
                    s = 0
                    if (n > 0) s = v(n) + total(v, n - 1)
                end function total
                recursive subroutine frames(n)
                    integer, intent(in) :: n
                    integer :: kept(2)
                    if (n == 0) return
                    kept(1) = n
                    kept(2) = n * n
                    call frames(n - 1)
                    print *, kept
                end subroutine frames
                recursive subroutine ping(n)
                    integer, intent(in) :: n
                    if (n > 0) call pong(n - 1)
                    print *, 'ping', n
                end subroutine ping
                recursive subroutine pong(n)
                    integer, intent(in) :: n
                    if (n > 0) call ping(n - 1)
                    print *, 'pong', n
                end subroutine pong
            end program p

            recursive function outer(n) result(r)
                implicit none
                integer, intent(in) :: n
                integer :: r
                r = 0
                if (n > 0) r = n + outer(n - 1)
            end function outer
            """,
        ["character_length_from_parameter"] = """
            program p
                implicit none
                integer, parameter :: n = 4
                character(len=n) :: head
                character(len=n*2) :: wide
                head = 'abcdefgh'
                wide = head // '|'
                print *, '[', head, ']', '[', wide, ']'
                call show(head)
                print *, '[', tag(), ']'
            contains
                subroutine show(text)
                    character(len=n), intent(in) :: text
                    character(len=n+1) :: copy
                    copy = text
                    print *, '[', copy, ']'
                end subroutine show
                character(len=3) function tag()
                    tag = 'xy'
                end function tag
            end program p
            """,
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
        ["dummy_array_bounds_from_declaration"] = """
            program p
                implicit none
                integer :: v(0:4), w(10), i, k
                do i = 0, 4
                    v(i) = 100 + i
                end do
                do i = 1, 10
                    w(i) = i
                end do
                call first(v)
                call head_of(w)
                call change(v)
                print *, v
                k = 4
                call sized(w, k)
                print *, k
                call shifted(v, 5)
                print *, w
            contains
                subroutine first(a)
                    integer, intent(in) :: a(5)
                    print *, a(1), a(5)
                end subroutine first
                subroutine head_of(a)
                    integer, intent(in) :: a(3)
                    print *, a
                end subroutine head_of
                subroutine change(a)
                    integer :: a(5)
                    a(1) = -1
                    a(5) = -5
                end subroutine change
                subroutine sized(a, n)
                    integer :: n
                    integer, intent(inout) :: a(n)
                    integer :: i
                    do i = 1, n
                        a(i) = a(i) * 10
                    end do
                    n = n + 1
                    print *, a
                end subroutine sized
                subroutine shifted(a, n)
                    integer, intent(in) :: n
                    integer, intent(in) :: a(0:n - 1)
                    integer :: copy(n), i
                    do i = 0, n - 1
                        copy(i + 1) = a(i)
                    end do
                    print *, copy
                end subroutine shifted
            end program p
            """,
        ["dummy_array_passed_on"] = """
            program p
                implicit none
                integer :: m(2, 3), i, j
                logical :: flags(2)
                character(len=3) :: names(2)
                do j = 1, 3
                    do i = 1, 2
                        m(i, j) = 10 * i + j
                    end do
                end do
                flags(1) = .false.
                flags(2) = .false.
                names(1) = 'ana'
                names(2) = 'iva'
                call outer(m, 6)
                call grid(m)
                print *, m
                call readonly(m, 6)
                print *, m
                call flip(flags)
                print *, flags
                call list(names)
            contains
                subroutine outer(a, n)
                    integer, intent(in) :: n
                    integer :: a(n)
                    print *, a
                    call inner(a, n - 1)
                end subroutine outer
                subroutine inner(b, n)
                    integer, intent(in) :: n
                    integer :: b(0:n - 1)
                    b(0) = b(0) + 1000
                    print *, b
                end subroutine inner
                subroutine grid(g)
                    integer :: g(3, 2)
                    print *, g(2, 1), g(3, 2)
                    g(1, 2) = 0
                end subroutine grid
                subroutine readonly(a, n)
                    integer, intent(in) :: n
                    integer, intent(in) :: a(n)
                    call peek(a, n)
                end subroutine readonly
                subroutine peek(b, n)
                    integer, intent(in) :: n
                    integer :: b(n)
                    print *, b(1), b(n)
                end subroutine peek
                subroutine flip(f)
                    logical :: f(2)
                    f(2) = .not. f(2)
                end subroutine flip
                subroutine list(s)
                    character(len=*), intent(in) :: s(2)
                    print *, s(2), '|', s
                end subroutine list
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
        "string_parameters", "recursion", "character_length_from_parameter", "host_variables_transitive", "host_variable_shadowed_by_caller", "save_keeps_value",
        "arguments_that_are_not_variables", "strings", "intent_in_passed_on", "array_with_same_bounds",
        "loop_bounds_changed_by_calls", "return_and_external_procedures", "dummy_array_bounds_from_declaration",
        "dummy_array_passed_on");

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
    /// <c>STOP 2</c> from <c>samples/free-form/11_stop.f90</c>: exit code 2 and <c>STOP 2</c> on stderr, like
    /// gfortran (runtime #9). Nothing is printed after STOP.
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
    /// <c>STOP</c> without a code and <c>STOP 'text'</c> from a subroutine, and STOP from a function in the middle of an expression.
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
                print *, 'before'
                print *, quit(1)
                print *, 'after'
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

    /// <summary><c>read *, a</c> into a dummy array fills the elements of the original, as many as the declaration says.</summary>
    [Fact]
    public async Task VerifyMigration_ReadIntoDummyArray_ShouldFillActualArgument()
    {
        // Arrange
        const string source = """
            program p
                implicit none
                integer :: v(0:4), i
                do i = 0, 4
                    v(i) = 0
                end do
                call fill(v)
                print *, v
            contains
                subroutine fill(a)
                    integer :: a(3)
                    read *, a
                end subroutine fill
            end program p
            """;
        var (fortranPath, cppPath) = await Translate("read_dummy", source);
        var input = Path.Combine(_workDir, "input.txt");
        await File.WriteAllTextAsync(input, "7 8 9 10\n");

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, [input]);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match);
    }

    /// <summary>
    /// A dummy array larger than the actual argument (<c>a(n)</c> with <c>n</c> known only at run time) stops the program
    /// in a Debug build, like an out-of-bounds index (runtime #5).
    /// </summary>
    [Fact]
    public async Task Run_DummyArrayLargerThanActual_ShouldAbortWithMessage()
    {
        // Arrange
        const string source = """
            program p
                implicit none
                integer :: v(3), n
                v(1) = 1
                n = 4
                print *, 'before'
                call s(v, n)
                print *, 'after'
            contains
                subroutine s(a, n)
                    integer, intent(in) :: n
                    integer :: a(n)
                    print *, a
                end subroutine s
            end program p
            """;
        var (_, cppPath) = await Translate("too_large", source);

        // Act
        var run = await BuildAndRun(cppPath);

        // Assert
        run.ExitCode.ShouldNotBe(0);
        run.StandardError.ShouldContain("f2c:");
        run.StandardOutput.ShouldNotContain("after");
        run.StandardOutput.ShouldContain("before");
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
        return dir?.FullName ?? throw new DirectoryNotFoundException("runtime/f2c not found");
    }
}
