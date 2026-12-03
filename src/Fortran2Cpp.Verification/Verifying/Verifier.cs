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
    /// Kompajlira Fortran i C++ program jednom, pa ih pokreće i poredi za svaki ulaz (odluke, Verifikacija #7).
    /// Izvršni fajlovi idu u <c>&lt;execDestinationDirectory&gt;/&lt;ime uzorka&gt;/</c>; konstruktorov
    /// <c>runtimeLibraryPath</c> se prosleđuje g++-u kao <c>-I</c>, pa je to folder koji SADRŽI <c>f2c/</c>.
    /// </summary>
    /// <param name="sampleFilePath">Fortran fajl; za <c>main.f90</c> ime uzorka je ime njegovog foldera (Verifikacija #9).</param>
    /// <param name="cppFilePath">Prevod koji se proverava; mora da postoji na disku.</param>
    /// <param name="inputFiles">Fajlovi za stdin, po jedan rezultat za svaki. Prazna lista znači jedno pokretanje sa praznim stdin-om.</param>
    /// <returns>Po jedan <see cref="VerifierOutput"/> za svaki ulaz (jedan bez ulaza), istim redom kao <paramref name="inputFiles"/>.</returns>
    /// <remarks>
    /// Očekivani neuspesi se NE bacaju kao izuzeci, nego postaju rezultat i dijagnostika u kesi iz konstruktora:
    /// <list type="bullet">
    /// <item>kompajler ne postoji ili ne može da se pokrene (<c>Win32Exception</c> se hvata) i greška kompajliranja → <c>BuildFailed</c>, F2C5001/F2C5002;</item>
    /// <item>izlazni folder ne može da se napravi (<c>IOException</c>, <c>UnauthorizedAccessException</c>) → <c>BuildFailed</c>, F2C5006;</item>
    /// <item>program ne može da se pokrene ili ulazni fajl ne može da se pročita → <c>RunFailed</c>, F2C5007/F2C5008;</item>
    /// <item>program radi duže od timeout-a → <c>Timeout</c>, F2C5005;</item>
    /// <item>razlika u izlazu → <c>Mismatch</c>, F2C5003/F2C5004.</item>
    /// </list>
    /// Izuzetak stiže do pozivaoca samo za neispravne argumente, što je greška u pozivaocu, a ne u ulazu:
    /// <c>ArgumentNullException</c> za <c>null</c> putanju ili listu, i <c>ArgumentException</c> za putanju sa
    /// nedozvoljenim znakovima (npr. iz <c>Path.GetFullPath</c> ili <c>Directory.CreateDirectory</c>).
    /// Kompajliranje nema timeout; timeout važi samo za pokretanje programa.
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