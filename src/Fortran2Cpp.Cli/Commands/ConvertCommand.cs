using System.CommandLine;
using Fortran2Cpp.Cli.Helpers;
using Fortran2Cpp.Core;

namespace Fortran2Cpp.Cli.Commands;

public static class ConvertCommand
{
    public static Command Create()
    {
        var inputArg = new Argument<string>("input") { Description = "Fortran source file (.f90) or sample folder containing main.f90" };
        var outOpt = new Option<DirectoryInfo?>("--output", "-o") { Description = "Folder for the generated project (<sample>.cpp and f2c/). Without it, only the C++ code is written to stdout" };

        var convert = new Command("convert", "Translate Fortran to C++") { inputArg, outOpt };

        convert.SetAction(parse =>
        {
            // Writer-i iz poziva (CliApp), da bi testovi mogli da uhvate izlaz
            var stdout = parse.InvocationConfiguration.Output;
            var stderr = parse.InvocationConfiguration.Error;

            var sample = SampleSource.Resolve(parse.GetValue(inputArg)!, stderr);
            if (sample is null)
                return (int)ExitCode.IncorrectUse;

            TranspileResult result;
            try
            {
                result = Transpiler.Run(sample.SourcePath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                stderr.WriteLine($"Cannot read {sample.SourcePath}: {e.Message}");
                return (int)ExitCode.IncorrectUse;
            }

            // Dijagnostike idu na stderr, da stdout ostane čist C++ (odluke, CLI #2)
            foreach (var diagnostic in result.Diagnostics.Ordered())
                stderr.WriteLine(diagnostic);

            // Bez C++ koda se ništa ne upisuje, ni folder ni runtime (ugovor #8)
            if (result.Cpp is null)
                return (int)ExitCode.TranslationFailed;

            var output = parse.GetValue(outOpt);
            if (output is null)
            {
                stdout.Write(result.Cpp);
                return (int)ExitCode.Success;
            }

            return WriteProject(output, sample.SampleName, result.Cpp, stderr);
        });

        return convert;
    }

    // Upisuje <sample>.cpp i kopiju f2c/ u izlazni folder (odluke, CLI #2, #3, #4)
    private static int WriteProject(DirectoryInfo output, string sampleName, string cpp, TextWriter stderr)
    {
        // Runtime se traži pre pisanja, da ne ostane pola projekta
        var runtimePath = RuntimeLibrary.Locate();
        if (runtimePath is null)
        {
            stderr.WriteLine($"Runtime library ({RuntimeLibrary.FolderName}/) not found next to the tool: {AppContext.BaseDirectory}");
            return (int)ExitCode.IncorrectUse;
        }

        var cppPath = Path.Combine(output.FullName, sampleName + ".cpp");
        try
        {
            Directory.CreateDirectory(output.FullName);
            RuntimeLibrary.CopyTo(runtimePath, output.FullName);
            File.WriteAllText(cppPath, cpp);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine($"Cannot write to {output.FullName}: {e.Message}");
            return (int)ExitCode.IncorrectUse;
        }

        stderr.WriteLine($"Results written in: {cppPath}");
        return (int)ExitCode.Success;
    }
}
