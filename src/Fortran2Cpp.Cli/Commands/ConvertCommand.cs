using System.CommandLine;
using Fortran2Cpp.Cli.Helpers;
using Fortran2Cpp.Cli.Options;
using Fortran2Cpp.Cli.Output;
using Fortran2Cpp.Core;
using Fortran2Cpp.Core.Semantics;
using AiNamePromptFormat = Fortran2Cpp.Ai.NamePromptFormat;
using AiOptionsModel = Fortran2Cpp.Ai.AiOptions;
using OllamaNameSuggesterImpl = Fortran2Cpp.Ai.OllamaNameSuggester;
using OllamaSetupImpl = Fortran2Cpp.Ai.OllamaSetup;

namespace Fortran2Cpp.Cli.Commands;

public static class ConvertCommand
{
    /// <param name="terminal">da li su stdout i stderr terminal, za <c>--style auto</c></param>
    /// <param name="aiNameSuggesterFactory">opciona zamena za Ollama, prvenstveno za testove</param>
    public static Command Create(
        TerminalInfo? terminal = null,
        Func<AiSettings, INameSuggester?>? aiNameSuggesterFactory = null)
    {
        var inputArg = new Argument<string>("input") { Description = "Fortran source file (.f90) or sample folder containing main.f90" };
        var outOpt = new Option<DirectoryInfo?>("--output", "-o") { Description = "Folder for the generated project (<sample>.cpp and f2c/). Without it, only the C++ code is written to stdout" };

        var noVerifyOpt = new Option<bool>("--no-verify") { Description = "Only translate, without compiling and comparing with gfortran (gfortran and g++ are not needed)" };
        var verification = new VerificationOptions();
        var ai = new AiOptions();
        var style = new OutputOptions();

        var convert = new Command("convert", "Translate Fortran to C++ and verify the translation") { inputArg, outOpt, noVerifyOpt };
        verification.AddTo(convert);
        ai.AddTo(convert);
        style.AddTo(convert);

        // Opcije provere uz --no-verify ne bi ništa uradile, pa se ne prihvataju bez reči
        convert.Validators.Add(result =>
        {
            if (result.GetValue(noVerifyOpt) && verification.AnySpecified(result))
                result.AddError("--timeout and --inputs can't be used with --no-verify");
        });

        convert.SetAction(async parse =>
        {
            // Writer-i iz poziva (CliApp), da bi testovi mogli da uhvate izlaz
            var stdout = parse.InvocationConfiguration.Output;
            var stderr = parse.InvocationConfiguration.Error;

            var inputPath = parse.GetValue(inputArg)!;
            var sample = SampleSource.Resolve(inputPath, stderr);
            if (sample is null)
                return (int)ExitCode.IncorrectUse;

            // Izveštaj provere ide na stderr, kao i sve poruke alata (odluke, „convert sa proverom” #5)
            var writer = ReportWriters.Create(sample.SourcePath, style.Bind(parse), terminal ?? TerminalInfo.None, stderr, report: stderr, reportIsStdout: false);

            var aiSettings = ai.Bind(parse);
            TranspileResult result;
            try
            {
                var source = await File.ReadAllTextAsync(sample.SourcePath);
                INameSuggester? nameSuggester = null;
                if (aiSettings.NamesEnabled)
                {
                    if (aiNameSuggesterFactory is not null)
                    {
                        nameSuggester = aiNameSuggesterFactory(aiSettings);
                    }
                    else
                    {
                        var aiOptions = new AiOptionsModel
                        {
                            Model = aiSettings.Model,
                            Endpoint = aiSettings.Endpoint,
                            Timeout = aiSettings.Timeout,
                        };
                        var client = OllamaSetupImpl.CreateClient(aiOptions);
                        var unavailable = await OllamaSetupImpl.CheckAsync(client, aiOptions, CancellationToken.None);
                        if (unavailable is not null)
                        {
                            stderr.WriteLine(unavailable);
                        }
                        else
                        {
                            nameSuggester = new OllamaNameSuggesterImpl(
                                client,
                                new AiNamePromptFormat(source),
                                aiOptions,
                                warning => stderr.WriteLine(warning));
                        }
                    }
                }

                result = await Transpiler.RunAsync(
                    source, Path.GetFileName(sample.SourcePath), nameSuggester);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                stderr.WriteLine($"Cannot read {sample.SourcePath}: {e.Message}");
                return (int)ExitCode.IncorrectUse;
            }

            // Tacne promene AI imena idu na stderr, da stdout ostane samo C++ (odluke, CLI #2)
            foreach (var change in result.NameChanges ?? [])
                stderr.WriteLine($"AI name: {change.From} -> {change.To} (unit {change.UnitName})");

            // Dijagnostike idu na stderr, da stdout ostane čist C++ (odluke, CLI #2)
            writer.WriteDiagnostics(result.Diagnostics.Ordered());
            writer.WriteTranslationSummary(result.Diagnostics, cppGenerated: result.Cpp is not null);

            // Bez C++ koda se ništa ne upisuje, ni folder ni runtime (ugovor #8)
            if (result.Cpp is null)
                return (int)ExitCode.TranslationFailed;

            // Provera se priprema posle prevoda, a pre pisanja: greška prevoda se prijavi i bez kompajlera,
            // a alat ili folder ulaza koji fali ne ostavlja pola projekta (odluke, „convert sa proverom” #2)
            VerificationRun? run = null;
            if (!parse.GetValue(noVerifyOpt))
            {
                run = VerificationRun.Prepare(verification.Bind(parse), inputPath, stderr);
                if (run is null)
                    return (int)ExitCode.IncorrectUse;
            }

            var output = parse.GetValue(outOpt);
            if (output is null)
            {
                stdout.Write(result.Cpp);

                // Bez -o se prevod za proveru upisuje u privremeni folder provere
                return run is null
                    ? (int)ExitCode.Success
                    : (int)await run.RunGeneratedAsync(sample, result.Cpp, writer);
            }

            var cppPath = WriteProject(output, sample.SampleName, result.Cpp, stderr);
            if (cppPath is null)
                return (int)ExitCode.IncorrectUse;

            // Izveštaj ide na stderr da stdout ostane čist C++ (odluke, CLI #2)
            return run is null
                ? (int)ExitCode.Success
                : (int)await run.RunAsync(sample, cppPath, writer);
        });

        return convert;
    }

    // Upisuje <sample>.cpp i kopiju f2c/ u izlazni folder (odluke, CLI #2, #3, #4).
    // Vraća putanju do upisanog .cpp, ili null kad upis ne uspe (razlog je već na stderr).
    private static string? WriteProject(DirectoryInfo output, string sampleName, string cpp, TextWriter stderr)
    {
        // Runtime se traži pre pisanja, da ne ostane pola projekta
        var runtimePath = RuntimeLibrary.Locate();
        if (runtimePath is null)
        {
            stderr.WriteLine($"Runtime library ({RuntimeLibrary.FolderName}/) not found next to the tool: {AppContext.BaseDirectory}");
            return null;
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
            return null;
        }

        stderr.WriteLine($"Results written in: {cppPath}");
        return cppPath;
    }
}
