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