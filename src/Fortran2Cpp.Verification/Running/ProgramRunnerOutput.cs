namespace Fortran2Cpp.Verification.Running;

public sealed record ProgramRunnerOutput(string StdOut, string StdErr, int? ExitCode, ProgramStatus Status);
