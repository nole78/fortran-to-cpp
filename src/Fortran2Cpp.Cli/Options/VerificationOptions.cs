using System.CommandLine;
using System.CommandLine.Parsing;

namespace Fortran2Cpp.Cli.Options;

/// <summary>Podešavanja provere iz komandne linije: timeout jednog pokretanja (CLI #8) i folder ulaza (CLI #5).</summary>
/// <param name="Timeout">Koliko najduže sme da radi jedno pokretanje programa.</param>
/// <param name="Inputs">Vrednost <c>--inputs</c>, ili <c>null</c> ako nije zadata.</param>
public sealed record VerificationSettings(TimeSpan Timeout, DirectoryInfo? Inputs);

/// <summary>
/// Opcije provere (<c>--timeout</c>, <c>--inputs</c>) koje dele <c>verify</c> i <c>convert</c>.
/// Svaka komanda pravi svoju instancu, pa ih dodaje sa <see cref="AddTo"/> i čita sa <see cref="Bind"/>.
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

    /// <summary>Da li je korisnik zadao bar jednu od opcija (podrazumevana vrednost se ne računa).</summary>
    public bool AnySpecified(CommandResult result) =>
        result.GetResult(Timeout) is { Implicit: false } || result.GetResult(Inputs) is { Implicit: false };
}
