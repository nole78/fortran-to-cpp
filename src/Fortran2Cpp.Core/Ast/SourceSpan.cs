namespace Fortran2Cpp.Core.Ast;

/// <summary>
/// A position in the ORIGINAL source file (after mapping through SourceMap,
/// i.e. not in the joined/preprocessed text). Lines and columns start at 1.
/// </summary>
public readonly record struct SourceSpan(
    string File,
    int StartLine,
    int StartColumn,
    int EndLine,
    int EndColumn)
{
    /// <summary>For nodes the tool creates itself (e.g. the default lower bound of an array).</summary>
    public static readonly SourceSpan None = new("<none>", 0, 0, 0, 0);

    public bool IsNone => StartLine == 0;

    public override string ToString() => $"{File}:{StartLine}:{StartColumn}";
}
