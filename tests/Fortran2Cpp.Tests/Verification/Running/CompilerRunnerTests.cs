using System.Text;
using System.Text.RegularExpressions;
using CliWrap;
using CliWrap.Buffered;
using Fortran2Cpp.Core.Diagnostics;
using Fortran2Cpp.Verification;
using Fortran2Cpp.Verification.Running;
using Shouldly;

namespace Fortran2Cpp.Tests.Verification;

/// <summary>
/// Jedan od testova menja PATH celog procesa, pa se ova kolekcija ne izvršava paralelno sa drugima.
/// </summary>
[CollectionDefinition(nameof(CompilerRunnerCollection), DisableParallelization = true)]
public class CompilerRunnerCollection;

/// <summary>
/// Testovi za CompilerRunner. Pozivaju prave kompajlere, pa traže gfortran i g++.
/// </summary>
[Collection(nameof(CompilerRunnerCollection))]
[Trait("Category", "E2E")]
public sealed class CompilerRunnerTests : IDisposable
{
    private const string ValidFortran = """
        program ok
          implicit none
          print *, 'ok'
        end program ok
        """;

    private const string ValidCpp = """
        int main() { return 0; }
        """;

    private const string InvalidFortran = """
        program bad
          implicit none
          x = 1
        end program bad
        """;

    private const string InvalidCpp = """
        int main() { return missing; }
        """;

    // Program koji koristi runtime, pa i iostream iz libstdc++
    private const string RuntimeCpp = """
        #include "f2c/runtime.hpp"
        int main()
        {
            f2c::Print() << "ok";
            return 0;
        }
        """;

    // Ime deljene biblioteke u izvršnom fajlu: libstdc++.so.6 na Linux-u, libstdc++-6.dll na Windows-u
    private static readonly Regex SharedLibstdcpp = new(@"libstdc\+\+(\.so|-\d+\.dll)");
    private static readonly Regex SharedLibgfortran = new(@"libgfortran(\.so|-\d+\.dll)");

    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string RuntimePath = Path.Combine(RepoRoot, "runtime");

    private readonly string _workDir =
        Directory.CreateTempSubdirectory("f2c-compiler-runner-").FullName;

    private readonly DiagnosticBag _diagnostics = new();

    public static TheoryData<string> InvalidFortranSources => new()
    {
        // sintaksna greška
        "program bad\n  print *, (1 +\nend program bad\n",
        // nedeklarisano ime uz implicit none
        InvalidFortran,
        // neslaganje tipova
        "program bad\n  implicit none\n  integer :: i\n  i = 'tekst'\nend program bad\n",
        // poziv potprograma koji ne postoji (greška linkera)
        "program bad\n  implicit none\n  call nema_me()\nend program bad\n",
        // prazan ulaz
        "",
    };

    public static TheoryData<string> InvalidCppSources => new()
    {
        // sintaksna greška
        "int main() { return 0 }\n",
        // nedeklarisano ime
        InvalidCpp,
        // header koji ne postoji
        "#include \"f2c/nema_me.hpp\"\nint main() { return 0; }\n",
        // funkcija bez definicije (greška linkera)
        "void nema_me();\nint main() { nema_me(); return 0; }\n",
        // prazan ulaz
        "",
    };

    public void Dispose() => Directory.Delete(_workDir, recursive: true);

    // Fortran: uspešno kompajliranje

    [Fact]
    public async Task RunFortranCompiler_ValidSource_ShouldReturnTrue()
    {
        // Arrange
        var source = WriteSource("ok.f90", ValidFortran);

        // Act
        var success = await CreateRunner().RunFortranCompiler(source, ExecutablePath("fortran"));

        // Assert
        success.ShouldBeTrue();
    }

