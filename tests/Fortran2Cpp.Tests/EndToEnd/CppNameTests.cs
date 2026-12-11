using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit has its own class with the same name
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;
using FortranTranspiler = Fortran2Cpp.Core.Transpiler;

namespace Fortran2Cpp.Tests.EndToEnd;

/// <summary>
/// Issue #75 (and the remaining items of #66): CodeGen writes names from <c>CppNameMap</c>, and the temporary variables
/// of a <c>DO</c> loop get unique names (<c>i_stop</c>, <c>i_stop2</c>), so there is no block around the loop.
/// The whole path from the Fortran source (<c>Transpiler</c>) to the Verifier; the output must be the same as gfortran's.
/// They need gfortran and g++.
/// </summary>
[Trait("Category", "E2E")]
public sealed class CppNameTests : IDisposable
{
    private static readonly TimeSpan EnoughTime = TimeSpan.FromSeconds(30);
    private static readonly string RepoRoot = FindRepoRoot();

    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c names ").FullName;
    private readonly DiagnosticBag _diagnostics = new();

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    private static readonly Dictionary<string, string> Cases = new()
    {
        // Fortran has no reserved words: all of these are valid names, and C++ keywords
        ["cpp_keywords"] = """
            program p
                implicit none
                integer :: new, class, int, delete
                new = 1
                class = 2
                int = new + class
                call show(int, delete)
                print *, new, class, int, delete
            contains
                subroutine show(this, auto)
                    integer, intent(in) :: this
                    integer, intent(out) :: auto
                    auto = this * 10
                    print *, this
                end subroutine show
            end program p
            """,
        // Two loops whose end reads the loop variable: both temporary variables are in the same scope
        ["two_loops_same_variable"] = """
            program p
                implicit none
                integer :: i, n
                i = 3
                n = 0
                do i = 1, i + 5
                    n = n + 1
                end do
                print *, n, i
                do i = 1, i - 4, 2
                    n = n + 1
                end do
                print *, n, i
            end program p
            """,
        // The name CodeGen would choose is already used by a Fortran variable
        ["temporary_name_declared"] = """
            program p
                implicit none
                integer :: i, i_stop, n
                i_stop = 100
                i = 2
                n = 0
                do i = 1, i * 3
                    n = n + i_stop
                end do
                print *, n, i, i_stop
            end program p
            """,
        // A REAL loop that needs both x_step and x_stop
        ["real_step_and_stop"] = """
            program p
                implicit none
                real :: x, s
                integer :: n
                x = 1.0
                s = 0.5
                n = 0
                do x = 0.0, x + 1.0, s
                    s = 10.0
                    n = n + 1
                end do
                print *, n, x, s
            end program p
            """,
        // middle has its own a and a_host, and passes the host a to the procedure inner
        ["host_alias_taken"] = """
            program p
                implicit none
                integer :: a
                a = 1
                call middle()
                print *, a
            contains
                subroutine middle()
                    integer :: a, a_host
                    a = 5
                    a_host = 7
                    call inner()
                    print *, a, a_host
                end subroutine middle
                subroutine inner()
                    a = a + 1
                end subroutine inner
            end program p
            """,
        // Procedures whose names are C++ keywords; delete_ is already used by a variable (decisions.md, "Procedure names in CppNameMap" #1)
        ["cpp_keyword_procedures"] = """
            program p
                implicit none
                integer :: delete_, x
                delete_ = 4
                x = new(3)
                call delete(x)
                print *, x, delete_, template(2), class(1)
            contains
                function class(k)
                    integer, intent(in) :: k
                    integer :: class
                    class = k - 50
                end function class
                function new(k)
                    integer, intent(in) :: k
                    integer :: new
                    new = k * 2
                end function new
                subroutine delete(v)
                    integer :: v
                    v = v + 1
                end subroutine delete
                function template(k) result(r)
                    integer, intent(in) :: k
                    integer :: r
                    r = k + 100
                end function template
            end program p
            """,
        // A procedure with a runtime name: without renaming, x ** 1.5 would call it instead of the runtime function rpow
        ["runtime_name_procedure"] = """
            program p
                implicit none
                real :: x
                x = 4.0
                print *, x ** 1.5, rpow(x)
            contains
                function rpow(a)
                    real, intent(in) :: a
                    real :: rpow
                    rpow = a + 1.0
                end function rpow
            end program p
            """,
    };

    public static TheoryData<string> CaseNames() => new(Cases.Keys.ToArray());

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task VerifyMigration_NameCase_ShouldMatchGfortran(string caseName)
    {
        // Arrange
        var (fortranPath, cppPath, _) = await Translate(caseName, Cases[caseName]);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, []);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match,
            string.Join(Environment.NewLine, _diagnostics.Select(d => d.ToString())));
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>A keyword as a variable and parameter name gets the name from the map (<c>new_</c>, <c>this_</c>).</summary>
    [Fact]
    public async Task Translate_CppKeywordNames_ShouldUseNamesFromMap()
    {
        // Act
        var (_, _, cpp) = await Translate("keywords", Cases["cpp_keywords"]);

        // Assert
        cpp.ShouldContain("int new_ = 0;");
        cpp.ShouldContain("int_ = new_ + class_;");
        cpp.ShouldContain("void show(const int& this_, int& auto_)");
        cpp.ShouldNotContain("int new ");
    }

    /// <summary>
    /// A procedure named after a keyword gets the name from the map in the prototype, the definition and the call; the result of a function
    /// without <c>RESULT</c> is named like the function, and the taken <c>delete_</c> gives <c>delete_2</c>.
    /// </summary>
    [Fact]
    public async Task Translate_CppKeywordProcedureNames_ShouldUseNamesFromMapAtDefinitionAndCall()
    {
        // Act
        var (_, _, cpp) = await Translate("keyword_procedures", Cases["cpp_keyword_procedures"]);

        // Assert
        cpp.ShouldContain("int new_(const int& k)");
        cpp.ShouldContain("int new_ = 0;");
        cpp.ShouldContain("x = new_(3);");
        cpp.ShouldContain("void delete_2(int& v)");
        cpp.ShouldContain("delete_2(x);");
        cpp.ShouldContain("template_(2)");
        cpp.ShouldContain("int class_(const int& k)");
        cpp.ShouldContain("class_(1)");
        cpp.ShouldNotContain("delete(");
    }

    /// <summary>The second loop gets <c>i_stop2</c>, and neither has a <c>{ }</c> block around it.</summary>
    [Fact]
    public async Task Translate_TwoLoopsSameVariable_ShouldNumberTemporaryWithoutBlock()
    {
        // Act
        var (_, _, cpp) = await Translate("two_loops", Cases["two_loops_same_variable"]);

        // Assert
        // One tab: the temporary variable is in the body of main, not in a block around the loop
        cpp.ShouldContain("\n\tint i_stop = i + 5;\n\tfor (i = 1; i <= i_stop; i++)");
        cpp.ShouldContain("\n\tint i_stop2 = i - 4;\n\tfor (i = 1; i <= i_stop2; i += 2)");
    }

    private async Task<(string Fortran, string CppPath, string Cpp)> Translate(string name, string source)
    {
        var fortranPath = Path.Combine(_workDir, name + ".f90");
        await File.WriteAllTextAsync(fortranPath, source + "\n");

        var result = FortranTranspiler.Run(fortranPath);
        result.Cpp.ShouldNotBeNull(string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.ToString())));

        var cppPath = Path.Combine(_workDir, name + ".cpp");
        await File.WriteAllTextAsync(cppPath, result.Cpp);
        return (fortranPath, cppPath, result.Cpp);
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
