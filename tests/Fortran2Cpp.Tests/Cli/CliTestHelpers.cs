using Fortran2Cpp.Cli;
using Fortran2Cpp.Cli.Options;
using Fortran2Cpp.Cli.Output;
using Fortran2Cpp.Core.Semantics;
using Shouldly;

namespace Fortran2Cpp.Tests.Cli;

/// <summary>Izlazni kodovi alata iz <c>docs/odluke.md</c>, CLI #1. Testovi ih ne uzimaju iz koda, nego iz specifikacije.</summary>
internal static class ExpectedExitCode
{
    public const int Success = 0;
    public const int IncorrectUse = 1;
    public const int TranslationFailed = 2;
    public const int VerificationFailed = 3;
    public const int BuildFailed = 4;
    public const int Timeout = 5;
}

/// <summary>Izlaz jednog poziva alata: izlazni kod i ono što je napisano na stdout i stderr.</summary>
internal sealed record CliRunResult(int ExitCode, string Stdout, string Stderr)
{
    public string AllOutput => Stdout + Stderr;
}

internal static class CliTestHelpers
{
    public static readonly string RepoRoot = FindRepoRoot();

    /// <summary>Uzorci koje CodeGen na <c>main</c> podržava (kriterijumi #14, #15 i #16), kriterijum prihvatanja #39.</summary>
    public static TheoryData<string> SupportedSamples() =>
    [
        "01_hello.f90",
        "02_aritmetika.f90",
        "03_if.f90",
        "06_logika.f90",
        "07_tipovi.f90",
        "08_nizovi.f90",
        "13_veliko_malo.f90",
        "14_zbir",
        "15_pravougaonik",
    ];

    public static string Sample(string relativePath) =>
        Path.Combine(RepoRoot, "samples", "free-form", relativePath);

    public static string Negative(string fileName) =>
        Path.Combine(RepoRoot, "samples", "negative", fileName);

    // type_mismatch.f90 više nije negativan uzorak: integer → logical je dozvoljen
    // (PR #54), pa se prevodi bez greške. Izuzet je kao u NegativeSamplesTests.
    private const string AllowedLegacySample = "type_mismatch.f90";

    public static TheoryData<string> NegativeSamples() =>
        new(Directory.GetFiles(Path.Combine(RepoRoot, "samples", "negative"), "*.f90")
            .Select(Path.GetFileName)
            .Where(name => name != AllowedLegacySample)
            .Order(StringComparer.Ordinal)
            .Cast<string>());

    /// <summary>Pokreće alat u istom procesu, sa svojim stdout i stderr, kao <c>Program.cs</c>.</summary>
    public static async Task<CliRunResult> Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await CliApp.StartCli(args, stdout, stderr);

        return new CliRunResult(exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>Pokreće convert sa ubrizganim AI predlagačem, bez zavisnosti od Ollama procesa.</summary>
    public static async Task<CliRunResult> RunWithAiNameSuggester(
        Func<AiSettings, INameSuggester?> factory, params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exitCode = await CliApp.StartCli(args, stdout, stderr, aiNameSuggesterFactory: factory);
        return new CliRunResult(exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>Isto što <see cref="Run"/>, ali sa zadatim stanjem terminala (za <c>--style auto</c>).</summary>
    public static async Task<CliRunResult> RunOn(TerminalInfo terminal, params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await CliApp.StartCli(args, stdout, stderr, terminal);

        return new CliRunResult(exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>#39: greške korisnika se ispisuju kao poruka, bez stack trace-a.</summary>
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

    /// <summary>Kopira fajl ili folder uzorka u <paramref name="destinationDirectory"/>, da test ne dira <c>samples/</c>.</summary>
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
        return dir?.FullName ?? throw new DirectoryNotFoundException("Nije nađen koren repozitorijuma (samples/free-form).");
    }
}
