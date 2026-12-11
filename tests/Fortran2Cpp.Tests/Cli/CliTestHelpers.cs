using Fortran2Cpp.Cli;
using Fortran2Cpp.Cli.Options;
using Fortran2Cpp.Cli.Output;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.Cli;

/// <summary>The tool's exit codes from <c>docs/decisions.md</c>, CLI #1. Tests take them from the specification, not from the code.</summary>
internal static class ExpectedExitCode
{
    public const int Success = 0;
    public const int IncorrectUse = 1;
    public const int TranslationFailed = 2;
    public const int VerificationFailed = 3;
    public const int BuildFailed = 4;
    public const int Timeout = 5;
}

/// <summary>The result of one tool call: the exit code and what was written to stdout and stderr.</summary>
internal sealed record CliRunResult(int ExitCode, string Stdout, string Stderr)
{
    public string AllOutput => Stdout + Stderr;
}

internal static class CliTestHelpers
{
    public static readonly string RepoRoot = FindRepoRoot();

    /// <summary>
    /// The whole <c>samples/free-form/</c> corpus (acceptance criterion #52): every <c>.f90</c> file and every sample
    /// folder with a <c>main.f90</c>. The list is read from the folder, so a new sample joins the tests on its own.
    /// </summary>
    public static TheoryData<string> FreeFormSamples()
    {
        var root = Path.Combine(RepoRoot, "samples", "free-form");
        var files = Directory.GetFiles(root, "*.f90").Select(Path.GetFileName);
        var folders = Directory.GetDirectories(root)
            .Where(dir => File.Exists(Path.Combine(dir, "main.f90")))
            .Select(Path.GetFileName);

        return new(files.Concat(folders).Order(StringComparer.Ordinal).Cast<string>());
    }

    /// <summary>
    /// How many times verification runs a sample (CLI #5): once for every <c>.txt</c> in the sample's <c>inputs/</c> folder,
    /// and once (empty stdin) for a file or an empty <c>inputs/</c>.
    /// </summary>
    public static int ExpectedRunCount(string sample)
    {
        var inputs = Path.Combine(Sample(sample), "inputs");
        var count = Directory.Exists(inputs) ? Directory.GetFiles(inputs, "*.txt").Length : 0;
        return Math.Max(count, 1);
    }

    public static string Sample(string relativePath) =>
        Path.Combine(RepoRoot, "samples", "free-form", relativePath);

    public static string Negative(string fileName) =>
        Path.Combine(RepoRoot, "samples", "negative", fileName);

    // type_mismatch.f90 is no longer a negative sample: integer → logical is allowed
    // (PR #54), so it translates without an error. It is excluded as in NegativeSamplesTests.
    private const string AllowedLegacySample = "type_mismatch.f90";

    public static TheoryData<string> NegativeSamples() =>
        new(Directory.GetFiles(Path.Combine(RepoRoot, "samples", "negative"), "*.f90")
            .Select(Path.GetFileName)
            .Where(name => name != AllowedLegacySample)
            .Order(StringComparer.Ordinal)
            .Cast<string>());

    /// <summary>Runs the tool in the same process, with its own stdout and stderr, like <c>Program.cs</c>.</summary>
    public static async Task<CliRunResult> Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await CliApp.StartCli(args, stdout, stderr);

        return new CliRunResult(exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>Runs convert with an injected AI suggester, without depending on an Ollama process.</summary>
    public static async Task<CliRunResult> RunWithAiNameSuggester(
        Func<AiSettings, INameSuggester?> factory, params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exitCode = await CliApp.StartCli(args, stdout, stderr, aiNameSuggesterFactory: factory);
        return new CliRunResult(exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>Runs the tool with a given cache folder, so <c>cache</c> command tests never touch the real cache.</summary>
    public static async Task<CliRunResult> RunWithCacheDirectory(string cacheDirectory, params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exitCode = await CliApp.StartCli(args, stdout, stderr, aiCacheDirectory: cacheDirectory);
        return new CliRunResult(exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>The same as <see cref="Run"/>, but with a given terminal state (for <c>--style auto</c>).</summary>
    public static async Task<CliRunResult> RunOn(TerminalInfo terminal, params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await CliApp.StartCli(args, stdout, stderr, terminal);

        return new CliRunResult(exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>#39: user errors are printed as a message, without a stack trace.</summary>
    public static void ShouldNotContainStackTrace(this CliRunResult result)
    {
        result.AllOutput.ShouldNotContain("   at ");
        result.AllOutput.ShouldNotContain("Exception");
    }

    public static int CountOf(this string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    /// <summary>Copies a sample file or folder into <paramref name="destinationDirectory"/>, so the test does not touch <c>samples/</c>.</summary>
    public static string CopySample(string relativePath, string destinationDirectory, string? newName = null)
    {
        var source = Sample(relativePath);
        var destination = Path.Combine(destinationDirectory, newName ?? Path.GetFileName(source));

        if (File.Exists(source))
        {
            Directory.CreateDirectory(destinationDirectory);
            File.Copy(source, destination);
            return destination;
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        return destination;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "samples", "free-form")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found (samples/free-form).");
    }
}
