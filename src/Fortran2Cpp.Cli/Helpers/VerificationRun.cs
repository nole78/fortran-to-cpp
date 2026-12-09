using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Cli.Options;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Report;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Cli.Helpers;

/// <summary>
/// Provera prevoda koju dele <c>verify</c> i <c>convert</c>: izbor ulaza (CLI #5), provera alata (#6),
/// privremeni folder (#7), <c>Verifier</c>, izveštaj i izlazni kod (#1).
/// <para>
/// Ide u dva koraka: <see cref="Prepare"/> proverava sve što može da ne valja pre nego što se išta upiše
/// (folder ulaza, alati, runtime), a <see cref="RunAsync"/> i <see cref="RunGeneratedAsync"/> kompajliraju i porede.
/// </para>
/// </summary>
public sealed class VerificationRun
{
    private readonly TimeSpan _timeout;
    private readonly List<string> _inputs;
    private readonly string _runtimePath;
    private readonly TextWriter _stderr;

    private VerificationRun(TimeSpan timeout, List<string> inputs, string runtimePath, TextWriter stderr)
    {
        _timeout = timeout;
        _inputs = inputs;
        _runtimePath = runtimePath;
        _stderr = stderr;
    }

    /// <summary>
    /// Bira ulaze i proverava alate i runtime. Kad nešto ne valja, ispisuje razlog na <paramref name="stderr"/>
    /// i vraća <c>null</c> (greška upotrebe, kod 1).
    /// </summary>
    /// <param name="settings">vrednosti <c>--timeout</c> i <c>--inputs</c></param>
    /// <param name="fortranInputPath">Fortran ulaz kako ga je korisnik zadao, da bi se našao <c>inputs/</c> foldera uzorka</param>
    /// <param name="stderr">izlaz za greške i poruke alata</param>
    public static VerificationRun? Prepare(VerificationSettings settings, string fortranInputPath, TextWriter stderr)
    {
        var inputs = GetInputs(fortranInputPath, settings.Inputs, stderr);
        if (inputs is null)
            return null;

        // Alati se proveravaju pre Verifier-a, da alat koji fali ne izgleda kao greška kompajliranja (odluke, CLI #6)
        var missingTools = RequiredTools.FindMissing(RequiredTools.Verify);
        if (missingTools.Count > 0)
        {
            stderr.WriteLine($"Required tools not found on PATH: {string.Join(", ", missingTools)}");
            return null;
        }

        var runtimePath = GetRuntimePath(stderr);
        if (runtimePath is null)
            return null;

        return new VerificationRun(settings.Timeout, inputs, runtimePath, stderr);
    }

    /// <summary>Proverava <c>.cpp</c> koji već postoji na disku; on ostaje gde jeste (CLI #7).</summary>
    /// <param name="sample">Fortran fajl i ime uzorka</param>
    /// <param name="cppPath">apsolutna putanja do prevoda</param>
    /// <param name="report">izlaz za izveštaj (<c>verify</c>: stdout, <c>convert</c>: stderr)</param>
    public async Task<ExitCode> RunAsync(SampleSource sample, string cppPath, TextWriter report)
    {
        var tempDirPath = CreateTempFolder();
        if (tempDirPath is null)
            return ExitCode.IncorrectUse;

        return await VerifyInAsync(tempDirPath, sample, cppPath, report);
    }

    /// <summary>
    /// Proverava prevod koji nije upisan nigde (<c>convert</c> bez <c>-o</c>): upisuje ga kao
    /// <c>&lt;ime uzorka&gt;.cpp</c> u privremeni folder provere, pa on ostaje tamo uz izvršne fajlove kad provera ne prođe.
    /// </summary>
    /// <param name="sample">Fortran fajl i ime uzorka</param>
    /// <param name="cpp">generisani C++ kod</param>
    /// <param name="report">izlaz za izveštaj</param>
    public async Task<ExitCode> RunGeneratedAsync(SampleSource sample, string cpp, TextWriter report)
    {
        var tempDirPath = CreateTempFolder();
        if (tempDirPath is null)
            return ExitCode.IncorrectUse;

        var cppPath = Path.Combine(tempDirPath, sample.SampleName + ".cpp");
        try
        {
            await File.WriteAllTextAsync(cppPath, cpp);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _stderr.WriteLine($"Cannot write to {tempDirPath}: {e.Message}");
            TryDeleteTempFolder(tempDirPath);
            return ExitCode.IncorrectUse;
        }

        return await VerifyInAsync(tempDirPath, sample, cppPath, report);
    }

