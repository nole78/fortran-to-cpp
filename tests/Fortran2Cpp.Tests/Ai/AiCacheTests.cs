using Fortran2Cpp.Ai;
using Shouldly;
using Xunit;

namespace Fortran2Cpp.Tests.Ai;

/// <summary>
/// <c>AiCache</c> (decisions.md, "The <c>cache</c> command"): the same folder <c>convert --ai-names</c> uses, and a file that
/// cannot be deleted is reported while the others are deleted.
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

    /// <summary>A folder without write permission: the entry cannot be deleted, so it goes into <c>Failed</c>, and nothing is thrown.</summary>
    [Fact]
    public void Clear_ReadOnlyFolder_ShouldReportFailedFile()
    {
        if (OperatingSystem.IsWindows()) return;   // folder permissions are set this way only on Unix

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
