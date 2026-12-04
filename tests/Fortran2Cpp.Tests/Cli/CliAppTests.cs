using Shouldly;
using static Fortran2Cpp.Tests.Cli.CliTestHelpers;

namespace Fortran2Cpp.Tests.Cli;

/// <summary>
/// Ulaz alata (<c>CliApp</c>): komande, <c>--help</c> i greške upotrebe (#39, <c>docs/odluke.md</c> CLI #1).
/// Sve ide u prosleđene writer-e, ne na pravu konzolu.
/// </summary>
public sealed class CliAppTests
{
    [Fact]
    public async Task StartCli_Help_ShouldReturnSuccess()
    {
        // Act
        var result = await Run("--help");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
    }

    [Theory]
    [InlineData("convert")]
    [InlineData("verify")]
    public async Task StartCli_Help_ShouldListCommandOnGivenStdout(string command)
    {
        // Act
        var result = await Run("--help");

        // Assert
        result.Stdout.ShouldContain(command);
    }

    [Theory]
    [InlineData("convert")]
    [InlineData("verify")]
    public async Task StartCli_CommandHelp_ShouldReturnSuccessAndWriteUsage(string command)
    {
        // Act
        var result = await Run(command, "--help");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.Success);
        result.Stdout.ShouldContain(command);
    }

    [Fact]
    public async Task StartCli_UnknownCommand_ShouldReturnIncorrectUse()
    {
        // Act
        var result = await Run("translate", "x.f90");

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
        result.Stderr.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task StartCli_NoArguments_ShouldReturnIncorrectUse()
    {
        // Act
        var result = await Run();

        // Assert
        result.ExitCode.ShouldBe(ExpectedExitCode.IncorrectUse);
    }
}
