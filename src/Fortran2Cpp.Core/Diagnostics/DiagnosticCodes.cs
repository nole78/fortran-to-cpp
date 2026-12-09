namespace Fortran2Cpp.Core.Diagnostics;

/// <summary>
/// Stabilne šifre dijagnostika. Šifra se nikad ne menja niti ponovo koristi;
/// nova pravila dobijaju novu šifru. Spisak se održava i u docs/analiza.md.
///
/// Opsezi:
///   F2C1xxx  preprocesiranje i parsiranje   (Anja)
///   F2C2xxx  semantika                       (Anja)
///   F2C3xxx  nepodržani konstrukti           (Anja, UnsupportedDetector)
///   F2C4xxx  generisanje koda                (David)
///   F2C5xxx  verifikacija                    (David)
///   F2C9xxx  greške u samom alatu
/// </summary>
public static class DiagnosticCodes
{
    // 1xxx: preprocesiranje i parsiranje
    public const string SyntaxError = "F2C1001";
    public const string UnterminatedContinuation = "F2C1002";
    public const string InvalidIntent = "F2C1003";
    public const string EndNameMismatch = "F2C1004";

    // 2xxx: semantika
    public const string UndeclaredName = "F2C2001";        // uz IMPLICIT NONE
    public const string DuplicateDeclaration = "F2C2002";
    public const string ImplicitlyTyped = "F2C2003";       // Info: ime je dobilo implicitni tip
    public const string AssignToParameter = "F2C2004";
    public const string ArgumentCountMismatch = "F2C2005";
    public const string TypeMismatch = "F2C2006";
    public const string NonConstantParameter = "F2C2007";
    public const string AssignToIntentIn = "F2C2008";   // dodela dummy argumentu sa intent(in)
    public const string ExitOutsideLoop = "F2C2009";   // exit/cycle van petlje
    public const string ReturnInMainProgram = "F2C2010";
    public const string IntrinsicShadow = "F2C2011";       // Warning: eksterna funkcija sa imenom intrinsika

    // 3xxx: nepodržano
    public const string UnsupportedStatement = "F2C3001";  // GOTO, COMMON, EQUIVALENCE, FORMAT...
    public const string UnsupportedKind = "F2C3002";       // integer(kind=8), real(8)
    public const string UnsupportedArrayShape = "F2C3003"; // a(:), a(*), rank > 2
    public const string UnsupportedIo = "F2C3004";         // WRITE(10,*), formatirani izlaz
    public const string UnsupportedArgument = "F2C3005";   // call s(a(2), 3) kad je parametar niz

    // 4xxx: generisanje koda
    public const string LossyConversion = "F2C4001";       // Warning: npr. real → integer dodela
    public const string CodeGenUnsupportedNode = "F2C4002"; // Unsupported: parser ga podržava, CodeGen još ne (npr. NameOrCall)

    // 5xxx: verifikacija
    public const string FortranCompileFailed = "F2C5001";
    public const string CppCompileFailed = "F2C5002";
    public const string OutputMismatch = "F2C5003";
    public const string ExitCodeMismatch = "F2C5004";
    public const string Timeout = "F2C5005";
    public const string OutputDirectoryFailed = "F2C5006";
    public const string ProgramStartFailed = "F2C5007";
    public const string InputFileFailed  = "F2C5008";

    // 9xxx: interne greške alata
    public const string InternalError = "F2C9001";
}
