namespace Fortran2Cpp.Verification.Comparison;

public sealed record OutputDifference(int TokenIdx, string? ExpectedToken, string? ActualToken);

public sealed record ExitCodeDifference(int ExpectedExitCode, int ActualExitCode);

public sealed record StopMessageDifference(string? ExpectedMessage, string? ActualMessage);