    [Fact]
    public async Task RunFortranCompiler_ValidSource_ShouldCreateRunnableExecutable()
    {
        // Arrange
        var source = WriteSource("ok.f90", ValidFortran);
        var executable = ExecutablePath("fortran");

        // Act
        await CreateRunner().RunFortranCompiler(source, executable);

        // Assert
        var run = await Run(executable);
        run.ExitCode.ShouldBe(0);
        run.StandardOutput.Trim().ShouldBe("ok");
    }

    [Fact]
    public async Task RunFortranCompiler_ValidSource_ShouldNotAddDiagnostics()
    {
        // Arrange
        var source = WriteSource("ok.f90", ValidFortran);

        // Act
        await CreateRunner().RunFortranCompiler(source, ExecutablePath("fortran"));

        // Assert
        _diagnostics.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunFortranCompiler_DemoProgram_ShouldReturnTrue()
    {
        // Arrange
        var source = Path.Combine(RepoRoot, "tests", "Fortran2Cpp.Tests", "Verification", "Fixtures", "demo-runtime", "main.f90");

        // Act
        var success = await CreateRunner().RunFortranCompiler(source, ExecutablePath("fortran"));

        // Assert
        success.ShouldBeTrue();
    }

    [Fact]
    public async Task RunFortranCompiler_MissingDestinationDirectory_ShouldCreateIt()
    {
        // Arrange
        var source = WriteSource("ok.f90", ValidFortran);
        var executable = ExecutablePath(Path.Combine("build", "nested", "fortran"));

        // Act
        await CreateRunner().RunFortranCompiler(source, executable);

        // Assert
        File.Exists(executable).ShouldBeTrue();
    }

    [Fact]
    public async Task RunFortranCompiler_PathsWithSpaces_ShouldReturnTrue()
    {
        // Arrange
        var source = WriteSource(Path.Combine("folder sa razmakom", "moj program.f90"), ValidFortran);
        var executable = ExecutablePath(Path.Combine("izlazni folder", "moj program"));

        // Act
        var success = await CreateRunner().RunFortranCompiler(source, executable);

        // Assert
        success.ShouldBeTrue();
    }

    // Fortran: neuspešno kompajliranje

    [Theory]
    [MemberData(nameof(InvalidFortranSources))]
    public async Task RunFortranCompiler_InvalidSource_ShouldReturnFalse(string code)
    {
        // Arrange
        var source = WriteSource("bad.f90", code);

        // Act
        var success = await CreateRunner().RunFortranCompiler(source, ExecutablePath("fortran"));

        // Assert
        success.ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(InvalidFortranSources))]
    public async Task RunFortranCompiler_InvalidSource_ShouldAddFortranCompileFailedError(string code)
    {
        // Arrange
        var source = WriteSource("bad.f90", code);

        // Act
        await CreateRunner().RunFortranCompiler(source, ExecutablePath("fortran"));

        // Assert
        ShouldContainSingleError(DiagnosticCodes.FortranCompileFailed);
    }

    [Fact]
    public async Task RunFortranCompiler_MissingSourceFile_ShouldAddFortranCompileFailedError()
    {
        // Arrange
        var source = Path.Combine(_workDir, "nema_me.f90");

        // Act
        var success = await CreateRunner().RunFortranCompiler(source, ExecutablePath("fortran"));

        // Assert
        success.ShouldBeFalse();
        ShouldContainSingleError(DiagnosticCodes.FortranCompileFailed);
    }

    [Fact]
    public async Task RunFortranCompiler_CompilerNotOnPath_ShouldAddFortranCompileFailedError()
    {
        // Arrange
        var source = WriteSource("ok.f90", ValidFortran);

        // Act
        var success = await WithEmptyPath(
            () => CreateRunner().RunFortranCompiler(source, ExecutablePath("fortran")));

        // Assert
        success.ShouldBeFalse();
        ShouldContainSingleError(DiagnosticCodes.FortranCompileFailed);
    }

    // C++: uspešno kompajliranje

