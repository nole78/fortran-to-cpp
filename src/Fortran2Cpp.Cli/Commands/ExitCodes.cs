namespace Fortran2Cpp.Cli.Commands;

public enum ExitCode
{
    Success = 0,
    IncorrectUse = 1,
    TranslationFailed = 2,
    VerificationFailed = 3,
    BuildFailed = 4,
    Timeout = 5
}