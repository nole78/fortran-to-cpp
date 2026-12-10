using Fortran2Cpp.Ai;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Ai;

/// <summary>
/// <c>AiCache</c> (odluke.md, „Komanda <c>cache</c>”): isti folder koji koristi <c>convert --ai-names</c>, a fajl koji
/// ne može da se obriše se prijavljuje dok se ostali brišu.
/// </summary>
public sealed class AiCacheTests : IDisposable
{
    private readonly string _cache = Directory.CreateTempSubdirectory("f2c aicache ").FullName;

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(_cache, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.Delete(_cache, recursive: true);
    }

    [Fact]
    public void DefaultDirectory_ShouldBeTheFolderConvertUses()
    {
        // Act
        var convertFolder = new AiOptions().CacheDirectory;

        // Assert
        convertFolder.ShouldBe(AiCache.DefaultDirectory);
        AiCache.DefaultDirectory.ShouldEndWith(Path.Combine("fortran2cpp", "ai-cache"));
    }

    /// <summary>Folder bez prava upisa: unos ne može da se obriše, pa ide u <c>Failed</c>, a ništa se ne baca.</summary>
    [Fact]
    public void Clear_ReadOnlyFolder_ShouldReportFailedFile()
    {
        if (OperatingSystem.IsWindows()) return;   // prava na folder se ovako postavljaju samo na Unix-u

        // Arrange
        var entry = Path.Combine(_cache, "a.json");
        File.WriteAllText(entry, "{}");
        File.SetUnixFileMode(_cache, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        // Act
        var result = AiCache.Clear(_cache);

        // Assert
        result.Deleted.ShouldBe(0);
        result.Failed.ShouldHaveSingleItem().ShouldBe(entry);
        File.Exists(entry).ShouldBeTrue();
    }
}
