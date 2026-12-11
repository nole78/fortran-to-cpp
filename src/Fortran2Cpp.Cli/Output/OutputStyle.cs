namespace Fortran2Cpp.Cli.Output;

/// <summary>How diagnostics and the verification report are printed (decisions, "Readable output and <c>explain</c> (#79)").</summary>
public enum OutputStyle
{
    /// <summary><c>Pretty</c> only when the output that part goes to is a terminal, otherwise <c>Plain</c>.</summary>
    Auto,

    /// <summary>A code snippet, a hint and a summary; colors only on a terminal and without <c>NO_COLOR</c>.</summary>
    Pretty,

    /// <summary>One line per diagnostic and report entry, for scripts, CI and agents.</summary>
    Plain
}
