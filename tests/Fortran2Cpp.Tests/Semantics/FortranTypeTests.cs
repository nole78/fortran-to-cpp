using Fortran2Cpp.Core.Semantics;
using Fortran2Cpp.Core.Ast;
using Xunit;

namespace Fortran2Cpp.Tests.Semantics;

public class FortranTypeTests
{
    [Fact]
    public void ToString_scalar_does_not_recurse() =>
        Assert.Equal("INTEGER", FortranType.Integer.ToString());

    [Fact]
    public void ToString_double_precision() =>
        Assert.Equal("DOUBLE PRECISION", FortranType.Double.ToString());

    [Fact]
    public void ToString_character_with_length() =>
        Assert.Equal("CHARACTER(len=20)", FortranType.Character(20).ToString());

    [Fact]
    public void ToString_character_assumed_length() =>
        Assert.Equal("CHARACTER(len=*)", FortranType.Character(null).ToString());

    [Fact]
    public void ToString_array_shows_rank()
    {
        var one = new ArrayDim(new IntLiteral(1, "1", SourceSpan.None), new IntLiteral(10, "10", SourceSpan.None));
        var t = FortranType.Real.WithDims(one, one);
        Assert.Equal("REAL, rank 2", t.ToString());
    }

    [Fact]
    public void ToString_is_safe_in_interpolated_message() =>
        Assert.Contains("INTEGER", $"{FortranType.Integer} is not supported");
}