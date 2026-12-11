using CliWrap.Buffered;
using Fortran2Cpp.Core.CodeGen.Generation;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Core.Semantics;
using Fortran2Cpp.Tests.CodeGen;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit has its own class with the same name
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;

namespace Fortran2Cpp.Tests.EndToEnd;

/// <summary>
/// Acceptance criteria of issues #14 (<c>01_hello</c>, <c>02_aritmetika</c>, <c>07_tipovi</c>,
/// <c>15_pravougaonik</c>), #15 (<c>03_if</c>, <c>06_logika</c>, <c>13_veliko_malo</c>, <c>14_zbir</c>), #16
/// (<c>08_nizovi</c>) and #17 (<c>09</c>–<c>12</c>):
/// samples translated from a hand-made AST (<see cref="Phase1Samples"/>) go through the Verifier with
/// the result <c>Match</c> for every input: the same output and the same exit code as gfortran.
/// In addition, the DO loop edge cases from #15 (<see cref="Phase1Samples.DoLoopCases"/>).
/// They need gfortran and g++.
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
    /// The Fortran side is the real sample from <c>samples/free-form/</c>, and the C++ side is the CodeGenerator output
    /// for the hand-made AST of the same sample. A sample folder (<c>15_pravougaonik/</c>) runs for every
    /// input from <c>inputs/</c>, the others once, without input (decisions.md, samples #2).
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
    /// Keeps the test above from passing vacuously for 15_pravougaonik: the criterion requires both inputs.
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
    /// Keeps the test above from passing vacuously for 14_zbir: the criterion from #15 requires both inputs.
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
    /// Issue #15: Fortran computes the trip count of a DO loop in advance (<c>max((end - start + step) / step, 0)</c>),
    /// and the variable after the loop has the value "one step further". Every case is a small program
    /// (negative step, empty loop, a lower bound other than 1, bounds the body changes, a step
    /// that does not hit the end, a step from a variable, EXIT, CYCLE, nested loops, DO without control), and
    /// the translation must print the same as gfortran.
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
    /// <see cref="Phase1Samples.RealBounds"/>: REAL bounds and step with an INTEGER loop variable are converted
    /// to the variable's type by truncation, as in gfortran. Each of the three truncations (step <c>r</c>, start 1.9,
    /// end 4.9) gives an F2C4001 Warning, like truncation in an assignment.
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
    /// <see cref="Phase1Samples.KonverzijeSource"/>: assignments with type conversion (contract #11, decision from
    /// 2026-12-02 #6–#8). Checks that <c>static_cast</c> (truncation toward zero, narrowing double → real,
    /// widening a REAL(4) literal) and int ↔ logical without a cast give the same output as gfortran.
    /// The only expected diagnostic is F2C4001 for the two assignments that truncate decimals.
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
    /// Issue #16: small programs with arrays (<see cref="Phase1Samples.ArrayCases"/>): printing a 2D array by columns,
    /// lower bounds 0 and -1, a string array and a scalar initializer. The Verifier build is Debug, so a wrong
    /// lower bound fails the bounds check in the runtime.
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
    /// <c>integer :: v(3) = [1]</c>, <c>= [1, 2]</c> and <c>= [1, 2, 3, 4]</c>. A list with one value must not
    /// fill the whole array. The analyzer does not check the number of values, so in a
    /// Debug build the runtime catches it, like a bounds check: a message on stderr and a stop, without printing the array.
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
    /// <see cref="Phase1Samples.ReadArrays"/>: <c>READ</c> of a whole 2D array fills it by columns, and <c>READ</c> into an
    /// element writes at the position given by the lower bound.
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
        return dir?.FullName ?? throw new DirectoryNotFoundException("runtime/f2c not found");
    }
}
