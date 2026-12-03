using Fortran2Cpp.Core.CodeGen;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Tests.CodeGen;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit ima svoju klasu istog imena
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;

namespace Fortran2Cpp.Tests.EndToEnd;

/// <summary>
/// Kriterijum prihvatanja issue-a #14: uzorci <c>01_hello</c>, <c>02_aritmetika</c>, <c>07_tipovi</c> i
/// <c>15_pravougaonik</c> (oba ulaza), prevedeni iz ručno napravljenog AST-a (<see cref="Phase1Samples"/>),
/// prolaze kroz Verifier sa rezultatom <c>Match</c>: isti izlaz i isti izlazni kod kao gfortran.
/// Traže gfortran i g++.
/// </summary>
[Trait("Category", "E2E")]
public sealed class Phase1SamplesTests : IDisposable
{
    private static readonly TimeSpan EnoughTime = TimeSpan.FromSeconds(30);
    private static readonly string RepoRoot = FindRepoRoot();

    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c phase1 ").FullName;
    private readonly DiagnosticBag _diagnostics = new();

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    public static TheoryData<string> SampleNames() =>
        new(Phase1Samples.All().Select(s => s.Name));

    /// <summary>
    /// Fortran strana je pravi uzorak iz <c>samples/free-form/</c>, a C++ strana je izlaz CodeGenerator-a
    /// za ručni AST istog uzorka. Uzorak sa folderom (<c>15_pravougaonik/</c>) se pokreće za svaki
    /// ulaz iz <c>inputs/</c>, ostali jednom, bez ulaza (odluke.md, samples #2).
    /// </summary>
    [Theory]
    [MemberData(nameof(SampleNames))]
    public async Task VerifyMigration_GeneratedSample_ShouldMatchGfortranForEveryInput(string sampleName)
    {
        // Arrange
        var sample = Phase1Samples.All().Single(s => s.Name == sampleName);
        var cpp = new CodeGenerator(_diagnostics, sample.Model, sample.Unit).Generate();
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeEmpty();

        var cppPath = Path.Combine(_workDir, sampleName + ".cpp");
        await File.WriteAllTextAsync(cppPath, cpp);
        var (fortranPath, inputs) = SampleFiles(sampleName);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, inputs);

        // Assert
        results.Count.ShouldBe(Math.Max(inputs.Count, 1));
        results.ShouldAllBe(r => r.Result == VerificationResult.Match);
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// Čuva gornji test od toga da 15_pravougaonik prođe naprazno: kriterijum traži oba ulaza.
    /// </summary>
    [Fact]
    public void SampleFiles_Pravougaonik_ShouldHaveBothInputs()
    {
        // Arrange
        const string sampleName = "15_pravougaonik";

        // Act
        var (_, inputs) = SampleFiles(sampleName);

        // Assert
        inputs.Select(Path.GetFileName).ShouldBe(["01_tipican.txt", "02_kraj_ulaza.txt"]);
    }

    /// <summary>
    /// <see cref="Phase1Samples.KonverzijeSource"/>: dodele sa konverzijom tipa (ugovor #11, odluka od
    /// 2026-12-02 #6–#8). Proverava da <c>static_cast</c> (odsecanje ka nuli, skraćivanje double → real,
    /// proširivanje REAL(4) literala) i int ↔ logical bez cast-a daju isti izlaz kao gfortran.
    /// Jedina očekivana dijagnostika je F2C4001 za dve dodele koje odsecaju decimale.
    /// </summary>
    [Fact]
    public async Task VerifyMigration_AssignmentConversions_ShouldMatchGfortran()
    {
        // Arrange
        var sample = Phase1Samples.Konverzije();
        var cpp = new CodeGenerator(_diagnostics, sample.Model, sample.Unit).Generate();
        _diagnostics.Select(d => (d.Code, d.Severity)).ShouldBe(
        [
            (DiagnosticCodes.LossyConversion, Severity.Warning),
            (DiagnosticCodes.LossyConversion, Severity.Warning),
        ]);
        cpp.ShouldNotBeEmpty();

        var fortranPath = Path.Combine(_workDir, "konverzije.f90");
        var cppPath = Path.Combine(_workDir, "konverzije.cpp");
        await File.WriteAllTextAsync(fortranPath, Phase1Samples.KonverzijeSource);
        await File.WriteAllTextAsync(cppPath, cpp);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, []);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match);
        _diagnostics.Count.ShouldBe(2);
    }

    private Verifier CreateVerifier() =>
        new(_diagnostics, EnoughTime, Path.Combine(RepoRoot, "runtime"), Path.Combine(_workDir, "build"));

    private static (string FortranPath, List<string> Inputs) SampleFiles(string sampleName)
    {
        var samples = Path.Combine(RepoRoot, "samples", "free-form");
        var folder = Path.Combine(samples, sampleName);
        if (!Directory.Exists(folder))
            return (Path.Combine(samples, sampleName + ".f90"), []);

        var inputs = Directory.GetFiles(Path.Combine(folder, "inputs"), "*.txt")
            .Order(StringComparer.Ordinal)
            .ToList();
        return (Path.Combine(folder, "main.f90"), inputs);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "runtime", "f2c", "runtime.hpp")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("runtime/f2c nije pronađen");
    }
}
