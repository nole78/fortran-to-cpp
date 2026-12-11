using System.CommandLine;
using System.CommandLine.Parsing;

namespace Fortran2Cpp.Cli.Options;

/// <summary>Command-line verification settings: the timeout of a single run (CLI #8) and the inputs folder (CLI #5).</summary>
/// <param name="Timeout">How long a single program run may take at most.</param>
/// <param name="Inputs">The value of <c>--inputs</c>, or <c>null</c> if not given.</param>
public sealed record VerificationSettings(TimeSpan Timeout, DirectoryInfo? Inputs);

/// <summary>
/// Verification options (<c>--timeout</c>, <c>--inputs</c>) shared by <c>verify</c> and <c>convert</c>.
/// Each command creates its own instance, adds it with <see cref="AddTo"/> and reads it with <see cref="Bind"/>.
/// </summary>
public sealed class VerificationOptions
{
    private const long MinTimeoutMs = 1000;
    private const long DefaultTimeoutMs = 10000;

    public Option<long> Timeout { get; } = new("--timeout", "-t")
    {
        Description = "Timeout in ms (can't be less than 1000, default is 10s)",
        DefaultValueFactory = _ => DefaultTimeoutMs,
        Validators =
        {
            result =>
            {
                if (result.GetValueOrDefault<long>() < MinTimeoutMs)
                    result.AddError("Timeout can't be less than 1000 milliseconds");
            }
        }
    };

    public Option<DirectoryInfo?> Inputs { get; } = new("--inputs", "-i")
    {
        Description = "Folder with input files (*.txt); each file is one stdin run. Overrides the sample's inputs/"
    };

    public void AddTo(Command command)
    {
        command.Options.Add(Timeout);
        command.Options.Add(Inputs);
    }

    public VerificationSettings Bind(ParseResult parse) =>
        new(TimeSpan.FromMilliseconds(parse.GetValue(Timeout)), parse.GetValue(Inputs));

    /// <summary>Whether the user gave at least one of the options (the default value does not count).</summary>
    public bool AnySpecified(CommandResult result) =>
        result.GetResult(Timeout) is { Implicit: false } || result.GetResult(Inputs) is { Implicit: false };
}
