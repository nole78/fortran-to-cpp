using Fortran2Cpp.Verification.Comparison;

namespace Fortran2Cpp.Verification.Verifying;

public record VerifierOutput(string SampleName, 
    VerificationResult Result,
    string? InputFileName, 
    ComparisonResult? ComparisonResult);

public enum VerificationResult
{
    Match,
    Mismatch,
    Timeout,
    BuildFailed,
    RunFailed
}