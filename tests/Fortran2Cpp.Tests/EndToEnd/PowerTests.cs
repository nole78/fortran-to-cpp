using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit has its own class with the same name
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;

namespace Fortran2Cpp.Tests.EndToEnd;

/// <summary>
/// The <c>**</c> operator through the whole chain (parser, analyzer, CodeGen) against gfortran: an integer exponent goes to
/// <c>ipow</c>, a real one to <c>rpow</c> (runtime decisions #10), and mixed types are reduced to the promoted type
/// (contract #11). Every case is a small program whose translation must print the same as gfortran.
/// They need gfortran and g++.
/// </summary>
[Trait("Category", "E2E")]
public sealed class PowerTests : IDisposable
{
    private static readonly TimeSpan EnoughTime = TimeSpan.FromSeconds(30);
    private static readonly string RepoRoot = FindRepoRoot();

    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c pow ").FullName;
    private readonly DiagnosticBag _diagnostics = new();

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    private static readonly Dictionary<string, string> Cases = new()
    {
        // REAL ** REAL: rpow (ipow would give 1.0 instead of 1.41421354)
        ["real_real"] = """
            program p
              real :: x
              x = 2.0 ** 0.5
              print *, x
              print *, 2.0 ** 0.5
            end program p
            """,
        // INTEGER ** INTEGER: ipow, an INTEGER result
        ["int_int"] = """
            program p
              integer :: i
              i = 2 ** 10
              print *, i
              print *, 2 ** 10, 2 ** (-1)
            end program p
            """,
        // DOUBLE ** DOUBLE: rpow in double, 17 digits
        ["double_double"] = """
            program p
              double precision :: d
              d = 2.0d0 ** 0.5d0
              print *, d
            end program p
            """,
        // REAL ** INTEGER with a negative base: ipow, the sign stays correct (std::pow would work too, but slower)
        ["negative_real_int"] = """
            program p
              real :: x
              x = (-8.0) ** 2
              print *, x
              print *, (-8.0) ** 3, 2.0 ** (-2)
            end program p
            """,
        // INTEGER ** REAL: the base is converted to REAL
        ["int_real"] = """
            program p
              integer :: i
              real :: x
              i = 2
              x = i ** 0.5
              print *, x
            end program p
            """,
        // DOUBLE ** REAL: the exponent is converted to DOUBLE (0.1 as REAL then widened, as in gfortran)
        ["double_real"] = """
            program p
              double precision :: d
              d = 2.0d0 ** 0.1
              print *, d
            end program p
            """,
        // REAL ** DOUBLE: the base is converted to DOUBLE
        ["real_double"] = """
            program p
              real :: x
              x = 3.0
              print *, x ** 0.5d0
            end program p
            """,
    };

    public static TheoryData<string> CaseNames() => new(Cases.Keys);

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task VerifyMigration_PowerCase_ShouldMatchGfortran(string caseName)
    {
        // Arrange
        var fortranPath = Path.Combine(_workDir, caseName + ".f90");
        var cppPath = Path.Combine(_workDir, caseName + ".cpp");
        await File.WriteAllTextAsync(fortranPath, Cases[caseName]);

        var transpiled = Fortran2Cpp.Core.Transpiler.Run(fortranPath);
        transpiled.Diagnostics.ShouldBeEmpty();
        var cpp = transpiled.Cpp.ShouldNotBeNull();
        await File.WriteAllTextAsync(cppPath, cpp);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, []);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match);
        _diagnostics.ShouldBeEmpty();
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
