# Contributing

Thanks for your interest in Fortran2Cpp. This document covers how to contribute, who owns which part of the code, the development plan and the working rules. How the tool works and what the architecture looks like is described in [README.md](README.md).

## How to contribute

Contributions are welcome: bug reports, new samples, support for more Fortran constructs, documentation fixes.

### Reporting a bug or requesting a feature

1. Search the [existing issues](https://github.com/nole78/fortran-to-cpp/issues) first; someone may have reported it already. If so, add your case as a comment instead of opening a duplicate.
2. Open a new issue with:
   - a minimal Fortran program that shows the problem;
   - the command you ran (`fortran2cpp convert ...`, `fortran2cpp verify ...`) and the tool version (`<Version>` in `src/Fortran2Cpp.Cli/Fortran2Cpp.Cli.csproj`, or the release you installed);
   - what you expected and what happened: the diagnostic code (e.g. `F2C3001`), the exit code, or the difference reported by verification;
   - your `gfortran` and `g++` versions, if the problem involves compiling or verification.

Note that the scope is intentionally limited to a single file in a subset of Fortran 90 ([docs/decisions.md](docs/decisions.md), "Scope for the final week"). Requests for `MODULE`/`USE`, multiple files, preprocessing or Fortran 2003+ are out of scope for now.

### Working on an issue

1. Pick an open issue, or open one first for anything bigger than a small fix, so the approach can be agreed on before you write code.
2. Comment on the issue that you are working on it, so nobody else starts the same thing.
3. Fork the repository and create a branch from `main` with a short descriptive name, e.g. `fix/do-loop-negative-step` or `feat/intrinsic-trim`.
4. Read the sections of [docs/decisions.md](docs/decisions.md) that touch the code you are changing. The decisions there are binding; if your change needs a different one, raise it in the issue first.
5. Make the change together with tests (see "Tests" below), and run them:

   ```bash
   dotnet test --filter "Category!=E2E"   # fast, no compilers needed
   dotnet test                            # everything, needs gfortran and g++ on PATH
   ```

6. Open a pull request against `main`. The description follows [.github/pull_request_template.md](.github/pull_request_template.md), and the `Issue:` line is `Closes #N` so the issue closes on merge.
7. A maintainer reviews the PR. CI runs the build and all tests, including E2E; the PR is merged once CI passes and the review is approved.

### Commit messages

The history uses [Conventional Commits](https://www.conventionalcommits.org/) with the component as the scope, for example `feat(codegen): ...`, `fix(semantics): ...`, `docs(readme): ...`, `test(cli): ...`, `chore(release): ...`.

## Team and ownership

| Who | Role | Code |
|---|---|---|
| [@anja-sreckovic](https://github.com/anja-sreckovic) | Front end: understanding Fortran | `Grammar/`, `Preprocessing/`, `Parsing/`, `Semantics/` |
| [@nole78](https://github.com/nole78) | Back end: producing and checking C++ | `CodeGen/`, `runtime/`, `Fortran2Cpp.Verification/` (with the report) |
| Both | Contract and integration | `Ast/`, `Diagnostics/`, `Semantics/SemanticModel.cs`, `Transpiler.cs`, `Fortran2Cpp.Cli/`, `Fortran2Cpp.Ai/`, `samples/`, `docs/` |

In the architecture diagram in the README, purple is the front end (@anja-sreckovic), green is the back end (@nole78), and orange is shared.

The owner of a part is the person who develops it and has the final say on it. Anyone can change that code, but through a PR that the owner reviews.

## Contract (front end ↔ back end)

The contract is `Ast/`, `Diagnostics/` and `Semantics/SemanticModel.cs`. It is the only point where the two halves meet:

- The front end fills it in (`AstBuilder` builds the AST, `SemanticAnalyzer` builds the `SemanticModel`).
- The back end reads it (the emitters produce C++ from the AST and the `SemanticModel`).
- It was agreed on together in the first two days of week 1.
- After that it changes only through a PR that both owners review, and the change is recorded in `docs/decisions.md`.
- Back-end tests build the AST and the `SemanticModel` by hand, so they do not wait for the parser.

## Weekly plan

The file tags (`[1]`, `[3]`, `[later]`) in the README correspond to the phases. When part of the work moves, the schedule here applies.

> **2026-12-04:** after the presentation to the mentors, the scope was reduced to a single file in a subset of Fortran 90. Multiple files, preprocessing and Fortran 2003+ features were dropped, and the priority is readable generated code. Details are in [docs/decisions.md](docs/decisions.md) ("Scope for the final week" and "More readable generated code").

### Week 1: a single file (phase 1)

Goal: a finished contract, a front end for a single file, the runtime and the basis of verification. CodeGen and `convert` moved to week 2.

| Who | Tasks |
|---|---|
| Both (days 1–2) | Solution setup, CI, devcontainer. Contract: `AstNodes`, `SourceSpan`, `Diagnostic`, `DiagnosticBag`, `SemanticModel`. A corpus of 8–10 small programs with inputs. `docs/analiza.md` with the supported subset. |
| @anja-sreckovic | ANTLR integration and checking the grammar on the corpus (case, `&`). `SyntaxErrorListener`. `AstBuilder` for phase 1 constructs. `SemanticAnalyzer` for a single file: declarations, implicit types, array or call, `INTENT`. `UnsupportedDetector`. AST snapshot tests. |
| @nole78 | Runtime: `array.hpp`, `io.hpp`, `ops.hpp`, `strings.hpp`, `stop.hpp`. `CompilerRunner`, `ProgramRunner`, `OutputComparer`. |

### Week 2: CodeGen and CLI for a single file (end of phase 1)

Goal: the `samples/free-form/` corpus passes end to end (Fortran → C++ → g++ → comparison with gfortran), and the tool runs from the terminal on a single file.

| Who | Tasks |
|---|---|
| @anja-sreckovic | Loading all project files. `IncludeResolver` with `SourceMap`. Parsing `MODULE`, `USE`, `ONLY`, renames, `PUBLIC`/`PRIVATE`. A global symbol table. `ModuleGraph`: topological order and cycle detection. |
| @nole78 (CodeGen) | `Verifier` and the console report. `CppWriter`, `TypeMapper`, `ExprEmitter`, `StmtEmitter`, `DeclEmitter`, `CMakeGenerator`. Snapshot tests of the generated C++. |
| @nole78 (CLI, after CodeGen) | The `convert` and `verify` commands for a single file: options, diagnostic output, exit codes. |
| Both | Agreement on the contract for `MODULE` and `USE`. `Transpiler.cs` and the `convert` CLI command. |
| Both | The `samples/multi-file/` corpus: 3–4 projects with modules and one with a deliberate cycle. The `verify` command. |

The multi-file tasks (the front-end row above, the contract for `MODULE` and `USE`, the `samples/multi-file/` corpus) were dropped from scope on 2026-12-04.

### Week 3: finishing the subset, readable code, AI

Ordered by priority. The next step starts when the previous one is done.

| Step | Who | Tasks |
|---|---|---|
| 1 | @anja-sreckovic | Front-end fixes. The remaining parts of the Fortran 90 subset in the parser and the analyzer, including intrinsics (`Intrinsics.cs`: signatures, result types). |
| 1 | @nole78 | The remaining statements in CodeGen. Intrinsics that behave the same as in C++ are translated directly (`mod` → `%`). |
| 2 | @nole78 | More readable CodeGen: program variables local to `main()`, host variables as references for internal procedures, `DO` loops without `_step`/`_stop` when they are not needed. |
| 3 | Both | `Fortran2Cpp.Ai` (optional project): Ollama client, JSON name suggestions, applied through the symbol table, re-verification and fallback to the deterministic output. |
| 4 | Both | More readable diagnostic and report output, first without a model (direction in `decisions.md`, "Diagnostic and report output"). |
| 5 | Both | If time allows: function-level verification ([docs/verification-proposals.md](docs/verification-proposals.md)). |
| end | Both | README, demo script, presentation. |

## Initial setup

This was done once, at the start:

```bash
dotnet new sln -n Fortran2Cpp   # .NET 10 may create a .slnx; that is fine

dotnet new classlib -n Fortran2Cpp.Core         -o src/Fortran2Cpp.Core         -f net10.0
dotnet new classlib -n Fortran2Cpp.Verification -o src/Fortran2Cpp.Verification -f net10.0
dotnet new console  -n Fortran2Cpp.Cli          -o src/Fortran2Cpp.Cli          -f net10.0
dotnet new xunit    -n Fortran2Cpp.Tests        -o tests/Fortran2Cpp.Tests      -f net10.0
# Fortran2Cpp.Ai is created in week 3

dotnet sln add src/Fortran2Cpp.Core src/Fortran2Cpp.Verification src/Fortran2Cpp.Cli tests/Fortran2Cpp.Tests

dotnet add src/Fortran2Cpp.Verification reference src/Fortran2Cpp.Core
dotnet add src/Fortran2Cpp.Cli reference src/Fortran2Cpp.Core src/Fortran2Cpp.Verification
dotnet add tests/Fortran2Cpp.Tests reference src/Fortran2Cpp.Core src/Fortran2Cpp.Verification

dotnet add src/Fortran2Cpp.Core package Antlr4.Runtime.Standard
dotnet add src/Fortran2Cpp.Core package Antlr4BuildTasks
dotnet add src/Fortran2Cpp.Verification package CliWrap
dotnet add src/Fortran2Cpp.Cli package System.CommandLine
dotnet add src/Fortran2Cpp.Cli package Spectre.Console
dotnet add tests/Fortran2Cpp.Tests package Verify.Xunit
dotnet add tests/Fortran2Cpp.Tests package Shouldly
```

In week 3, `Microsoft.Extensions.AI` and `OllamaSharp` are added to `Fortran2Cpp.Ai`.

Notes:

- `Antlr4BuildTasks` generates the parser from `Fortran.g4` at build time. The `.csproj` gets `<Antlr4 Include="Grammar\Fortran.g4" />`; check whether it needs Java.
- `bin/`, `obj/`, the generated ANTLR code and `out/` go into `.gitignore`.
- Use the same devcontainer or Docker image, so the `gfortran` and `g++` versions match.
- CI: GitHub Actions on `ubuntu-latest`, with `gfortran` installed.

## Dependency rules

- `Core` does not depend on any other project.
- `Verification` and `Ai` depend only on `Core`.
- `Cli` is the only project that wires everything together.
- `CodeGen` uses only `Ast`, `Diagnostics` and `SemanticModel`, never `Parsing` or ANTLR types.

## Working rules

### Branches and PRs

- `main` is a protected branch and always builds.
- Work happens on feature branches named after the change: `feat/...`, `fix/...`, `docs/...`, `test/...`, `chore/...`.
- Every PR is reviewed by someone other than its author (the owner of the affected code, see "Team and ownership").
- A PR is ready to merge when the build and `dotnet test --filter "Category!=E2E"` pass, and the E2E tests pass in CI.

### A newly supported construct

1. Add a sample to `samples/free-form/`: a single `.f90` file, or, if the program uses `READ`, a folder with `main.f90` and `inputs/*.txt` (the layout is in [docs/decisions.md](docs/decisions.md)).
2. Add a snapshot test (AST and/or C++).
3. Update the supported subset table in the README.

### An unsupported construct

Add a sample to `samples/negative/` with the expected diagnostic code. The tool must never generate wrong code without a warning.

### Decisions

Every important technical decision goes into `docs/decisions.md`, with the date, what was decided, why, and which alternatives were rejected. The same applies to conclusions from meetings with the mentors.

### Code conventions

- AST nodes are immutable `record`s and each has a `SourceSpan`.
- The namespace follows the folder (`Verification/Comparison/` → `Fortran2Cpp.Verification.Comparison`).
- External programs are run through CliWrap, with arguments passed as a list, not as a single string (paths can contain spaces).
- Errors are not thrown as exceptions; they are written to the `DiagnosticBag`. Exceptions are only for bugs in the tool itself.
- Diagnostic codes are stable (e.g. `F2C1001`) and documented in `docs/diagnostics/` (one file per code).
- AST traversal uses `switch` pattern matching (`docs/decisions.md`, "Contract between the front end and the back end" #15).
- Comments, documentation and every message the tool prints are in English.

### Tests

- The framework is xUnit (`[Fact]`, `[Theory]`), with Shouldly for assertions and Verify for snapshot tests.
- One test class per class under test (`DiagnosticBag` → `DiagnosticBagTests`), in a folder that mirrors `src/` (`Semantics/`, `CodeGen/`...).
- Test names have the form `Action_Condition_ExpectedResult`, in English, e.g. `CanGenerate_UnsupportedDiagnostic_ShouldBeFalse` or `EmitDoLoop_NegativeStep_ShouldCountDown`.
- The test body is split by the comments `// Arrange`, `// Act`, `// Assert`.
- Tests that call real compilers or run programs are marked with `[Trait("Category", "E2E")]`.
