using System.CommandLine;
using Fortran2Cpp.Ai;

namespace Fortran2Cpp.Cli.Commands;

/// <summary>
/// <c>cache info</c> and <c>cache clear</c>: the AI response cache (decisions.md, "The <c>cache</c> command").
/// Works with files only, without a model, Ollama or compilers.
/// </summary>
public static class CacheCommand
{
    /// <param name="directory">the cache folder; <c>null</c> is the default (<see cref="AiCache.DefaultDirectory"/>), tests pass a temporary one</param>
    public static Command Create(string? directory = null)
    {
        var folder = directory ?? AiCache.DefaultDirectory;

        var info = new Command("info", "Show where the AI response cache is, how many entries it has and their size");
        info.SetAction(parse =>
        {
            var stdout = parse.InvocationConfiguration.Output;
            var state = AiCache.Info(folder);

            stdout.WriteLine($"AI cache: {state.Directory}");
            stdout.WriteLine($"Entries: {state.Entries} ({FormatBytes(state.Bytes)})");
            return (int)ExitCode.Success;
        });

        var clear = new Command("clear", "Delete all cached AI responses; the next convert --ai-names asks the model again");
        clear.SetAction(parse =>
        {
            var stdout = parse.InvocationConfiguration.Output;
            var stderr = parse.InvocationConfiguration.Error;
            var result = AiCache.Clear(folder);

            if (result.Deleted == 0 && result.Failed.Count == 0)
                stdout.WriteLine($"AI cache is empty: {folder}");
            else
                stdout.WriteLine($"Deleted {result.Deleted} {(result.Deleted == 1 ? "entry" : "entries")} ({FormatBytes(result.Bytes)}) from {folder}");

            // A file that cannot be deleted is like a folder that cannot be written (CLI #1): code 1
            foreach (var file in result.Failed)
                stderr.WriteLine($"Could not delete: {file}");
            return result.Failed.Count == 0 ? (int)ExitCode.Success : (int)ExitCode.IncorrectUse;
        });

        return new Command("cache", "Inspect or clear the AI response cache (convert --ai-names)") { info, clear };
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.0} KB",
        _ => $"{bytes / (1024.0 * 1024):0.0} MB",
    };
}
