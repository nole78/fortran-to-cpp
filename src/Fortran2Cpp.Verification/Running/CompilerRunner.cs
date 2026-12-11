using System.ComponentModel;
using CliWrap;
using CliWrap.Buffered;
using Fortran2Cpp.Core.Ast;
using Fortran2Cpp.Core.Diagnostics;

namespace Fortran2Cpp.Verification.Running;

/// <summary>
/// Compiles the Fortran (<c>gfortran</c>) and C++ (<c>g++</c>) programs for verification (decisions, Verification #2).
/// </summary>
/// <param name="diagnostics">the bag for compile errors</param>
/// <param name="runtimeLibraryPath">the folder that contains <c>f2c/</c>, for <c>-I</c></param>
/// <param name="staticLinking">
/// Whether <c>-static</c> is added. By default only on Windows, where the program would otherwise load
/// <c>libstdc++-6.dll</c>/<c>libgfortran-5.dll</c> from PATH, which does not have to be from the same MinGW (Verification #10).
/// </param>
public class CompilerRunner(
    DiagnosticBag diagnostics,
    string runtimeLibraryPath,
    bool? staticLinking = null)
{
    private readonly bool _staticLinking = staticLinking ?? OperatingSystem.IsWindows();

    public async Task<bool> RunFortranCompiler(string sourceFilePath, string destinationFilePath)
    {
        if (!CreateParentDirectory(destinationFilePath))
            return false;
        
        var fortranCompiler = Cli.Wrap("gfortran")
            .WithArguments(args => args
                .Add(sourceFilePath)
                .Add("-g")
                .Add("-o")
                .Add(destinationFilePath)
                .Add(StaticLinkingArguments))
            .WithValidation(CommandResultValidation.None);

        
        try
        {
            var result = await fortranCompiler.ExecuteBufferedAsync();
            if (result.IsSuccess)
                return true;
            diagnostics.Error(DiagnosticCodes.FortranCompileFailed, $"{sourceFilePath}:{result.ExitCode}:{result.StandardError}", SourceSpan.None);
        }
        catch (Win32Exception e)
        {
            diagnostics.Error(DiagnosticCodes.FortranCompileFailed, e.Message, SourceSpan.None);
        }

        return false;
    }
    public async Task<bool> RunCppCompiler(string sourceFilePath, string destinationFilePath)
    {
        if (!CreateParentDirectory(destinationFilePath))
            return false;
        
        var cppCompiler = Cli.Wrap("g++")
            .WithArguments(args => args
                .Add("-std=c++20")
                .Add("-g")
                .Add("-Wall")
                .Add("-Wextra")
                .Add("-I")
                .Add(runtimeLibraryPath)
                .Add(sourceFilePath)
                .Add("-o")
                .Add(destinationFilePath)
                .Add(StaticLinkingArguments))
            .WithValidation(CommandResultValidation.None);
        
        try
        {
            var result = await cppCompiler.ExecuteBufferedAsync();
            if (result.IsSuccess)
                return true;
            diagnostics.Error(DiagnosticCodes.CppCompileFailed, $"{sourceFilePath}:{result.ExitCode}:{result.StandardError}", SourceSpan.None);
        }
        catch (Win32Exception e)
        {
            diagnostics.Error(DiagnosticCodes.CppCompileFailed, e.Message, SourceSpan.None);
        }

        return false;
    }
    
    private string[] StaticLinkingArguments => _staticLinking ? ["-static"] : [];

    private bool CreateParentDirectory(string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (string.IsNullOrEmpty(directory))
            return true;

        try
        {
            Directory.CreateDirectory(directory);
            return true;
        }
        catch(Exception e)
        when(e is IOException or UnauthorizedAccessException)
        {
            diagnostics.Error(DiagnosticCodes.OutputDirectoryFailed,$"{filePath}: {e.Message}", SourceSpan.None);
        }

        return false;
    }
}