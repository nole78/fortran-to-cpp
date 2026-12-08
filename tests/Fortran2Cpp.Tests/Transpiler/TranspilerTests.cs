using Fortran2Cpp.Core;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Transpiler;

public class TranspilerTests
{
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
    /// Pravi parser i analizator: oba zapisa konstruktora daju istu deklaraciju (#16).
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

    private static string SamplePath(string name) =>
        Path.Combine(FindRepoRoot(), "samples", "free-form", name);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "samples")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Nije nađen koren repozitorijuma (folder samples).");
    }
}
