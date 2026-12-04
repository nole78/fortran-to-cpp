using System.CommandLine;
using Fortran2Cpp.Cli.Helpers;  
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Report;
using Fortran2Cpp.Verification.Verifying;

namespace Fortran2Cpp.Cli.Commands;

public static class VerifyCommand
{
    private const long MinTimeout = 1000;
    private const long DefaultTimeout = 10000;
    static readonly string[] AllowedExtensions = [".cpp", ".cc", ".cxx"];
    public static Command Create()
    {
        var fortranInputArg = new Argument<string>("fortran") { Description = "Fortran source file (.f90) or sample folder containing main.f90" };
        var cppInputArg = new Argument<FileInfo>("cpp") { Description = "C++ translation to verify (.cpp, .cc or .cxx)" };
        var inputsOpt = new Option<DirectoryInfo?>("--inputs", "-i") { Description = "Folder with input files (*.txt); each file is one stdin run. Overrides the sample's inputs/" };
        var timeoutOpt = new Option<long>("--timeout","-t")
        {
            Description = "Timeout in ms (can't be less than 1000, default is 10s)",
            DefaultValueFactory = _ => DefaultTimeout,
            Validators = {
                result =>
                {
                    if(result.GetValueOrDefault<long>() < MinTimeout)
                        result.AddError("Timeout can't be less than 1000 milliseconds");
                } 
            }
        };
        
        var verify = new Command("verify", "Verify Fortran to C++ translation") { fortranInputArg, cppInputArg, timeoutOpt, inputsOpt };
        
        verify.SetAction(async parse =>
        {
            // Writer-i iz poziva (CliApp), da bi testovi mogli da uhvate izlaz
            var stdout = parse.InvocationConfiguration.Output;
            var stderr = parse.InvocationConfiguration.Error;
            
            var timeout = parse.GetValue(timeoutOpt);

            var fortranInputPath = parse.GetValue(fortranInputArg);
            var sample = SampleSource.Resolve(fortranInputPath!, stderr);
            if (sample is null)
                return (int)ExitCode.IncorrectUse;
            
            var inputs = GetInputs(fortranInputPath!, parse.GetValue(inputsOpt), stderr);
            if (inputs is null)
                return (int)ExitCode.IncorrectUse;

            var cppFilePath = GetCppPath(parse.GetValue(cppInputArg)!, stderr);
            if (cppFilePath is null)
                return (int)ExitCode.IncorrectUse;

            // Alati se proveravaju pre Verifier-a, da alat koji fali ne izgleda kao greška kompajliranja (odluke, CLI #6)
            var missingTools = RequiredTools.FindMissing(RequiredTools.Verify);
            if (missingTools.Count > 0)
            {
                stderr.WriteLine($"Required tools not found on PATH: {string.Join(", ", missingTools)}");
                return (int)ExitCode.IncorrectUse;
            }

            var runtimePath = GetRuntimePath(stderr);
            if (runtimePath is null)
                return (int)ExitCode.IncorrectUse;
            var tempDirPath = CreateTempFolder(stderr);
            if (tempDirPath is null)
                return (int)ExitCode.IncorrectUse;

            var diagnostics = new DiagnosticBag();
            var verifier = new Verifier(diagnostics, TimeSpan.FromMilliseconds(timeout), runtimePath, tempDirPath);
            var reporter = new ConsoleReporter(stdout);
            var result = await verifier.VerifyMigration(sample.SourcePath, cppFilePath, inputs);

            // Ispis izveštaja
            foreach (var output in result)
                reporter.Report(output);

            // Dijagnostike idu na stderr
            foreach (var d in diagnostics.Ordered())
                stderr.WriteLine(d);

            // Kod više ulaza vraća se najveći kod (odluke, CLI #1)
            var exitCode = result
                .Select(output => ToExitCode(output.Result))
                .DefaultIfEmpty(ExitCode.Success)
                .Max();

            // Temp folder se briše samo ako su svi ulazi Match, inače ostaje za pregled (odluke, CLI #7)
            if (exitCode == ExitCode.Success)
                TryDeleteTempFolder(tempDirPath, stderr);
            else
                stderr.WriteLine($"Build files kept in: {tempDirPath}");

            return (int)exitCode;
        });
        return verify;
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
    private static void TryDeleteTempFolder(string tempDirPath, TextWriter stderr)
    {
        try
        {
            Directory.Delete(tempDirPath, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine($"Cannot delete temp directory {tempDirPath}: {e.Message}");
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

    private static string? GetRuntimePath(TextWriter stderr)
    {
        // Folder koji sadrži f2c/, jer ga Verifier prosleđuje g++-u kao -I (odluke, CLI #7)
        var runtimePath = RuntimeLibrary.LocateIncludeDirectory();
        if (runtimePath is null)
            stderr.WriteLine($"Runtime library ({RuntimeLibrary.FolderName}/) not found next to the tool: {AppContext.BaseDirectory}");

        return runtimePath;
    }
    private static string? CreateTempFolder(TextWriter stderr)
    {
        try
        {
            var dir = Directory.CreateTempSubdirectory("fortran2cpp-");
            return dir.FullName;
        }
        catch (Exception e)
        {
            stderr.WriteLine($"Cannot create temp directory: {e.Message}");
        }
        return null;
    }
}