    [Fact]
    public async Task RunCppCompiler_ValidSource_ShouldReturnTrue()
    {
        // Arrange
        var source = WriteSource("ok.cpp", ValidCpp);

        // Act
        var success = await CreateRunner().RunCppCompiler(source, ExecutablePath("cpp"));

        // Assert
        success.ShouldBeTrue();
    }

    [Fact]
    public async Task RunCppCompiler_ValidSource_ShouldCreateRunnableExecutable()
    {
        // Arrange
        var source = WriteSource("exit.cpp", "int main() { return 7; }\n");
        var executable = ExecutablePath("cpp");

        // Act
        await CreateRunner().RunCppCompiler(source, executable);

        // Assert
        var run = await Run(executable);
        run.ExitCode.ShouldBe(7);
    }

    [Fact]
    public async Task RunCppCompiler_ValidSource_ShouldNotAddDiagnostics()
    {
        // Arrange
        var source = WriteSource("ok.cpp", ValidCpp);

        // Act
        await CreateRunner().RunCppCompiler(source, ExecutablePath("cpp"));

        // Assert
        _diagnostics.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunCppCompiler_SourceWithWarningsOnly_ShouldSucceedWithoutErrors()
    {
        // Arrange: upozorenje kompajlera nije greška
        var source = WriteSource("warn.cpp", "#warning namerno upozorenje\nint main() { return 0; }\n");

        // Act
        var success = await CreateRunner().RunCppCompiler(source, ExecutablePath("cpp"));

        // Assert
        success.ShouldBeTrue();
        _diagnostics.HasErrors.ShouldBeFalse();
    }

    [Fact]
    public async Task RunCppCompiler_DemoProgramUsingRuntime_ShouldReturnTrue()
    {
        // Arrange
        var source = Path.Combine(RepoRoot, "tests", "Fortran2Cpp.Tests", "Verification", "Fixtures", "demo-runtime", "main.cpp");

        // Act
        var success = await CreateRunner().RunCppCompiler(source, ExecutablePath("cpp"));

        // Assert
        success.ShouldBeTrue();
    }

    [Fact]
    public async Task RunCppCompiler_AnySource_ShouldCompileAsCpp20()
    {
        // Arrange
        var source = WriteSource("std.cpp", """
            #if __cplusplus < 202002L
            #error potreban je C++20
            #endif
            int main() { return 0; }
            """);

        // Act
        var success = await CreateRunner().RunCppCompiler(source, ExecutablePath("cpp"));

        // Assert
        success.ShouldBeTrue();
    }

    [Fact]
    public async Task RunCppCompiler_ValidSource_ShouldIncludeDebugInfo()
    {
        // Arrange
        var source = WriteSource("ok.cpp", ValidCpp);
        var executable = ExecutablePath("cpp");

        // Act
        await CreateRunner().RunCppCompiler(source, executable);

        // Assert: -g dodaje DWARF sekcije u izvršni fajl
        var content = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(executable));
        content.Contains(".debug_info").ShouldBeTrue();
    }

    [Fact]
    public async Task RunCppCompiler_ArrayIndexOutOfBounds_ShouldBuildExecutableWithBoundsCheck()
    {
        // Arrange: odluke.md, runtime #5 (provera granica radi samo u Debug build-u)
        var source = WriteSource("bounds.cpp", """
            #include "f2c/runtime.hpp"
            int main()
            {
                f2c::Array<int, 1> a(3);
                a(4) = 1;
                return 0;
            }
            """);
        var executable = ExecutablePath("cpp");

        // Act
        await CreateRunner().RunCppCompiler(source, executable);

        // Assert
        var run = await Run(executable);
        run.ExitCode.ShouldNotBe(0);
    }

    [Fact]
    public async Task RunCppCompiler_MissingDestinationDirectory_ShouldCreateIt()
    {
        // Arrange
        var source = WriteSource("ok.cpp", ValidCpp);
        var executable = ExecutablePath(Path.Combine("build", "nested", "cpp"));

        // Act
        await CreateRunner().RunCppCompiler(source, executable);

        // Assert
        File.Exists(executable).ShouldBeTrue();
    }

