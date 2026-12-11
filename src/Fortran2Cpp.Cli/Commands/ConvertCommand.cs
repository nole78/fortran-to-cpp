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
    /// <param name="terminal">whether stdout and stderr are terminals, for <c>--style auto</c></param>
    /// <param name="aiNameSuggesterFactory">an optional replacement for Ollama, mainly for tests</param>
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

        // Verification options with --no-verify would do nothing, so they are not accepted silently
        convert.Validators.Add(result =>
        {
            if (result.GetValue(noVerifyOpt) && verification.AnySpecified(result))
                result.AddError("--timeout and --inputs can't be used with --no-verify");
        });

        convert.SetAction(async parse =>
        {
            // Writers from the call (CliApp), so tests can capture the output
            var stdout = parse.InvocationConfiguration.Output;
            var stderr = parse.InvocationConfiguration.Error;

            var inputPath = parse.GetValue(inputArg)!;
            var sample = SampleSource.Resolve(inputPath, stderr);
            if (sample is null)
                return (int)ExitCode.IncorrectUse;

            // The verification report goes to stderr, like all tool messages (decisions, "convert with verification" #5)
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

            // The exact AI name changes go to stderr, so stdout stays pure C++ (decisions, CLI #2)
            foreach (var change in result.NameChanges ?? [])
                stderr.WriteLine($"AI name: {change.From} -> {change.To} (unit {change.UnitName})");

            // Diagnostics go to stderr, so stdout stays pure C++ (decisions, CLI #2)
            writer.WriteDiagnostics(result.Diagnostics.Ordered());
            writer.WriteTranslationSummary(result.Diagnostics, cppGenerated: result.Cpp is not null);

            // Without C++ code nothing is written, neither the folder nor the runtime (contract #8)
            if (result.Cpp is null)
                return (int)ExitCode.TranslationFailed;

            // Verification is set up after translation but before writing: a translation error is reported even without compilers,
            // and a missing tool or inputs folder does not leave half a project behind (decisions, "convert with verification" #2)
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

                // Without -o, the translation for verification is written to the verification temp folder
                return run is null
                    ? (int)ExitCode.Success
                    : (int)await run.RunGeneratedAsync(sample, result.Cpp, writer);
            }

            var cppPath = WriteProject(output, sample.SampleName, result.Cpp, stderr);
            if (cppPath is null)
                return (int)ExitCode.IncorrectUse;

            // The report goes to stderr so stdout stays pure C++ (decisions, CLI #2)
            return run is null
                ? (int)ExitCode.Success
                : (int)await run.RunAsync(sample, cppPath, writer);
        });

        return convert;
    }

    // Writes <sample>.cpp and a copy of f2c/ to the output folder (decisions, CLI #2, #3, #4).
    // Returns the path to the written .cpp, or null when writing fails (the reason is already on stderr).
    private static string? WriteProject(DirectoryInfo output, string sampleName, string cpp, TextWriter stderr)
    {
        // The runtime is located before writing, so half a project is not left behind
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
