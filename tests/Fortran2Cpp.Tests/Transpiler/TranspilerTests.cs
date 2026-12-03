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