    private async Task<ExitCode> VerifyInAsync(string tempDirPath, SampleSource sample, string cppPath, TextWriter report)
    {
        var diagnostics = new DiagnosticBag();
        var verifier = new Verifier(diagnostics, _timeout, _runtimePath, tempDirPath);
        var reporter = new ConsoleReporter(report);
        var result = await verifier.VerifyMigration(sample.SourcePath, cppPath, _inputs);

        foreach (var output in result)
            reporter.Report(output);

        // Dijagnostike idu na stderr
        foreach (var d in diagnostics.Ordered())
            _stderr.WriteLine(d);

        // Kod više ulaza vraća se najveći kod (odluke, CLI #1)
        var exitCode = result
            .Select(output => ToExitCode(output.Result))
            .DefaultIfEmpty(ExitCode.Success)
            .Max();

        // Temp folder se briše samo ako su svi ulazi Match, inače ostaje za pregled (odluke, CLI #7)
        if (exitCode == ExitCode.Success)
            TryDeleteTempFolder(tempDirPath);
        else
            _stderr.WriteLine($"Build files kept in: {tempDirPath}");

        return exitCode;
    }

    // Rezultat jednog ulaza → izlazni kod alata (odluke, CLI #1)
    private static ExitCode ToExitCode(VerificationResult result) => result switch
    {
        VerificationResult.Match => ExitCode.Success,
        VerificationResult.Mismatch or VerificationResult.RunFailed => ExitCode.VerificationFailed,
        VerificationResult.BuildFailed => ExitCode.BuildFailed,
        VerificationResult.Timeout => ExitCode.Timeout,
        _ => throw new ArgumentOutOfRangeException(nameof(result), result, "Unknown verification result")
    };

    // Neuspelo brisanje ne menja rezultat verifikacije, samo se prijavi
    private void TryDeleteTempFolder(string tempDirPath)
    {
        try
        {
            Directory.Delete(tempDirPath, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _stderr.WriteLine($"Cannot delete temp directory {tempDirPath}: {e.Message}");
        }
    }

    /// <summary>
    /// Bira ulaze (stdin) po odlukama, CLI #5: <c>--inputs</c> ako je zadat, inače <c>inputs/</c> foldera
    /// uzorka, inače nijedan (jedno pokretanje sa praznim stdin-om).
    /// </summary>
    /// <param name="fortranInputPath">putanja do <c>.f90</c> fajla ili do foldera sa <c>main.f90</c></param>
    /// <param name="inputsOption">vrednost <c>--inputs</c>, ili <c>null</c> ako nije zadata</param>
    /// <param name="stderr">izlaz za greške</param>
    /// <returns>Sortirane putanje do <c>*.txt</c> fajlova (može prazna lista), ili <c>null</c> ako <c>--inputs</c> ne postoji.</returns>
    private static List<string>? GetInputs(string fortranInputPath, DirectoryInfo? inputsOption, TextWriter stderr)
    {
        if (inputsOption is not null)
        {
            if (!inputsOption.Exists)
            {
                stderr.WriteLine($"Inputs folder does not exist: {inputsOption}");
                return null;
            }
            return ListInputFiles(inputsOption.FullName);
        }

        var sampleInputs = Path.Combine(fortranInputPath, "inputs");
        return Directory.Exists(fortranInputPath) && Directory.Exists(sampleInputs)
            ? ListInputFiles(sampleInputs)
            : [];
    }

    // Svaki *.txt je jedan stdin; redosled je stabilan na svakoj mašini
    private static List<string> ListInputFiles(string directory)
    {
        List<string> inputs = [.. Directory.GetFiles(directory, "*.txt")];
        inputs.Sort(StringComparer.Ordinal);
        return inputs;
    }

    private static string? GetRuntimePath(TextWriter stderr)
    {
        // Folder koji sadrži f2c/, jer ga Verifier prosleđuje g++-u kao -I (odluke, CLI #7)
        var runtimePath = RuntimeLibrary.LocateIncludeDirectory();
        if (runtimePath is null)
            stderr.WriteLine($"Runtime library ({RuntimeLibrary.FolderName}/) not found next to the tool: {AppContext.BaseDirectory}");

        return runtimePath;
    }

    private string? CreateTempFolder()
    {
        try
        {
            return Directory.CreateTempSubdirectory("fortran2cpp-").FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _stderr.WriteLine($"Cannot create temp directory: {e.Message}");
        }
        return null;
    }
}
