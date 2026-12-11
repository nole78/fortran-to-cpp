using Fortran2Cpp.Cli.Commands;
using Fortran2Cpp.Cli.Options;
using Fortran2Cpp.Cli.Output;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Cli.Helpers;

/// <summary>
/// Translation verification shared by <c>verify</c> and <c>convert</c>: choosing inputs (CLI #5), checking tools (#6),
/// the temp folder (#7), the <c>Verifier</c>, the report and the exit code (#1).
/// <para>
/// It runs in two steps: <see cref="Prepare"/> checks everything that can go wrong before anything is written
/// (inputs folder, tools, runtime), and <see cref="RunAsync"/> and <see cref="RunGeneratedAsync"/> compile and compare.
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
    /// Chooses the inputs and checks the tools and the runtime. When something is wrong, prints the reason to <paramref name="stderr"/>
    /// and returns <c>null</c> (a usage error, code 1).
    /// </summary>
    /// <param name="settings">the values of <c>--timeout</c> and <c>--inputs</c></param>
    /// <param name="fortranInputPath">the Fortran input as the user gave it, to find the sample folder's <c>inputs/</c></param>
    /// <param name="stderr">output for errors and tool messages</param>
    public static VerificationRun? Prepare(VerificationSettings settings, string fortranInputPath, TextWriter stderr)
    {
        var inputs = GetInputs(fortranInputPath, settings.Inputs, stderr);
        if (inputs is null)
            return null;

        // Tools are checked before the Verifier, so a missing tool does not look like a compile error (decisions, CLI #6)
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

    /// <summary>Verifies a <c>.cpp</c> that already exists on disk; it stays where it is (CLI #7).</summary>
    /// <param name="sample">the Fortran file and the sample name</param>
    /// <param name="cppPath">the absolute path to the translation</param>
    /// <param name="writer">output for the report (<c>verify</c>: stdout, <c>convert</c>: stderr) and the verification diagnostics</param>
    public async Task<ExitCode> RunAsync(SampleSource sample, string cppPath, IReportWriter writer)
    {
        var tempDirPath = CreateTempFolder();
        if (tempDirPath is null)
            return ExitCode.IncorrectUse;

        return await VerifyInAsync(tempDirPath, sample, cppPath, writer);
    }

    /// <summary>
    /// Verifies a translation that is not written anywhere (<c>convert</c> without <c>-o</c>): writes it as
    /// <c>&lt;sample name&gt;.cpp</c> into the verification temp folder, so it stays there with the executables when verification fails.
    /// </summary>
    /// <param name="sample">the Fortran file and the sample name</param>
    /// <param name="cpp">the generated C++ code</param>
    /// <param name="writer">output for the report and the verification diagnostics</param>
    public async Task<ExitCode> RunGeneratedAsync(SampleSource sample, string cpp, IReportWriter writer)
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

        return await VerifyInAsync(tempDirPath, sample, cppPath, writer);
    }

    private async Task<ExitCode> VerifyInAsync(string tempDirPath, SampleSource sample, string cppPath, IReportWriter writer)
    {
        var diagnostics = new DiagnosticBag();
        var verifier = new Verifier(diagnostics, _timeout, _runtimePath, tempDirPath);
        var result = await verifier.VerifyMigration(sample.SourcePath, cppPath, _inputs);

        writer.WriteVerification(result);

        // Diagnostics go to stderr
        writer.WriteDiagnostics(diagnostics.Ordered());

        // With several inputs the highest code is returned (decisions, CLI #1)
        var exitCode = result
            .Select(output => ToExitCode(output.Result))
            .DefaultIfEmpty(ExitCode.Success)
            .Max();

        // The temp folder is deleted only if all inputs are Match; otherwise it stays for inspection (decisions, CLI #7)
        if (exitCode == ExitCode.Success)
            TryDeleteTempFolder(tempDirPath);

        writer.WriteVerificationSummary(result, exitCode, exitCode == ExitCode.Success ? null : tempDirPath);

        return exitCode;
    }

    // The result of one input → the tool's exit code (decisions, CLI #1)
    private static ExitCode ToExitCode(VerificationResult result) => result switch
    {
        VerificationResult.Match => ExitCode.Success,
        VerificationResult.Mismatch or VerificationResult.RunFailed => ExitCode.VerificationFailed,
        VerificationResult.BuildFailed => ExitCode.BuildFailed,
        VerificationResult.Timeout => ExitCode.Timeout,
        _ => throw new ArgumentOutOfRangeException(nameof(result), result, "Unknown verification result")
    };

    // A failed deletion does not change the verification result; it is only reported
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
    /// Chooses the inputs (stdin) according to decisions, CLI #5: <c>--inputs</c> if given, otherwise the sample folder's
    /// <c>inputs/</c>, otherwise none (a single run with empty stdin).
    /// </summary>
    /// <param name="fortranInputPath">the path to a <c>.f90</c> file or to a folder with <c>main.f90</c></param>
    /// <param name="inputsOption">the value of <c>--inputs</c>, or <c>null</c> if not given</param>
    /// <param name="stderr">output for errors</param>
    /// <returns>Sorted paths to the <c>*.txt</c> files (possibly an empty list), or <c>null</c> if <c>--inputs</c> does not exist.</returns>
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

    // Each *.txt is one stdin; the order is stable on every machine
    private static List<string> ListInputFiles(string directory)
    {
        List<string> inputs = [.. Directory.GetFiles(directory, "*.txt")];
        inputs.Sort(StringComparer.Ordinal);
        return inputs;
    }

    private static string? GetRuntimePath(TextWriter stderr)
    {
        // The folder that contains f2c/, because the Verifier passes it to g++ as -I (decisions, CLI #7)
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
