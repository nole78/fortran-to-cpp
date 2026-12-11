# CLAUDE.md

Fortran2Cpp translates a supported subset of Fortran to C++. The architecture is in [README.md](README.md), the plan and working rules in [CONTRIBUTING.md](CONTRIBUTING.md), and technical decisions in [docs/decisions.md](docs/decisions.md).

## The role of AI in this project

In this repo AI writes tests, documentation and comments, and, when the task asks for it, the implementation in `src/` and `runtime/`. It also helps with issues and PRs.

- You may change `src/`, `runtime/`, `tests/` and the documentation (`docs/`, `README.md`, `CONTRIBUTING.md`).
- Do what the task asks. If the task asks only for tests, do not write the implementation; if it asks for the implementation, tests come with it.
- In `samples/` you may add a new sample for a new construct (CONTRIBUTING, "A newly supported construct"). Do not change existing samples without asking, because E2E tests and expected diagnostics depend on them.
- Do not adapt a test to the code just to make it pass. If a test fails because the implementation is wrong, fix the implementation; if the test is wrong (does not follow the specification), say why before you change it.
- If your task is only a test, and something is missing in the implementation (e.g. a class or a method), write down what is missing and stop, instead of creating it.

## Writing code

### Before you start

- Read the sections of [docs/decisions.md](docs/decisions.md) that concern the part of the code you are changing. Decisions are binding: if the task asks for something that contradicts them, stop and ask, do not choose yourself.
- If a newer decision replaces an older one (marked *Superseded* or *Obsolete*), the newer one applies.
- The scope is one file, in a subset of Fortran 90 (`decisions.md`, "Scope for the final week"). Do not add support for multiple files, `MODULE`/`USE`, preprocessing or Fortran 2003+, unless the task explicitly asks for it.

### Structure and dependencies

- Projects: `Fortran2Cpp.Core` (parsing, semantics, CodeGen), `Fortran2Cpp.Verification` (compilers, comparison, report), `Fortran2Cpp.Cli` (commands), `Fortran2Cpp.Ai` (optional model).
- `Core` depends on nothing. `Verification` and `Ai` depend only on `Core`. Only `Cli` ties everything together.
- `CodeGen` uses only `Ast`, `Diagnostics` and `SemanticModel`, never `Parsing` or ANTLR types.
- The tool must work without `Fortran2Cpp.Ai` and without a running model. AI is turned on with an option and never changes exit codes or diagnostics.
- The namespace follows the folder: `src/Fortran2Cpp.Core/CodeGen/Statements/` → `Fortran2Cpp.Core.CodeGen.Statements`.
- `CodeGen/` has the folders `Generation/` (`CodeGenerator`, `CppWriter`, `TypeMapper` and everything else the emitters share), `Statements/`, `Declarations/` and `Expressions/` (emitters). A large emitter is split into `partial` files by topic (`StmtEmitter.DoLoop.cs`).

### Contract (AST, `SemanticModel`, diagnostics)

