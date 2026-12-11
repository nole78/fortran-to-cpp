using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;
using Shouldly;
// Verify.Xunit has its own class with the same name
using Verifier = Fortran2Cpp.Verification.Verifying.Verifier;
using FortranTranspiler = Fortran2Cpp.Core.Transpiler;

namespace Fortran2Cpp.Tests.EndToEnd;

/// <summary>
/// Acceptance criterion of issue #17: the whole <c>samples/free-form/</c> goes through the Verifier, from source to
/// output (parser, semantics, CodeGen). They need gfortran and g++.
/// </summary>
[Trait("Category", "E2E")]
public sealed class FreeFormSamplesTests : IDisposable
{
    private static readonly TimeSpan EnoughTime = TimeSpan.FromSeconds(30);
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string Samples = Path.Combine(RepoRoot, "samples", "free-form");

    private readonly string _workDir = Directory.CreateTempSubdirectory("f2c free form ").FullName;
    private readonly DiagnosticBag _diagnostics = new();

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    // A sample is a .f90 file or a folder with main.f90 and inputs/
    public static TheoryData<string> SampleNames() =>
        new(Directory.GetFileSystemEntries(Samples).Select(path => Path.GetFileName(path)).Order());

    [Theory]
    [MemberData(nameof(SampleNames))]
    public async Task VerifyMigration_TranspiledSample_ShouldMatchGfortranForEveryInput(string sample)
    {
        // Arrange
        var path = Path.Combine(Samples, sample);
        var isFolder = Directory.Exists(path);
        var fortranPath = isFolder ? Path.Combine(path, "main.f90") : path;
        List<string> inputs = isFolder
            ? [.. Directory.GetFiles(Path.Combine(path, "inputs"), "*.txt").Order(StringComparer.Ordinal)]
            : [];

        var transpiled = FortranTranspiler.Run(fortranPath);
        transpiled.Cpp.ShouldNotBeNull(
            string.Join(Environment.NewLine, transpiled.Diagnostics.Select(d => d.ToString())));
        var cppPath = Path.Combine(_workDir, "sample.cpp");
        await File.WriteAllTextAsync(cppPath, transpiled.Cpp);

        var verifier = new Verifier(_diagnostics, EnoughTime, Path.Combine(RepoRoot, "runtime"),
            Path.Combine(_workDir, "build"));

        // Act
        var results = await verifier.VerifyMigration(fortranPath, cppPath, inputs);

        // Assert
        results.Count.ShouldBe(Math.Max(inputs.Count, 1));
        results.ShouldAllBe(r => r.Result == VerificationResult.Match);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "runtime", "f2c", "runtime.hpp")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("runtime/f2c not found");
    }
}
