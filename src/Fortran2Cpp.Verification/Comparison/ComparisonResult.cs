namespace Fortran2Cpp.Verification.Comparison;

public sealed record ComparisonResult(OutputDifference? OutputDifference, ExitCodeDifference? ExitCodeDifference, StopMessageDifference? StopMessageDifference)
{
    public bool IsMatch => OutputDifference is null && ExitCodeDifference is null && StopMessageDifference is null;
}