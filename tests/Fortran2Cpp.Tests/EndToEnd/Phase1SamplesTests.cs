using CliWrap.Buffered;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Fortran2Cpp.Tests.CodeGen;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit ima svoju klasu istog imena
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;

namespace Fortran2Cpp.Tests.EndToEnd;

/// <summary>
/// Kriterijumi prihvatanja issue-a #14 (<c>01_hello</c>, <c>02_aritmetika</c>, <c>07_tipovi</c>,
/// <c>15_pravougaonik</c>), #15 (<c>03_if</c>, <c>06_logika</c>, <c>13_veliko_malo</c>, <c>14_zbir</c>) i #16
/// (<c>08_nizovi</c>) i #17 (<c>09</c>–<c>12</c>):
/// uzorci prevedeni iz ručno napravljenog AST-a (<see cref="Phase1Samples"/>) prolaze kroz Verifier sa
/// rezultatom <c>Match</c> za svaki ulaz: isti izlaz i isti izlazni kod kao gfortran.
/// Uz to, granični slučajevi DO petlje iz #15 (<see cref="Phase1Samples.DoLoopCases"/>).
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
        var cpp = new CodeGenerator(_diagnostics, sample.Model, sample.Unit, CppNameMap.Build(sample.Model)).Generate();
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();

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
    /// Čuva test iznad od toga da 14_zbir prođe naprazno: kriterijum iz #15 traži oba ulaza.
    /// </summary>
    [Fact]
    public void SampleFiles_Zbir_ShouldHaveBothInputs()
    {
        // Arrange
        const string sampleName = "14_zbir";

        // Act
        var (_, inputs) = SampleFiles(sampleName);

        // Assert
        inputs.Select(Path.GetFileName).ShouldBe(["01_tipican.txt", "02_los_unos.txt"]);
    }

    public static TheoryData<string> DoLoopCaseNames() =>
        new(Phase1Samples.DoLoopCases().Select(c => c.Name));

    /// <summary>
    /// Issue #15: Fortran računa broj prolaza DO petlje unapred (<c>max((kraj - start + korak) / korak, 0)</c>),
    /// a promenljiva posle petlje ima vrednost "jedan korak dalje". Svaki slučaj je mali program
    /// (negativan korak, prazna petlja, donja granica različita od 1, granice koje telo menja, korak
    /// koji ne pogađa kraj, korak iz promenljive, EXIT, CYCLE, ugnježdene petlje, DO bez kontrole), a
    /// prevod mora da ispiše isto što i gfortran.
    /// </summary>
    [Theory]
    [MemberData(nameof(DoLoopCaseNames))]
    public async Task VerifyMigration_DoLoopCase_ShouldMatchGfortran(string caseName)
    {
        // Arrange
        var doLoopCase = Phase1Samples.DoLoopCases().Single(c => c.Name == caseName);
        var cpp = new CodeGenerator(_diagnostics, doLoopCase.Ast.Model, doLoopCase.Ast.Unit, CppNameMap.Build(doLoopCase.Ast.Model)).Generate();
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();

        var fortranPath = Path.Combine(_workDir, caseName + ".f90");
        var cppPath = Path.Combine(_workDir, caseName + ".cpp");
        await File.WriteAllTextAsync(fortranPath, doLoopCase.Source);
        await File.WriteAllTextAsync(cppPath, cpp);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, []);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match);
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <see cref="Phase1Samples.RealBounds"/>: REAL granice i korak uz INTEGER promenljivu petlje se pretvaraju
    /// u tip promenljive odsecanjem, kao u gfortranu. Svako od tri odsecanja (korak <c>r</c>, start 1.9,
    /// kraj 4.9) daje F2C4001 Warning, kao i odsecanje u dodeli.
    /// </summary>
    [Fact]
    public async Task VerifyMigration_DoLoopRealBounds_ShouldTruncateLikeGfortran()
    {
        // Arrange
        var doLoopCase = Phase1Samples.RealBounds();
        var cpp = new CodeGenerator(_diagnostics, doLoopCase.Ast.Model, doLoopCase.Ast.Unit, CppNameMap.Build(doLoopCase.Ast.Model)).Generate();
        _diagnostics.Select(d => (d.Code, d.Severity)).ShouldBe(
        [
            (DiagnosticCodes.LossyConversion, Severity.Warning),
            (DiagnosticCodes.LossyConversion, Severity.Warning),
            (DiagnosticCodes.LossyConversion, Severity.Warning),
        ], ignoreOrder: true);
        cpp.ShouldNotBeNull();

        var fortranPath = Path.Combine(_workDir, doLoopCase.Name + ".f90");
        var cppPath = Path.Combine(_workDir, doLoopCase.Name + ".cpp");
        await File.WriteAllTextAsync(fortranPath, doLoopCase.Source);
        await File.WriteAllTextAsync(cppPath, cpp);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, []);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match);
        _diagnostics.Count.ShouldBe(3);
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
        var cpp = new CodeGenerator(_diagnostics, sample.Model, sample.Unit, CppNameMap.Build(sample.Model)).Generate();
        _diagnostics.Select(d => (d.Code, d.Severity)).ShouldBe(
        [
            (DiagnosticCodes.LossyConversion, Severity.Warning),
            (DiagnosticCodes.LossyConversion, Severity.Warning),
        ]);
        cpp.ShouldNotBeNull();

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

    public static TheoryData<string> ArrayCaseNames() =>
        new(Phase1Samples.ArrayCases().Select(c => c.Name));

    /// <summary>
    /// Issue #16: mali programi sa nizovima (<see cref="Phase1Samples.ArrayCases"/>): ispis 2D niza po kolonama,
    /// donje granice 0 i -1, niz stringova i skalarni inicijalizator. Verifier build je Debug, pa pogrešna
    /// donja granica pada na proveri granica u runtime-u.
    /// </summary>
    [Theory]
    [MemberData(nameof(ArrayCaseNames))]
    public async Task VerifyMigration_ArrayCase_ShouldMatchGfortran(string caseName)
    {
        // Arrange
        var arrayCase = Phase1Samples.ArrayCases().Single(c => c.Name == caseName);
        var cpp = new CodeGenerator(_diagnostics, arrayCase.Ast.Model, arrayCase.Ast.Unit, CppNameMap.Build(arrayCase.Ast.Model)).Generate();
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();

        var fortranPath = Path.Combine(_workDir, caseName + ".f90");
        var cppPath = Path.Combine(_workDir, caseName + ".cpp");
        await File.WriteAllTextAsync(fortranPath, arrayCase.Source);
        await File.WriteAllTextAsync(cppPath, cpp);

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, []);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match);
        _diagnostics.ShouldBeEmpty();
    }

    /// <summary>
    /// <c>integer :: v(3) = [1]</c>, <c>= [1, 2]</c> i <c>= [1, 2, 3, 4]</c>. Spisak sa jednom vrednošću ne sme da
    /// popuni ceo niz. Analizator broj vrednosti ne proverava, pa ga u
    /// Debug build-u hvata runtime, kao proveru granica: poruka na stderr i prekid, bez ispisa niza.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Run_ArrayConstructorWithWrongCount_ShouldAbortWithMessage(int values)
    {
        // Arrange
        var sample = Phase1Samples.ConstructorOfLength(values);
        var cpp = new CodeGenerator(_diagnostics, sample.Model, sample.Unit, CppNameMap.Build(sample.Model)).Generate();
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();
        var cppPath = Path.Combine(_workDir, "count.cpp");
        var program = Path.Combine(_workDir, "count");
        await File.WriteAllTextAsync(cppPath, cpp);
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
        run.StandardOutput.ShouldBeEmpty();
    }

    /// <summary>
    /// <see cref="Phase1Samples.ReadArrays"/>: <c>READ</c> celog 2D niza puni ga po kolonama, a <c>READ</c> u
    /// element upisuje na mesto po donjoj granici.
    /// </summary>
    [Fact]
    public async Task VerifyMigration_ReadIntoArrays_ShouldMatchGfortran()
    {
        // Arrange
        var readCase = Phase1Samples.ReadArrays();
        var cpp = new CodeGenerator(_diagnostics, readCase.Ast.Model, readCase.Ast.Unit, CppNameMap.Build(readCase.Ast.Model)).Generate();
        _diagnostics.ShouldBeEmpty();
        cpp.ShouldNotBeNull();

        var fortranPath = Path.Combine(_workDir, readCase.Name + ".f90");
        var cppPath = Path.Combine(_workDir, readCase.Name + ".cpp");
        var inputPath = Path.Combine(_workDir, readCase.Name + ".txt");
        await File.WriteAllTextAsync(fortranPath, readCase.Source);
        await File.WriteAllTextAsync(cppPath, cpp);
        await File.WriteAllTextAsync(inputPath, "1 2 3\n4\n7 8\n1 9\n");

        // Act
        var results = await CreateVerifier().VerifyMigration(fortranPath, cppPath, [inputPath]);

        // Assert
        results.ShouldHaveSingleItem().Result.ShouldBe(VerificationResult.Match);
        _diagnostics.ShouldBeEmpty();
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
