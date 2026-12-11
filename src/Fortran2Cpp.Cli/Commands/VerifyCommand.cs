using System.CommandLine;
using Fortran2Cpp.Cli.Helpers;
using Fortran2Cpp.Cli.Options;
using Fortran2Cpp.Cli.Output;

namespace Fortran2Cpp.Cli.Commands;

public static class VerifyCommand
{
    static readonly string[] AllowedExtensions = [".cpp", ".cc", ".cxx"];

    /// <param name="terminal">whether stdout and stderr are terminals, for <c>--style auto</c></param>
    public static Command Create(TerminalInfo? terminal = null)
    {
        var fortranInputArg = new Argument<string>("fortran") { Description = "Fortran source file (.f90) or sample folder containing main.f90" };
        var cppInputArg = new Argument<FileInfo>("cpp") { Description = "C++ translation to verify (.cpp, .cc or .cxx)" };
        var verification = new VerificationOptions();
        var style = new OutputOptions();

        var verify = new Command("verify", "Verify Fortran to C++ translation") { fortranInputArg, cppInputArg };
        verification.AddTo(verify);
        style.AddTo(verify);

        verify.SetAction(async parse =>
        {
            // Writers from the call (CliApp), so tests can capture the output
            var stdout = parse.InvocationConfiguration.Output;
            var stderr = parse.InvocationConfiguration.Error;

            var fortranInputPath = parse.GetValue(fortranInputArg)!;
            var sample = SampleSource.Resolve(fortranInputPath, stderr);
            if (sample is null)
                return (int)ExitCode.IncorrectUse;

            var cppFilePath = GetCppPath(parse.GetValue(cppInputArg)!, stderr);
            if (cppFilePath is null)
                return (int)ExitCode.IncorrectUse;

            var run = VerificationRun.Prepare(verification.Bind(parse), fortranInputPath, stderr);
            if (run is null)
                return (int)ExitCode.IncorrectUse;

            // The report goes to stdout: verify writes nothing else there
            var writer = ReportWriters.Create(sample.SourcePath, style.Bind(parse), terminal ?? TerminalInfo.None, stderr, report: stdout, reportIsStdout: true);
            return (int)await run.RunAsync(sample, cppFilePath, writer);
        });
        return verify;
    }

    /// <summary>
    /// Gets full path of a c++ source file
    /// </summary>
    /// <param name="inputPath">Path to the c++ source file</param>
    /// <param name="stderr">output for errors</param>
    /// <returns><c>string</c> when file is c++ source file or <c>null</c></returns>
    private static string? GetCppPath(FileInfo inputPath, TextWriter stderr)
    {
        if (inputPath.Exists)
        {
            if (!AllowedExtensions.Contains(inputPath.Extension, StringComparer.Ordinal))
            {
                stderr.WriteLine($"Not a C++ source file (.cpp/.cc/.cxx): {inputPath}");
                return null;
            }

            return inputPath.FullName;
        }
        stderr.WriteLine($"C++ source file does not exist: {inputPath}");
        return null;
    }
}
