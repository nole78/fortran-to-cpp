namespace Fortran2Cpp.Verification;

public sealed record ProgramRunnerOutput(string StdOut, string StdErr, int? ExitCode, ProgramStatus Status);
