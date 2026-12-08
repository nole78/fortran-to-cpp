using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit ima svoju klasu istog imena
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;

namespace Fortran2Cpp.Tests.EndToEnd;

/// <summary>
/// Operator <c>**</c> kroz ceo lanac (parser, analizator, CodeGen) protiv gfortrana: ceo eksponent ide u
/// <c>ipow</c>, realan u <c>rpow</c> (odluke o runtime-u #10), a mešani tipovi se svode na promovisani tip
/// (ugovor #11). Svaki slučaj je mali program čiji prevod mora da ispiše isto što i gfortran.
/// Traže gfortran i g++.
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
        // REAL ** REAL: rpow (ipow bi dao 1.0 umesto 1.41421354)
        ["real_real"] = """
            program p
              real :: x
              x = 2.0 ** 0.5
              print *, x
              print *, 2.0 ** 0.5
            end program p
            """,
        // INTEGER ** INTEGER: ipow, rezultat INTEGER
        ["int_int"] = """
            program p
              integer :: i
              i = 2 ** 10
              print *, i
              print *, 2 ** 10, 2 ** (-1)
            end program p
            """,
        // DOUBLE ** DOUBLE: rpow u double, 17 cifara
        ["double_double"] = """
            program p
              double precision :: d
              d = 2.0d0 ** 0.5d0
              print *, d
            end program p
            """,
        // REAL ** INTEGER sa negativnom osnovom: ipow, znak ostaje tačan (std::pow bi isto radio, ali sporije)
        ["negative_real_int"] = """
            program p
              real :: x
              x = (-8.0) ** 2
              print *, x
              print *, (-8.0) ** 3, 2.0 ** (-2)
            end program p
            """,
        // INTEGER ** REAL: osnova se pretvara u REAL
        ["int_real"] = """
            program p
              integer :: i
              real :: x
              i = 2
              x = i ** 0.5
              print *, x
            end program p
            """,
        // DOUBLE ** REAL: eksponent se pretvara u DOUBLE (0.1 kao REAL pa proširen, kao u gfortranu)
        ["double_real"] = """
            program p
              double precision :: d
              d = 2.0d0 ** 0.1
              print *, d
            end program p
            """,
        // REAL ** DOUBLE: osnova se pretvara u DOUBLE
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
        return dir?.FullName ?? throw new DirectoryNotFoundException("runtime/f2c nije pronađen");
    }
}