- `Ast/`, `Diagnostics/` and `Semantics/SemanticModel.cs` are the contract between the front end and the back end. A contract change goes through a PR reviewed by both, and is recorded in `decisions.md`.
- AST nodes are immutable `record`s with a `SourceSpan` and a faithful image of the syntax: no types and no resolved symbols (contract #1).
- CodeGen does not infer types itself: it reads every type from the `SemanticModel` (contract #6).

### Rules in code

- **Diagnostic or exception.** The question is: can the user's Fortran code reach that branch? (`decisions.md`, "CodeGen errors" #1, #2 and #5)
  - **It can** (wrong or unsupported Fortran): it is written to the `DiagnosticBag`, with a code from the matching range (contract #10), and work continues so that all errors are reported. In CodeGen a node the parser supports but CodeGen does not yet gets `F2C4002` (`CodeGenUnsupportedNode`) and the placeholder `/* unsupported */`. A new code is added to `DiagnosticCodes`.
  - **It cannot**, because that would be an inconsistency in the tool itself: an exception is thrown, so a bug does not slip through silently behind a placeholder or wrong code. Examples from CodeGen:
    - an enum value a `switch` does not know (`MapBinaryOp`, `TypeMapper`; `ArgumentOutOfRangeException` for `default` branches);
    - a `ConversionKind.Invalid` that reached CodeGen, when the analyzer should have rejected it (F2C2006);
    - `CHARACTER` without a length, a default value for an array, an expression without a type in the `SemanticModel`;
    - `CppWriter` closing a block that is not open.
  - The exception has a message that says what is inconsistent, and the method has `/// <exception>` in its comment. Use `NotSupportedException`, `InvalidOperationException` or `ArgumentOutOfRangeException` like the existing code, not a bare `Exception`.
  - Only the `Transpiler` catches exceptions and turns them into `F2C9001` (`InternalError`, severity `Error`), so the user gets a translation error (exit code 2), not a stack trace. Do not catch them along the way to let the tool continue.
- The generated C++ must give the same output and exit code as gfortran. If you cannot translate exactly, report `Unsupported`; never generate code that silently behaves differently.
- External programs are run through CliWrap, and arguments are given as a list, not as one string.
- `runtime/f2c/` is C++20, header-only, without dependencies, in `namespace f2c`. A runtime function is added only when C++ does not behave the same as gfortran (`decisions.md`, "More readable generated code" #4).
- Follow the style of the file you are changing. Comments and documentation are in English, as are names in code.

### Decisions

When you make a technical decision in code that `decisions.md` does not cover (the shape of generated code, a new diagnostic, a contract change, a new exit code), record it in `decisions.md` in that file's format: date, what was decided, *Why*, *Rejected*. Do not record small implementation details. If you are not sure whether something is a decision, ask.

## Tests are written from the specification, not from the code

A test says what the code **should** do. Sources of truth, in this order:

1. The issue the test relates to (goal, tasks, acceptance criterion).
2. `docs/decisions.md`: the contract (AST, `SemanticModel`, diagnostics) and the decisions on the runtime and CodeGen.
3. gfortran's behavior: the generated C++ must give the same output and exit code.

Read the implementation only to see names and signatures. When the code and the specification disagree, the test follows the specification, and you report the difference.

## Conventions

- xUnit (`[Fact]`, `[Theory]` with `[InlineData]`/`[MemberData]` for variants), Shouldly for checks, Verify for snapshots.
- One test class per tested class: `ExprEmitter` → `ExprEmitterTests`.
- Folder and namespace follow `src/`: `src/Fortran2Cpp.Core/CodeGen/Expressions/ExprEmitter.cs` → `tests/Fortran2Cpp.Tests/CodeGen/Expressions/ExprEmitterTests.cs`, `namespace Fortran2Cpp.Tests.CodeGen.Expressions;`. Tests for `Fortran2Cpp.Verification` go into `Verification/`.
- Test name: `Action_Condition_ExpectedResult`, in English, without diacritics. Examples: `CanGenerate_UnsupportedDiagnostic_ShouldBeFalse`, `EmitDoLoop_NegativeStep_ShouldCountDown`.
- The test body is split by the comments `// Arrange`, `// Act`, `// Assert`.
- A test that builds an AST has a `/// <summary>` above it with the Fortran code that AST represents.
- One test checks one behavior. Several cases of the same behavior go into a `[Theory]`.
- Cover the edge cases from the specification too (empty loop, negative step, a lower bound other than 1, empty input), not just the happy path.

## Kinds of tests

### Unit tests for CodeGen and Semantics

The AST and the `SemanticModel` are built by hand, without the parser. The pattern is in [tests/Fortran2Cpp.Tests/Semantics/SemanticModelTests.cs](tests/Fortran2Cpp.Tests/Semantics/SemanticModelTests.cs):

- `SourceSpan` through the helper method `L(line)`.
- The model through `SemanticModelBuilder`: `DeclareUnit`, `DeclareVariable`, `Bind`, `SetType`, `SetKind`, `SetConstant`.
- `SemanticModel` recognizes nodes by reference (contract #3): the same node object must be used both in the AST and in `Bind`/`SetType`. Two nodes with the same content are not the same key.
- Every expression CodeGen reads must have a type in the model (contract #6).

### Snapshot tests (Verify)

For generated C++ code: the test returns `Verify(cppText)`.

- `.verified.txt` files are committed, `.received.txt` files are in `.gitignore`.
- Never accept a new snapshot (renaming `.received` to `.verified`) without checking it. Mention a new or changed snapshot in the report, so a human reviews it.
- A snapshot does not replace a behavior check: a snapshot comes with an E2E or Shouldly check of what matters (e.g. that `**` is translated to `f2c::ipow`).

### Parser tests

Through `TestParser` ([tests/Fortran2Cpp.Tests/Parsing/TestParser.cs](tests/Fortran2Cpp.Tests/Parsing/TestParser.cs)): `ParseOk` when the input must pass, `Parse` with a `DiagnosticBag` when an error is expected.

### E2E tests

They compile and run Fortran and C++ (`gfortran`, `g++`), so they are slower and need the tools.

- Marked with `[Trait("Category", "E2E")]`.
- The samples are in `samples/free-form/`, and a hand-written Fortran/C++ pair is in `tests/Fortran2Cpp.Tests/Verification/Fixtures/demo-runtime/`.
- To check that the comparison catches an error, use a deliberately broken `.cpp` as a fixture in `tests/`, do not change the samples.

### Diagnostics

Errors are not thrown as exceptions, but written to the `DiagnosticBag`. A test checks the code (`DiagnosticCodes`) and the `Severity`, not the message text. The code ranges are in contract #10.

## Running

```bash
dotnet test
dotnet test --filter "Category!=E2E"
dotnet test --filter "FullyQualifiedName~CodeGen"
```

Before you finish, run the tests and state in the report: which tests you added, which pass, which fail and why (e.g. "fails because `ExprEmitter` does not exist yet"). When you change CodeGen, the runtime or verification, also run the E2E tests (`dotnet test` without a filter); if they cannot run (`gfortran` or `g++` is missing), say so. Also state which decisions you added or changed in `decisions.md`.

## Release

- Do not create or push git tags and do not start a release (`.github/workflows/release.yml` runs on a `v*` tag). A human does the release.
- Do not change `<Version>` in `.csproj` files, unless the task explicitly asks for it.

## PRs

The PR description follows [.github/pull_request_template.md](.github/pull_request_template.md): the same sections, in the same order, all filled in. `gh pr create --body` does not load the template itself, so fill it in by hand.

- Short and concrete: bullet points, no introduction and no repeating the issue.
- `Issue:` is `Closes #N`, so the issue is closed on merge.
- `Verification:` lists only what was actually run, and what was not checked.
