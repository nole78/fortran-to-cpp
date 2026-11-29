using System.ComponentModel;
using CliWrap;
using CliWrap.Buffered;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;

namespace Fortran2Cpp.Verification.Running;

public class ProgramRunner(
    DiagnosticBag diagnostics)
{
    public async Task<ProgramRunnerOutput> Run(string exeFilePath, TimeSpan timeout, string? inputFilePath = null)
    {
        var program = Cli.Wrap(exeFilePath)
            .WithValidation(CommandResultValidation.None);
        if(!string.IsNullOrEmpty(inputFilePath))
            program = program.WithStandardInputPipe(PipeSource.FromFile(inputFilePath));

        try
        {
            using var tokenSource = new CancellationTokenSource(timeout);
            var result = await program.ExecuteBufferedAsync(tokenSource.Token);
            return new ProgramRunnerOutput(result.StandardOutput, result.StandardError, result.ExitCode, ProgramStatus.Completed);
        }
        catch (OperationCanceledException e)
        {
            diagnostics.Error(DiagnosticCodes.Timeout, $"{exeFilePath}:{e.Message}", SourceSpan.None);
            return new ProgramRunnerOutput("", "", null, ProgramStatus.Timeout);
        }
        catch (Win32Exception e)
        {
            diagnostics.Error(DiagnosticCodes.ProgramStartFailed, $"{exeFilePath}:{e.Message}", SourceSpan.None);
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException)
        {
            diagnostics.Error(DiagnosticCodes.InputFileFailed, $"{inputFilePath}:{e.Message}", SourceSpan.None);
        }
        return new ProgramRunnerOutput("", "", null, ProgramStatus.Failed);
    }
}