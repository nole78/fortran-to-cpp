using Fortran2Cpp.Core.Diagnostics;
using Shouldly;
using static Fortran2Cpp.Tests.Cli.CliTestHelpers;

namespace Fortran2Cpp.Tests.Cli.Commands;

/// <summary>
/// <c>explain [code]</c> (issue #79): without an argument, a list of all codes with titles; with a code, the full text
/// of the explanation; an unknown code is a usage error (code 1). It needs no compilers and no input file.
/// </summary>
public sealed class ExplainCommandTests
{
    [Fact]
    public async Task Explain_NoArgument_ShouldListEveryCodeWithTitleAndReturnSuccess()
    {
        // Act
        var result = await Run("explain");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        foreach (var (code, title) in DiagnosticCodes.All())
        {
            var line = result.Stdout.Split('\n').FirstOrDefault(l => l.StartsWith(code, StringComparison.Ordinal));
            line.ShouldNotBeNull($"the list does not contain {code}");
            line.ShouldContain(title);
        }
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Explain_KnownCode_ShouldWriteExplanationAndReturnSuccess()
    {
        // Act
        var result = await Run("explain", "F2C3003");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldContain("F2C3003: Unsupported array shape or section");
        result.Stdout.ShouldContain("## Help");
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Explain_LowercaseCode_ShouldWriteSameExplanationAsUppercase()
    {
        // Arrange
        var upper = await Run("explain", "F2C3003");

        // Act
        var lower = await Run("explain", "f2c3003");

        // Assert
        lower.ExitCode.ShouldBe(ExpectedExitCode.Success);
        lower.Stdout.ShouldBe(upper.Stdout);
    }

    [Fact]
    public async Task Explain_EveryCode_ShouldReturnSuccess()
    {
        // Act + Assert
        foreach (var (code, _) in DiagnosticCodes.All())
        {
            var result = await Run("explain", code);
            result.ExitCode.ShouldBe(ExpectedExitCode.Success, code);
            result.Stdout.ShouldContain(code);
        }
    }

    [Theory]
    [InlineData("F2C0000")]
    [InlineData("nepoznato")]
    public async Task Explain_UnknownCode_ShouldReturnIncorrectUseWithMessageOnStderr(string code)
    {
        // Act
        var result = await Run("explain", code);

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldContain(code);
        result.Stdout.ShouldBeEmpty();
        result.ShouldNotContainStackTrace();
    }

    [Fact]
    public async Task Explain_TooManyArguments_ShouldReturnIncorrectUse()
    {
        // Act
        var result = await Run("explain", "F2C3003", "F2C3001");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
    }

    [Fact]
    public async Task Explain_Help_ShouldBeListedInRootHelp()
    {
        // Act
        var result = await Run("--help");

        // Assert
        result.Stdout.ShouldContain("explain");
    }
}
