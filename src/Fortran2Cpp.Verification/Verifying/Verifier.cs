using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification.Comparison;
using Fortran2Cpp.Verification.Running;

namespace Fortran2Cpp.Verification.Verifying;

public class Verifier(
    DiagnosticBag diagnostics,
    TimeSpan timeout,
    string runtimeLibraryPath,
    string execDestinationDirectory)
{
    private readonly CompilerRunner _compilerRunner = new CompilerRunner(diagnostics, runtimeLibraryPath);
    private readonly ProgramRunner _programRunner = new ProgramRunner(diagnostics);
    private readonly OutputComparer _comparer = new OutputComparer(diagnostics);

    /// <summary>
    /// Compiles the Fortran and C++ programs once, then runs and compares them for every input (decisions, Verification #7).
    /// Executables go to <c>&lt;execDestinationDirectory&gt;/&lt;sample name&gt;/</c>; the constructor's
    /// <c>runtimeLibraryPath</c> is passed to g++ as <c>-I</c>, so it is the folder that CONTAINS <c>f2c/</c>.
    /// </summary>
    /// <param name="sampleFilePath">The Fortran file; for <c>main.f90</c> the sample name is the name of its folder (Verification #9).</param>
    /// <param name="cppFilePath">The translation being verified; it must exist on disk.</param>
    /// <param name="inputFiles">Files for stdin, one result for each. An empty list means a single run with empty stdin.</param>
    /// <returns>One <see cref="VerifierOutput"/> per input (one without inputs), in the same order as <paramref name="inputFiles"/>.</returns>
    /// <remarks>
    /// Expected failures are NOT thrown as exceptions; they become the result and a diagnostic in the bag from the constructor:
    /// <list type="bullet">
    /// <item>the compiler does not exist or cannot be started (<c>Win32Exception</c> is caught), or a compile error → <c>BuildFailed</c>, F2C5001/F2C5002;</item>
    /// <item>the output folder cannot be created (<c>IOException</c>, <c>UnauthorizedAccessException</c>) → <c>BuildFailed</c>, F2C5006;</item>
    /// <item>the program cannot be started or the input file cannot be read → <c>RunFailed</c>, F2C5007/F2C5008;</item>
    /// <item>the program runs longer than the timeout → <c>Timeout</c>, F2C5005;</item>
    /// <item>a difference in the output → <c>Mismatch</c>, F2C5003/F2C5004.</item>
    /// </list>
    /// An exception reaches the caller only for invalid arguments, which is a bug in the caller, not in the input:
    /// <c>ArgumentNullException</c> for a <c>null</c> path or list, and <c>ArgumentException</c> for a path with
    /// invalid characters (e.g. from <c>Path.GetFullPath</c> or <c>Directory.CreateDirectory</c>).
    /// Compilation has no timeout; the timeout applies only to running the programs.
    /// </remarks>
    public async Task<List<VerifierOutput>> VerifyMigration(string sampleFilePath, string cppFilePath, List<string> inputFiles)
    {
        var ret = new List<VerifierOutput>();
        
        // Executable file path
        var sampleName = GetSampleName(sampleFilePath);
        var fortranExecDestinationPath = Path.Combine(execDestinationDirectory, sampleName, OperatingSystem.IsWindows()? "fortran.exe" : "fortran");
        var cppExecDestinationPath = Path.Combine(execDestinationDirectory, sampleName, OperatingSystem.IsWindows() ? "cpp.exe" : "cpp");
        
        // Compile
        var fortranCompileOutput = await _compilerRunner.RunFortranCompiler(sampleFilePath, fortranExecDestinationPath);
        var cppCompileOutput = await _compilerRunner.RunCppCompiler(cppFilePath, cppExecDestinationPath);
        
        if(!fortranCompileOutput || !cppCompileOutput)
        {
            if(inputFiles.Count != 0)
                ret.AddRange(inputFiles.Select(GetInputName).Select(inputFileName => new VerifierOutput(sampleName, VerificationResult.BuildFailed, inputFileName, null)));
            else
                ret.Add(new VerifierOutput(sampleName, VerificationResult.BuildFailed, null, null));

            return ret;
        }

        // Run and Compare
        if (inputFiles.Count == 0)
        {
            ret.Add(await RunAndCompare(sampleName, null, fortranExecDestinationPath, cppExecDestinationPath));
        }
        else
        {
            foreach (var inputFile in inputFiles)
                ret.Add(await RunAndCompare(sampleName, inputFile, fortranExecDestinationPath, cppExecDestinationPath));
        }

        return ret;
    }

    private async Task<VerifierOutput> RunAndCompare(string sampleName , 
        string? inputFilePath,
        string fortranExecDestinationPath,
        string cppExecDestinationPath)
    {
        var fortranRunOutput = await _programRunner.Run(fortranExecDestinationPath, timeout, inputFilePath);
        var cppRunOutput = await _programRunner.Run(cppExecDestinationPath, timeout, inputFilePath);

        var inputFIleName = GetInputName(inputFilePath);
        
        if (fortranRunOutput.Status == ProgramStatus.Failed || cppRunOutput.Status == ProgramStatus.Failed)
            return new VerifierOutput(sampleName, VerificationResult.RunFailed, inputFIleName, null);
        if (fortranRunOutput.Status == ProgramStatus.Timeout || cppRunOutput.Status == ProgramStatus.Timeout)
            return new VerifierOutput(sampleName, VerificationResult.Timeout, inputFIleName, null);

        var comparisonOutput =
            _comparer.Compare(MapToProgramOutput(fortranRunOutput), MapToProgramOutput(cppRunOutput));
        return !comparisonOutput.IsMatch 
            ? new VerifierOutput(sampleName, VerificationResult.Mismatch, inputFIleName, comparisonOutput) 
            : new VerifierOutput(sampleName, VerificationResult.Match, inputFIleName, comparisonOutput);
    }
    #region HELPERS
    private static ProgramOutput MapToProgramOutput(ProgramRunnerOutput output)
    {
        return new ProgramOutput(output.StdOut, output.StdErr, output.ExitCode!.Value);
    }

    private static string? GetInputName(string? inputFilePath)
    {
        return inputFilePath is not null? Path.GetFileName(inputFilePath) : null;
    }
    private static string GetSampleName(string sampleFilePath)
    {
        var fileName = Path.GetFileNameWithoutExtension(sampleFilePath);
        if(!fileName.Equals("main"))
            return fileName;
        var fullPath = Path.GetFullPath(sampleFilePath);
        var directory = Path.GetDirectoryName(fullPath);
        return Path.GetFileName(directory!);
    }
    #endregion
}