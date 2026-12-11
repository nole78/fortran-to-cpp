using Fortran2Cpp.Core.Ast;

namespace Fortran2Cpp.Core.Diagnostics;

public enum Severity
{
    /// <summary>Information for the report; does not affect the result.</summary>
    Info,

    /// <summary>Translated, but the behavior may differ (e.g. an implicit conversion).</summary>
    Warning,

    /// <summary>The construct is valid Fortran, but the tool does not support it. That part is not translated.</summary>
    Unsupported,

    /// <summary>Invalid input (a syntax or semantic error). Translation stops.</summary>
    Error,
}

/// <param name="Code">A stable code, e.g. <c>F2C2001</c>. The list is in <see cref="DiagnosticCodes"/>.</param>
public sealed record Diagnostic(
    Severity Severity,
    string Code,
    string Message,
    SourceSpan Span)
{
    public override string ToString() =>
        $"{Span}: {Severity.ToString().ToLowerInvariant()} {Code}: {Message}";
}
