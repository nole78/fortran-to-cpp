namespace Fortran2Cpp.Verification.Comparison;

public sealed record ComparisonResult(TokenDifference? TokenDifference, ExitCodeDifference? ExitCodeDifference, StopMessageDifference? StopMessageDifference)
{
    public bool IsMatch => TokenDifference is null && ExitCodeDifference is null && StopMessageDifference is null;
}