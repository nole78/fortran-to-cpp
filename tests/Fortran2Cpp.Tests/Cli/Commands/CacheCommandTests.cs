using Shouldly;
using static Fortran2Cpp.Tests.Cli.CliTestHelpers;

namespace Fortran2Cpp.Tests.Cli.Commands;

/// <summary>
/// <c>cache info</c> and <c>cache clear</c> (decisions.md, "The <c>cache</c> command"): the path, the number of entries and the size, and deleting
/// only <c>*.json</c> entries directly in the cache folder. An empty or missing cache is a success. Every test works on a
/// temporary folder, never on the real cache.
/// </summary>
public sealed class CacheCommandTests : IDisposable
{
    private readonly string _cache = Directory.CreateTempSubdirectory("f2c cache ").FullName;

    public void Dispose() => Directory.Delete(_cache, recursive: true);

    private string Entry(string name, int bytes)
    {
        var path = Path.Combine(_cache, name);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [Fact]
    public async Task CacheInfo_WithEntries_ShouldShowPathCountAndSize()
    {
        // Arrange
        Entry("a.json", 100);
        Entry("b.json", 200);

        // Act
        var result = await RunWithCacheDirectory(_cache, "cache", "info");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldContain(_cache);
        result.Stdout.ShouldContain("Entries: 2 (300 B)");
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task CacheInfo_MissingDirectory_ShouldReportEmptyAndNotCreateIt()
    {
        // Arrange
        var missing = Path.Combine(_cache, "nema");

        // Act
        var result = await RunWithCacheDirectory(missing, "cache", "info");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldContain("Entries: 0 (0 B)");
        Directory.Exists(missing).ShouldBeFalse();
    }

    [Fact]
    public async Task CacheClear_WithEntries_ShouldDeleteThemAndReportCount()
    {
        // Arrange
        var a = Entry("a.json", 100);
        var b = Entry("b.json", 200);

        // Act
        var result = await RunWithCacheDirectory(_cache, "cache", "clear");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldContain("Deleted 2 entries (300 B)");
        File.Exists(a).ShouldBeFalse();
        File.Exists(b).ShouldBeFalse();
    }

    /// <summary>Only cache entries are deleted: <c>*.json</c> directly in the folder.</summary>
    [Fact]
    public async Task CacheClear_OtherFilesAndSubfolders_ShouldStay()
    {
        // Arrange
        Entry("a.json", 10);
        var other = Entry("beleska.txt", 10);
        var sub = Directory.CreateDirectory(Path.Combine(_cache, "sub")).FullName;
        var nested = Path.Combine(sub, "c.json");
        File.WriteAllText(nested, "{}");

        // Act
        var result = await RunWithCacheDirectory(_cache, "cache", "clear");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldContain("Deleted 1 entry (");
        File.Exists(other).ShouldBeTrue();
        File.Exists(nested).ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]   // empty folder
    [InlineData(true)]    // the folder does not exist
    public async Task CacheClear_EmptyOrMissing_ShouldSucceedWithMessage(bool missing)
    {
        // Arrange
        var folder = missing ? Path.Combine(_cache, "nema") : _cache;

        // Act
        var result = await RunWithCacheDirectory(folder, "cache", "clear");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldContain("AI cache is empty");
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Cache_WithoutSubcommand_ShouldBeIncorrectUse()
    {
        // Act
        var result = await RunWithCacheDirectory(_cache, "cache");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
    }
}
