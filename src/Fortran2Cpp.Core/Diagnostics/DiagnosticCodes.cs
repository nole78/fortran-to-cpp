using System.ComponentModel;
using System.Reflection;

namespace Fortran2Cpp.Core.Diagnostics;

/// <summary>
/// Stable diagnostic codes. A code is never changed or reused;
/// new rules get a new code. A code's title is the <c>[Description]</c> on the constant, and its explanation is in
/// docs/diagnostics/&lt;code&gt;.md (one file per code; a test requires both).
///
/// Ranges:
///   F2C1xxx  preprocessing and parsing      (front end)
///   F2C2xxx  semantics                      (front end)
///   F2C3xxx  unsupported constructs         (front end, UnsupportedDetector)
///   F2C4xxx  code generation                (back end)
///   F2C5xxx  verification                   (back end)
///   F2C9xxx  bugs in the tool itself
/// </summary>
public static class DiagnosticCodes
{
    // 1xxx: preprocessing and parsing
    [Description("Syntax error")]
    public const string SyntaxError = "F2C1001";
    [Description("Unterminated continuation line")]
    public const string UnterminatedContinuation = "F2C1002";
    [Description("Invalid INTENT")]
    public const string InvalidIntent = "F2C1003";
    [Description("END name does not match the unit name")]
    public const string EndNameMismatch = "F2C1004";

    // 2xxx: semantika
    [Description("Undeclared name with IMPLICIT NONE")]
    public const string UndeclaredName = "F2C2001";        // uz IMPLICIT NONE
    [Description("Duplicate declaration")]
    public const string DuplicateDeclaration = "F2C2002";
    [Description("Name got an implicit type")]
    public const string ImplicitlyTyped = "F2C2003";       // Info: the name got an implicit type
    [Description("Assignment to a PARAMETER constant")]
    public const string AssignToParameter = "F2C2004";
    [Description("Wrong number of arguments or indexes")]
    public const string ArgumentCountMismatch = "F2C2005";
    [Description("Type mismatch")]
    public const string TypeMismatch = "F2C2006";
    [Description("PARAMETER value is not a constant expression")]
    public const string NonConstantParameter = "F2C2007";
    [Description("Assignment to an INTENT(IN) argument")]
    public const string AssignToIntentIn = "F2C2008";   // assignment to an intent(in) dummy argument
    [Description("EXIT or CYCLE outside a loop")]
    public const string ExitOutsideLoop = "F2C2009";   // exit/cycle van petlje
    [Description("RETURN in the main program")]
    public const string ReturnInMainProgram = "F2C2010";
    [Description("External function shadows an intrinsic")]
    public const string IntrinsicShadow = "F2C2011";       // Warning: an external function named after an intrinsic

    // 3xxx: unsupported
    [Description("Unsupported statement or attribute")]
    public const string UnsupportedStatement = "F2C3001";  // GOTO, COMMON, EQUIVALENCE, FORMAT...
    [Description("Unsupported kind or character length")]
    public const string UnsupportedKind = "F2C3002";       // integer(kind=8), real(8)
    [Description("Unsupported array shape or section")]
    public const string UnsupportedArrayShape = "F2C3003"; // a(:), a(*), rank > 2
    [Description("Unsupported input/output form")]
    public const string UnsupportedIo = "F2C3004";         // WRITE(10,*), formatted output
    [Description("Unsupported procedure argument")]
    public const string UnsupportedArgument = "F2C3005";   // call s(a(2), 3) when the parameter is an array

    // 4xxx: code generation
    [Description("Conversion may lose information")]
    public const string LossyConversion = "F2C4001";       // Warning: npr. real → integer dodela
    [Description("Construct not supported by code generation")]
    public const string CodeGenUnsupportedNode = "F2C4002"; // Unsupported: the parser supports it, CodeGen does not yet (e.g. NameOrCall)

    // 5xxx: verifikacija
    [Description("gfortran could not compile the program")]
    public const string FortranCompileFailed = "F2C5001";
    [Description("g++ could not compile the translation")]
    public const string CppCompileFailed = "F2C5002";
    [Description("Program output differs")]
    public const string OutputMismatch = "F2C5003";
    [Description("Exit code differs")]
    public const string ExitCodeMismatch = "F2C5004";
    [Description("Program run timed out")]
    public const string Timeout = "F2C5005";
    [Description("Cannot create the build folder")]
    public const string OutputDirectoryFailed = "F2C5006";
    [Description("Cannot start the program")]
    public const string ProgramStartFailed = "F2C5007";
    [Description("Cannot read the input file")]
    public const string InputFileFailed  = "F2C5008";

    // 9xxx: internal tool errors
    [Description("Internal tool error")]
    public const string InternalError = "F2C9001";

    /// <summary>All codes with their titles (<c>[Description]</c>), sorted by code.</summary>
    public static IReadOnlyList<(string Code, string Title)> All() => Entries.Value;

    /// <summary>The code's title; the code is compared case-insensitively.</summary>
    /// <returns><c>false</c> if the code does not exist.</returns>
    public static bool TryGetTitle(string code, out string title)
    {
        foreach (var entry in Entries.Value)
        {
            if (string.Equals(entry.Code, code, StringComparison.OrdinalIgnoreCase))
            {
                title = entry.Title;
                return true;
            }
        }

        title = "";
        return false;
    }

    private static readonly Lazy<IReadOnlyList<(string Code, string Title)>> Entries = new(() =>
        typeof(DiagnosticCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (
                Code: (string)f.GetRawConstantValue()!,
                Title: f.GetCustomAttribute<DescriptionAttribute>()?.Description ?? ""))
            .OrderBy(e => e.Code, StringComparer.Ordinal)
            .ToList());
}