    [Fact]
    public async Task RunCppCompiler_PathsWithSpaces_ShouldReturnTrue()
    {
        // Arrange
        var runtimeCopy = Path.Combine(_workDir, "runtime sa razmakom");
        CopyDirectory(RuntimePath, runtimeCopy);
        var source = WriteSource(
            Path.Combine("folder sa razmakom", "moj program.cpp"),
            "#include \"f2c/runtime.hpp\"\nint main() { return 0; }\n");
        var executable = ExecutablePath(Path.Combine("izlazni folder", "moj program"));

        // Act
        var success = await CreateRunner(runtimeCopy).RunCppCompiler(source, executable);

        // Assert
        success.ShouldBeTrue();
    }

    // C++: neuspešno kompajliranje

    [Theory]
    [MemberData(nameof(InvalidCppSources))]
    public async Task RunCppCompiler_InvalidSource_ShouldReturnFalse(string code)
    {
        // Arrange
        var source = WriteSource("bad.cpp", code);

        // Act
        var success = await CreateRunner().RunCppCompiler(source, ExecutablePath("cpp"));

        // Assert
        success.ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(InvalidCppSources))]
    public async Task RunCppCompiler_InvalidSource_ShouldAddCppCompileFailedError(string code)
    {
        // Arrange
        var source = WriteSource("bad.cpp", code);

        // Act
        await CreateRunner().RunCppCompiler(source, ExecutablePath("cpp"));

        // Assert
        ShouldContainSingleError(DiagnosticCodes.CppCompileFailed);
    }

    [Fact]
    public async Task RunCppCompiler_MissingSourceFile_ShouldAddCppCompileFailedError()
    {
        // Arrange
        var source = Path.Combine(_workDir, "nema_me.cpp");

        // Act
        var success = await CreateRunner().RunCppCompiler(source, ExecutablePath("cpp"));

        // Assert
        success.ShouldBeFalse();
        ShouldContainSingleError(DiagnosticCodes.CppCompileFailed);
    }

    [Fact]
    public async Task RunCppCompiler_WrongRuntimePath_ShouldAddCppCompileFailedError()
    {
        // Arrange
        var source = WriteSource("runtime.cpp", "#include \"f2c/runtime.hpp\"\nint main() { return 0; }\n");
        var runner = CreateRunner(Path.Combine(_workDir, "nema_runtime"));

        // Act
        var success = await runner.RunCppCompiler(source, ExecutablePath("cpp"));

        // Assert
        success.ShouldBeFalse();
        ShouldContainSingleError(DiagnosticCodes.CppCompileFailed);
    }

    [Fact]
    public async Task RunCppCompiler_CompilerNotOnPath_ShouldAddCppCompileFailedError()
    {
        // Arrange
        var source = WriteSource("ok.cpp", ValidCpp);

        // Act
        var success = await WithEmptyPath(
            () => CreateRunner().RunCppCompiler(source, ExecutablePath("cpp")));

        // Assert
        success.ShouldBeFalse();
        ShouldContainSingleError(DiagnosticCodes.CppCompileFailed);
    }

    // Izlazni folder ne može da se napravi

    [Fact]
    public async Task RunFortranCompiler_DestinationDirectoryIsFile_ShouldAddOutputDirectoryFailedError()
    {
        // Arrange: na mestu izlaznog foldera već postoji fajl
        var source = WriteSource("ok.f90", ValidFortran);
        WriteSource("zauzeto", "");

        // Act
        var success = await CreateRunner().RunFortranCompiler(
            source, ExecutablePath(Path.Combine("zauzeto", "fortran")));

        // Assert
        success.ShouldBeFalse();
        ShouldContainSingleError(DiagnosticCodes.OutputDirectoryFailed);
    }

    [Fact]
    public async Task RunCppCompiler_DestinationDirectoryIsFile_ShouldAddOutputDirectoryFailedError()
    {
        // Arrange: na mestu izlaznog foldera već postoji fajl
        var source = WriteSource("ok.cpp", ValidCpp);
        WriteSource("zauzeto", "");

        // Act
        var success = await CreateRunner().RunCppCompiler(
            source, ExecutablePath(Path.Combine("zauzeto", "cpp")));

        // Assert
        success.ShouldBeFalse();
        ShouldContainSingleError(DiagnosticCodes.OutputDirectoryFailed);
    }

    // Statičko linkovanje (odluke, Verifikacija #10)

    [Fact]
    public async Task RunFortranCompiler_StaticLinking_ShouldNotReferenceSharedLibgfortran()
    {
        // Arrange
        var source = WriteSource("ok.f90", ValidFortran);
        var executable = ExecutablePath("fortran");

        // Act
        var success = await CreateRunner(staticLinking: true).RunFortranCompiler(source, executable);

        // Assert
        success.ShouldBeTrue();
        (await ReferencesLibrary(executable, SharedLibgfortran)).ShouldBeFalse();
    }

    [Fact]
    public async Task RunFortranCompiler_DynamicLinking_ShouldReferenceSharedLibgfortran()
    {
        // Arrange: kontrola da provera iznad zaista vidi deljenu biblioteku
        var source = WriteSource("ok.f90", ValidFortran);
        var executable = ExecutablePath("fortran");

        // Act
        await CreateRunner(staticLinking: false).RunFortranCompiler(source, executable);

        // Assert
        (await ReferencesLibrary(executable, SharedLibgfortran)).ShouldBeTrue();
    }

    [Fact]
    public async Task RunCppCompiler_StaticLinking_ShouldNotReferenceSharedLibstdcpp()
    {
        // Arrange
        var source = WriteSource("ok.cpp", RuntimeCpp);
        var executable = ExecutablePath("cpp");

        // Act
        var success = await CreateRunner(staticLinking: true).RunCppCompiler(source, executable);

        // Assert
        success.ShouldBeTrue();
        (await ReferencesLibrary(executable, SharedLibstdcpp)).ShouldBeFalse();
    }

    [Fact]
    public async Task RunCppCompiler_DynamicLinking_ShouldReferenceSharedLibstdcpp()
    {
        // Arrange: kontrola da provera iznad zaista vidi deljenu biblioteku
        var source = WriteSource("ok.cpp", RuntimeCpp);
        var executable = ExecutablePath("cpp");

        // Act
        await CreateRunner(staticLinking: false).RunCppCompiler(source, executable);

        // Assert
        (await ReferencesLibrary(executable, SharedLibstdcpp)).ShouldBeTrue();
    }

    [Fact]
    public async Task RunFortranCompiler_DefaultOptions_ShouldLinkStaticallyOnlyOnWindows()
    {
        // Arrange
        var source = WriteSource("ok.f90", ValidFortran);
        var executable = ExecutablePath("fortran");

        // Act
        await CreateRunner().RunFortranCompiler(source, executable);

        // Assert
        (await ReferencesLibrary(executable, SharedLibgfortran)).ShouldBe(!OperatingSystem.IsWindows());
    }

    [Fact]
    public async Task RunCppCompiler_DefaultOptions_ShouldLinkStaticallyOnlyOnWindows()
    {
        // Arrange
        var source = WriteSource("ok.cpp", RuntimeCpp);
        var executable = ExecutablePath("cpp");

        // Act
        await CreateRunner().RunCppCompiler(source, executable);

        // Assert
        (await ReferencesLibrary(executable, SharedLibstdcpp)).ShouldBe(!OperatingSystem.IsWindows());
    }

    [Fact]
    public async Task RunFortranCompiler_ExecutableStartedWithoutCompilerOnPath_ShouldRun()
    {
        // Arrange: na Windows-u se DLL-ovi traže preko PATH-a, pa program ne sme da zavisi od njega
        var source = WriteSource("ok.f90", ValidFortran);
        var executable = ExecutablePath("fortran");
        await CreateRunner().RunFortranCompiler(source, executable);

        // Act
        var run = await Run(executable, EmptyPathDirectory());

        // Assert
        run.ExitCode.ShouldBe(0);
        run.StandardOutput.Trim().ShouldBe("ok");
    }

    [Fact]
    public async Task RunCppCompiler_ExecutableStartedWithoutCompilerOnPath_ShouldRun()
    {
        // Arrange: na Windows-u se DLL-ovi traže preko PATH-a, pa program ne sme da zavisi od njega
        var source = WriteSource("ok.cpp", RuntimeCpp);
        var executable = ExecutablePath("cpp");
        await CreateRunner().RunCppCompiler(source, executable);

        // Act
        var run = await Run(executable, EmptyPathDirectory());

        // Assert
        run.ExitCode.ShouldBe(0);
        run.StandardOutput.Trim().ShouldBe("ok");
    }

    // Zajednički DiagnosticBag

    [Fact]
    public async Task RunCompilers_BothFail_ShouldKeepBothDiagnostics()
    {
        // Arrange
        var fortran = WriteSource("bad.f90", InvalidFortran);
        var cpp = WriteSource("bad.cpp", InvalidCpp);
        var runner = CreateRunner();

        // Act
        await runner.RunFortranCompiler(fortran, ExecutablePath("fortran"));
        await runner.RunCppCompiler(cpp, ExecutablePath("cpp"));

        // Assert
        _diagnostics.Select(d => d.Code).ShouldBe(
            [DiagnosticCodes.FortranCompileFailed, DiagnosticCodes.CppCompileFailed]);
    }

    private CompilerRunner CreateRunner(string? runtimePath = null, bool? staticLinking = null) =>
        new(_diagnostics, runtimePath ?? RuntimePath, staticLinking);

    private string WriteSource(string relativePath, string code)
    {
        var path = Path.Combine(_workDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, code);
        return path;
    }

    private string ExecutablePath(string relativePath) =>
        Path.Combine(_workDir, OperatingSystem.IsWindows() ? relativePath + ".exe" : relativePath);

    private void ShouldContainSingleError(string code)
    {
        var diagnostic = _diagnostics.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe(code);
        diagnostic.Severity.ShouldBe(Severity.Error);
    }

    private static async Task<BufferedCommandResult> Run(string executable, string? path = null)
    {
        // Timeout: pogrešno preveden program ne sme da zaglavi testove
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var command = CliWrap.Cli.Wrap(executable)
            .WithValidation(CommandResultValidation.None);
        if (path is not null)
            command = command.WithEnvironmentVariables(env => env.Set("PATH", path));

        return await command.ExecuteBufferedAsync(timeout.Token);
    }

    // Ime deljene biblioteke je u izvršnom fajlu kao tekst (.dynstr na Linux-u, tabela importa na Windows-u)
    private static async Task<bool> ReferencesLibrary(string executable, Regex library) =>
        library.IsMatch(Encoding.Latin1.GetString(await File.ReadAllBytesAsync(executable)));

    private string EmptyPathDirectory() =>
        Directory.CreateDirectory(Path.Combine(_workDir, "prazan-path")).FullName;

    private async Task<T> WithEmptyPath<T>(Func<Task<T>> action)
    {
        var original = Environment.GetEnvironmentVariable("PATH");
        var emptyDir = Directory.CreateDirectory(Path.Combine(_workDir, "prazan-path")).FullName;
        Environment.SetEnvironmentVariable("PATH", emptyDir);
        try
        {
            return await action();
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", original);
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "runtime", "f2c", "runtime.hpp")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("runtime/f2c nije pronađen");
    }
}
