using Fortran2Cpp.Core;
using Fortran2Cpp.Core.Semantics;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Transpiler;

public class TranspilerTests
{
    private sealed class FixedNameSuggester : INameSuggester
    {
        public Task<IReadOnlyDictionary<Symbol, string>> SuggestAsync(
            SemanticModel model, UnitSymbol unit, CppNameMap names, CancellationToken ct)
        {
            var n = unit.Lookup("n")!;
            IReadOnlyDictionary<Symbol, string> suggestions = new Dictionary<Symbol, string>
            {
                [n] = "counter",
            };
            return Task.FromResult(suggestions);
        }
    }

    [Fact]
    public void Hello_produces_cpp()
    {
        var result = Fortran2Cpp.Core.Transpiler.Run(SamplePath("01_hello.f90"));

        result.Diagnostics.CanGenerate.ShouldBeTrue();
        result.Cpp.ShouldNotBeNull();
        result.Cpp.ShouldContain("Print()");
    }

    /// <summary>
    /// <code>
    /// integer :: v(3) = [1, 2, 3]
    /// integer :: v(3) = (/ 1, 2, 3 /)
    /// </code>
    /// The real parser and analyzer: both constructor notations give the same declaration (#16).
    /// </summary>
    [Theory]
    [InlineData("[1, 2, 3]")]
    [InlineData("(/ 1, 2, 3 /)")]
    public void Run_ArrayConstructorInitializer_ShouldEmitValueList(string constructor)
    {
        // Arrange
        var path = Path.Combine(Path.GetTempPath(), $"f2c_{Guid.NewGuid():N}.f90");
        File.WriteAllText(path, $"program p\n    integer :: v(3) = {constructor}\n    print *, v\nend program p\n");

        try
        {
            // Act
            var result = Fortran2Cpp.Core.Transpiler.Run(path);

            // Assert
            result.Cpp.ShouldNotBeNull();
            result.Cpp.ShouldContain("Array<int, 1> v({Bounds(1, 3)}, {1, 2, 3});");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task RunAsync_AiSuggestion_ShouldApplyValidNameToGeneratedCpp()
    {
        // Arrange
        var path = Path.Combine(Path.GetTempPath(), $"f2c_{Guid.NewGuid():N}.f90");
        File.WriteAllText(path, "program p\nimplicit none\ninteger :: n\nn = 1\nend program p\n");

        try
        {
            // Act
            var result = await Fortran2Cpp.Core.Transpiler.RunAsync(path, new FixedNameSuggester());

            // Assert
            result.Cpp.ShouldNotBeNull();
            result.Cpp.ShouldContain("counter");
            result.Cpp.ShouldNotContain("int n = 0;");
            result.NameChanges.ShouldNotBeNull();
            result.NameChanges.ShouldContain(change => change.From == "n" && change.To == "counter");
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Suggests a new name only for the procedure whose unit is being processed.</summary>
    private sealed class ProcedureNameSuggester(string procedure, string newName) : INameSuggester
    {
        public Task<IReadOnlyDictionary<Symbol, string>> SuggestAsync(
            SemanticModel model, UnitSymbol unit, CppNameMap names, CancellationToken ct)
        {
            IReadOnlyDictionary<Symbol, string> suggestions = unit.Name == procedure
                ? new Dictionary<Symbol, string> { [unit] = newName }
                : new Dictionary<Symbol, string>();
            return Task.FromResult(suggestions);
        }
    }

    /// <summary>
    /// program p
    ///   print *, sq(3)
    /// contains
    ///   function sq(k)   ! no RESULT
    /// </summary>
    [Fact]
    public async Task RunAsync_AiProcedureName_ShouldRenameDefinitionCallAndResult()
    {
        // Arrange
        var path = Path.Combine(Path.GetTempPath(), $"f2c_{Guid.NewGuid():N}.f90");
        File.WriteAllText(path,
            "program p\nimplicit none\nprint *, sq(3)\ncontains\nfunction sq(k)\ninteger, intent(in) :: k\n" +
            "integer :: sq\nsq = k * k\nend function sq\nend program p\n");

        try
        {
            // Act
            var result = await Fortran2Cpp.Core.Transpiler.RunAsync(path, new ProcedureNameSuggester("sq", "square"));

            // Assert
            result.Cpp.ShouldNotBeNull();
            result.Cpp.ShouldContain("int square(const int& k)");
            result.Cpp.ShouldContain("int square = 0;");
            result.Cpp.ShouldContain("square(3)");
            result.Cpp.ShouldNotContain("sq(");
            result.Cpp.ShouldNotContain("int sq ");
            result.NameChanges.ShouldNotBeNull();
            result.NameChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                change => change.From.ShouldBe("sq"),
                change => change.To.ShouldBe("square"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string SamplePath(string name) =>
        Path.Combine(FindRepoRoot(), "samples", "free-form", name);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "samples")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found (samples folder).");
    }
}
