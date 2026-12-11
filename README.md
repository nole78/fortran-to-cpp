# Fortran2Cpp

A tool that translates a supported subset of Fortran into functionally equivalent C++.

The tool translates a single Fortran file (a program with internal procedures) written in a subset of Fortran 90. It checks the generated code by running the original Fortran program and its translation on the same inputs and comparing the outputs. At the end it produces a report: what was translated, what was translated with a warning, and what is not supported.

> Status: work in progress (a 3-week internship project). The plan and the division of work are in [CONTRIBUTING.md](CONTRIBUTING.md).

## How it works

```
Fortran source → preprocessing → ANTLR (CST) → AstBuilder (AST)
              → SemanticAnalyzer (SemanticModel) → C++ emitters → C++ project
              → g++ build → comparison with gfortran output → report
```

1. **Preprocessing.** Joins lines continued with `&`. Diagnostics point to the original file and line.
2. **Parsing.** The ANTLR grammar produces a CST (parse tree). `AstBuilder` turns it into our AST: clean, immutable C# records independent of the grammar. If the grammar changes, only `AstBuilder` changes.
3. **Semantic analysis.** `SemanticAnalyzer` builds the symbol table, determines types (including implicit ones: names starting with I–N are `INTEGER`) and resolves ambiguities, e.g. whether `a(i)` is an array element or a function call. The result is a `SemanticModel`, which tells for every node which symbol it refers to and what its type is. Unsupported constructs (`GOTO`, `COMMON`...) get a diagnostic, not wrong code.
4. **Code generation.** Emitters translate the AST into C++. `PROGRAM` becomes `main()`, `SUBROUTINE` becomes a `void` function with arguments passed by reference, and `INTENT(IN)` becomes `const T&`. The runtime (`f2c/`) is copied next to the code, so the project builds with a single `g++` call.
5. **Verification.** The original program is compiled with `gfortran` and the translation with `g++` (Debug, so array bounds checking is on). Both run on the same inputs, with a time limit, and their output, exit code and `STOP` message are compared.
6. **Report.** Every phase writes diagnostics into a shared `DiagnosticBag`, from which the report is produced (console, JSON, HTML), with a mapping from Fortran lines to C++ lines.

### Out of scope

Multiple files (`MODULE`, `USE`, `INCLUDE`, external procedures in other files), preprocessing, and features from Fortran 2003 and later were dropped from the plan after agreeing with the mentors. The priority is readable generated code. The reasoning is in [docs/decisions.md](docs/decisions.md) ("Scope for the final week").

## Architecture

Solid arrows show data flow, and dashed arrows mean "uses the contract".

```mermaid
flowchart LR
    SRC[/"Fortran source<br/>.f90 file"/]

    subgraph CORE["Fortran2Cpp.Core"]
        PRE["Preprocessing<br/>continued lines"]
        PAR["Parsing<br/>ANTLR CST → AST"]
        SEM["Semantics<br/>symbols, types"]
        CON["Ast + Diagnostics<br/>(contract)"]
        GEN["CodeGen<br/>C++ emitter"]
    end

    RT["runtime/f2c<br/>C++ headers"]
    OUT[/"C++ project<br/>.cpp + f2c/"/]
    VER["Fortran2Cpp.Verification<br/>gfortran vs g++, report"]
    AI["Fortran2Cpp.Ai<br/>local model (Ollama)"]
    CLI["Fortran2Cpp.Cli<br/>convert, verify"]

    SRC --> PRE --> PAR --> SEM --> GEN --> OUT
    RT --> OUT
    OUT --> VER
    PAR -.-> CON
    SEM -.-> CON
    GEN -.-> CON
    AI -.-> CON
    CLI --> CORE
    CLI --> VER

    classDef fe fill:#EEEDFE,stroke:#534AB7,color:#26215C
    classDef be fill:#E1F5EE,stroke:#0F6E56,color:#04342C
    classDef shared fill:#FAECE7,stroke:#993C1D,color:#4A1B0C
    classDef io fill:#F1EFE8,stroke:#5F5E5A,color:#2C2C2A
    class PRE,PAR,SEM fe
    class GEN,RT,VER be
    class CON,AI,CLI shared
    class SRC,OUT io
```

| Color | Layer |
|---|---|
| Purple | Front end: understanding Fortran |
| Green | Back end: producing and checking C++ |
| Orange | Shared: contract, CLI, AI |

### Projects and dependencies

| Project | Role | Depends on |
|---|---|---|
| `Fortran2Cpp.Core` | All of the translation logic: preprocessing, parsing, semantics, code generation | nothing |
| `Fortran2Cpp.Verification` | Running compilers, comparing outputs, the report | `Core` |
| `Fortran2Cpp.Ai` | Optional local AI; the tool works without it | `Core` |
| `Fortran2Cpp.Cli` | Console application that wires everything together | everything |

Inside `Core`, `CodeGen` uses only `Ast`, `Diagnostics` and `SemanticModel`, never `Parsing` or ANTLR types.

### Contract

`Ast/`, `Diagnostics/` and `Semantics/SemanticModel.cs` form the contract between the front end and the back end:

- **AST:** immutable records, each with a `SourceSpan` (file, line, column).
- **SemanticModel:** node → symbol (variable, procedure, module) and type (`Integer`, `Real`, `Double`, `Logical`, `Character(len)`, dimensions, `Intent`).
- **Diagnostic:** `Severity` (`Info`, `Warning`, `Unsupported`, `Error`), code, message and `SourceSpan`.

```csharp
public abstract record Node(SourceSpan Span);
public abstract record Expr(SourceSpan Span) : Node(Span);
public abstract record Stmt(SourceSpan Span) : Node(Span);

public sealed record BinaryExpr(BinaryOp Op, Expr Left, Expr Right, SourceSpan Span) : Expr(Span);
public sealed record NameOrCall(string Name, ImmutableArray<Expr> Args, SourceSpan Span) : Expr(Span); // array or call, resolved by SemanticAnalyzer
public sealed record Assignment(Expr Target, Expr Value, SourceSpan Span) : Stmt(Span);
public sealed record DoLoop(string Var, Expr Start, Expr End, Expr? Step,
                            ImmutableArray<Stmt> Body, SourceSpan Span) : Stmt(Span);
```

### Runtime

`runtime/f2c/` is a small C++20 library (header-only, no dependencies) that is copied next to every generated project. Generated code includes only `f2c/runtime.hpp`. It covers what Fortran has and C++ lacks directly:

| Header | Contains | Fortran → C++ |
|---|---|---|
| `array.hpp` | `f2c::Array<T, Rank>`: indices from 1 or from a given lower bound, column-major layout, bounds checking in debug builds | `real :: m(2, 3)` → `Array<float, 2> m(2, 3);`<br>`real :: z(0:9)` → `Array<float, 1> z({Bounds(0, 9)});` |
| `strings.hpp` | `f2c::FixedString` for `CHARACTER(len=n)`: pads with blanks, truncates the excess, compares ignoring trailing blanks | `character(len=5) :: s` → `FixedString s(5);`<br>`s // t` → `concat(s, t)` |
| `io.hpp` | `PRINT *`, `WRITE(*,*)` and `READ *`, with number formatting as in gfortran and `T`/`F` for logical values | `print *, x, 'a'` → `Print() << x << "a";`<br>`read *, n` → `Read() >> n;` |
| `loop.hpp` | `f2c::tripCount`: the trip count of a `DO` loop with a `REAL` or `DOUBLE PRECISION` variable, using gfortran's formula | `do x = 0.0, 1.0, 0.1` → `for (long x_n = f2c::tripCount<float>(x, 1.0f, 0.1f); x_n > 0; x_n--, x += 0.1f)` |
| `ops.hpp` | `**` | `i ** n` → `ipow(i, n)`, `x ** y` → `rpow(x, y)` |
| `stop.hpp` | `STOP`, with the message and exit code as in gfortran | `stop 3` → `stop(3);` |

Intrinsics that behave the same in C++ as in gfortran are translated directly, without a runtime function: `mod(a, b)` → `a % b`, `sqrt(x)` → `std::sqrt(x)`. A runtime function is added only when C++ does not behave the same (e.g. `ipow`).

The reasoning (why C++20, why `std::vector`, why a `Print()` object...) is in [docs/decisions.md](docs/decisions.md).

Example translation:

```fortran
program demo
  implicit none
  integer :: i
  real :: a(5)
  do i = 1, 5
    a(i) = i ** 2
  end do
  print *, a(3)
end program
```

```cpp
#include "f2c/runtime.hpp"

using namespace f2c;

int main() {
	int i = 0;
	Array<float, 1> a(5);              // indices 1..5
	for (i = 1; i <= 5; ++i) {
		a(i) = static_cast<float>(ipow(i, 2));
	}
	Print() << a(3);                   // 9.00000000, as in gfortran
}
```

## Supported subset

| Phase | Constructs |
|---|---|
| `[1]` | `PROGRAM`, `SUBROUTINE`, `FUNCTION`, `CONTAINS`, `CALL`, `RECURSIVE`; `INTEGER`, `REAL`, `DOUBLE PRECISION`, `LOGICAL`, `CHARACTER`, `PARAMETER`, `IMPLICIT NONE` and implicit types; static 1D/2D arrays; `+ - * / **`, relational and logical operators; `IF / ELSE IF / ELSE`, `DO`, `DO WHILE`, `EXIT`, `CYCLE`; `PRINT *`, `WRITE(*,*)`, `READ *` |
| `[3]` | Math intrinsics (`MOD`, `ABS`, `SQRT`, `SUM`, `MIN`/`MAX`...) |
| Unsupported | `GOTO`, `COMMON`, `EQUIVALENCE`, `FORMAT`, pointers, derived types. Reported as `Unsupported`. |
| Out of scope | Multiple files (`MODULE`, `USE`, `INCLUDE`, external procedures in other files), preprocessing, fixed form (Fortran 77), features from Fortran 2003 and later |

Things to watch for when translating:

- `REAL` is `float`, and the literal `1.0` is single precision (`1.0f`). Double precision is `1.0d0`.
- The trip count of a `DO` loop is computed up front, `max((end - start + step) / step, 0)`, so changing the bounds in the body does not change the loop. After the loop the variable holds `start + trip_count * step`, which is `end + step` only when the step lands exactly on the end (`do i = 1, 10, 4` leaves `i = 13`, and an empty loop leaves `i = start`).
- All procedure arguments are passed by reference.

Details and reasoning are in [docs/decisions.md](docs/decisions.md), and the known limitations of subroutines and functions in [docs/limitations.md](docs/limitations.md).

## Verification and testing

The main method is differential testing: the original program and the translation run on the same inputs and their outputs are compared. Expected outputs are not stored in the repo; gfortran produces them on every run.

A sample without input is a single `.f90` file, and a sample that uses `READ` is a folder:

```
samples/free-form/
  01_hello.f90               # no input
  14_zbir/
    main.f90
    inputs/                  # each .txt is one stdin
      01_tipican.txt
      02_los_unos.txt
```

- A sample without `inputs/` runs once, with empty stdin, and a sample with `inputs/` runs once for each `inputs/*.txt`.
- Verification covers only the inputs that were tried.
- Three things are compared:
  - stdout, token by token. Spaces and line breaks are ignored, and the first difference is reported;
  - the program's exit code. A non-zero code is not an error by itself; what matters is that it is the same;
  - the `STOP` message on stderr. Other stderr lines are not compared.
- Tokens are currently compared as text. Comparing real numbers with a tolerance (e.g. 1e-5 for `REAL`, 1e-12 for `DOUBLE PRECISION`) is planned but not done yet.
- Inputs are chosen as follows:
  - equivalence classes (typical inputs);
  - boundary values (0, 1, an empty array, a loop with zero iterations, a negative step);
  - branch coverage (every `IF` in both branches, checked with `gfortran --coverage` + `gcov`);
  - random inputs with a fixed seed.
- `samples/negative/` checks that for unsupported code the tool reports the exact diagnostic instead of crashing.
- Unit and snapshot tests (xUnit + Verify) keep the approved AST and generated C++ for every sample.
- Possible stronger approaches (function-level verification, fuzzing, sanitizers, mutation testing) and a proposed order are in [docs/verification-proposals.md](docs/verification-proposals.md).

## Optional AI

A local model (Ollama, through `Microsoft.Extensions.AI`) suggests more readable variable and procedure names. The model is optional: the tool works without it, and the AI part is enabled separately. Model-assisted explanations of diagnostics are an open question (`docs/decisions.md`, "Diagnostic and report output"). The AI never writes code; it only returns suggestions as JSON. The tool applies them deterministically, through the symbol table, then compiles and verifies again. If verification fails, the deterministic output stays. That is why the AI cannot change the logic or the math.

## Requirements

- .NET 10 SDK
- `gfortran`, `g++` 11 or newer (the generated code is C++20)
- (optional) [Ollama](https://ollama.com) with a local model; the default is `qwen2.5-coder:7b` (`ollama pull qwen2.5-coder:7b`, about 4.7 GB), and a smaller one is chosen with `--ai-model qwen2.5-coder:3b`

## Usage

```bash
dotnet build

# translate a file or a sample folder into a project (<name>.cpp + f2c/), then verify the translation; without -o the C++ goes to stdout
# the verification report goes to stderr; --no-verify only translates (no gfortran or g++ needed)
dotnet run --project src/Fortran2Cpp.Cli -- convert samples/free-form/14_zbir -o out/14_zbir
dotnet run --project src/Fortran2Cpp.Cli -- convert samples/free-form/14_zbir --no-verify > 14_zbir.cpp
# optional readable name suggestions from a local Ollama model, falling back to deterministic names
# Ollama must be running and the chosen model pulled
# accepted name changes are printed to stderr as "AI name: old -> new"
dotnet run --project src/Fortran2Cpp.Cli -- convert samples/free-form/14_zbir --no-verify --ai-names
# --ai-timeout: how many seconds to wait for the model per unit (default 60); raise it on slow machines
dotnet run --project src/Fortran2Cpp.Cli -- convert samples/free-form/14_zbir --no-verify --ai-names --ai-timeout 180

# verify a translation: Fortran and C++ on the same inputs (the sample's inputs/ or --inputs) + report
dotnet run --project src/Fortran2Cpp.Cli -- verify samples/free-form/14_zbir out/14_zbir/14_zbir.cpp

# explain a diagnostic code (without an argument: list all codes); no compilers needed
dotnet run --project src/Fortran2Cpp.Cli -- explain F2C3003

# output: --style auto (default: pretty output when the output is a terminal), pretty or plain
dotnet run --project src/Fortran2Cpp.Cli -- convert samples/negative/array_section.f90 --style pretty

# build the generated project without the tool: just g++, with -I pointing to the folder that contains f2c/
g++ -std=c++20 -I out/14_zbir out/14_zbir/14_zbir.cpp -o out/14_zbir/14_zbir
./out/14_zbir/14_zbir < samples/free-form/14_zbir/inputs/01_tipican.txt

# tests (without the E2E tests that need compilers)
dotnet test --filter "Category!=E2E"

# all tests (need gfortran and g++ on PATH)
dotnet test
```

#### AI response cache

With `--ai-names` the tool stores the model's responses on disk, so the same input does not wait for the model again. One file is one unit (program or procedure), and the file name is a SHA-256 hash of the model and the prompt, so a change to the source or the prompt creates a new entry. Files are never deleted automatically.

- Linux: `~/.local/share/fortran2cpp/ai-cache/`
- macOS: `~/Library/Application Support/fortran2cpp/ai-cache/`
- Windows: `%LOCALAPPDATA%\fortran2cpp\ai-cache\`

Show the cache state and delete the entries (`*.json` in that folder); the next `convert --ai-names` asks the model again:

```bash
dotnet run --project src/Fortran2Cpp.Cli -- cache info
dotnet run --project src/Fortran2Cpp.Cli -- cache clear
```

### Installing as a tool (`fortran2cpp`)

The CLI is packaged as a .NET tool (NuGet package), so after installation it works as the `fortran2cpp` command from any folder. The package for every version is on [GitHub Releases](https://github.com/nole78/fortran-to-cpp/releases) and in GitHub Packages (see "Releases" below). To install from a release, download the `.nupkg` into a folder, then:

```bash
dotnet tool install --global Fortran2Cpp.Cli --add-source <folder with the .nupkg>
```

The package can also be built locally, from source. Run the commands from the repo root.

Pack into `nupkg/`:

```bash
dotnet pack src/Fortran2Cpp.Cli -o nupkg
```

Install from that folder:

```bash
dotnet tool install --global Fortran2Cpp.Cli --add-source nupkg
```

After changing the code, bump the version (see "Versioning" below), run `dotnet pack` again, then update:

```bash
dotnet tool update --global Fortran2Cpp.Cli --add-source nupkg
```

Usage:

```bash
fortran2cpp convert samples/free-form/14_zbir -o out/14_zbir
```

```bash
fortran2cpp verify samples/free-form/14_zbir out/14_zbir/14_zbir.cpp
```

```bash
fortran2cpp explain F2C3003
```

On a terminal, `convert` and `verify` print a code snippet with `^` under the error location, a hint and a summary; when the output is redirected (script, CI, agent), the output is one line per diagnostic and per input. The style is set with `--style auto|pretty|plain`; `NO_COLOR` turns colors off. Explanations of the codes are in [docs/diagnostics/](docs/diagnostics/).

Uninstall:

```bash
dotnet tool uninstall --global Fortran2Cpp.Cli
```

#### Claude Code plugin

The repo is also a Claude Code marketplace. The `fortran2cpp` plugin provides a skill that tells the agent when and how to use the tool: to call `fortran2cpp` instead of translating Fortran by hand, to report unsupported constructs to the user, and never to present a failed verification as a success. The tool itself is still installed as above.

```
/plugin install fortran2cpp --marketplace nole78/fortran-to-cpp
```

On older versions of Claude Code the same is done in two steps:

```
/plugin marketplace add nole78/fortran-to-cpp
/plugin install fortran2cpp@fortran-to-cpp
```

The skill is in [plugins/fortran2cpp/skills/fortran2cpp/SKILL.md](plugins/fortran2cpp/skills/fortran2cpp/SKILL.md). When CLI commands or options change, the skill changes too, and `version` in `plugin.json` follows the tool's version.

#### Versioning

The tool's version is `<Version>` in `src/Fortran2Cpp.Cli/Fortran2Cpp.Cli.csproj` (currently `1.1.0`). `update` takes a new package only if its version is higher than the installed one, so bump the version before `dotnet pack`:

- `PATCH` (`1.0.0` → `1.0.1`): a bug fix; commands behave the same;
- `MINOR` (`1.0.1` → `1.1.0`): a new capability, e.g. a new option or a newly supported construct;
- `MAJOR` (`1.x` → `2.0.0`): a change that breaks existing usage (arguments, exit codes).

`1.0.0` is the first stable release: since then, the commands, options and exit codes in this README change only with a `MAJOR` bump.

For a local trial, the version can be set for a single pack, without editing the csproj:

```bash
dotnet pack src/Fortran2Cpp.Cli -o nupkg -p:Version=0.1.1
```

If the version was not bumped, `update` does not change the installed tool. In that case run `uninstall` and then `install`.

#### Releases

A release is produced by [.github/workflows/release.yml](.github/workflows/release.yml) when a `v*` tag is pushed (e.g. `v1.0.0`): it checks the version format, installs `gfortran` and `g++`, runs all tests, builds the package with the version from the tag and publishes it as a GitHub Release and to GitHub Packages. A tag with a suffix (e.g. `v1.1.0-rc.1`) gives a prerelease. If any test fails, there is no release.

## Repository layout

Tags: `[1]` single file (weeks 1 and 2), `[3]` week 3 (intrinsics and AI), `[later]` outside the plan. The `[2]` tag (multiple files) was retired when multiple files were dropped from scope.

```
Fortran2Cpp/
├── src/
│   ├── Fortran2Cpp.Core/
│   │   ├── Grammar/            Fortran.g4                                        [1]
│   │   ├── Preprocessing/      SourceMap, LineJoiner [1], IncludeResolver [later], FixedFormConverter [later]
│   │   ├── Ast/                AstNodes, SourceSpan                              [1]  contract
│   │   ├── Diagnostics/        Diagnostic, DiagnosticBag                         [1]  contract
│   │   ├── Parsing/            AstBuilder, SyntaxErrorListener                   [1]
│   │   ├── Semantics/          SymbolTable, SemanticAnalyzer, SemanticModel, UnsupportedDetector [1],
│   │   │                       Intrinsics [3], ModuleGraph [later]
│   │   ├── CodeGen/            Generation/ (CodeGenerator, CppWriter, TypeMapper) [1],
│   │   │                       Statements/, Declarations/, Expressions/ (emitters) [1],
│   │   │                       HeaderGenerator [later]
│   │   └── Transpiler.cs                                                         [1]
│   ├── Fortran2Cpp.Verification/
│   │   ├── Running/            CompilerRunner, ProgramRunner                     [1]
│   │   ├── Comparison/         OutputComparer, ComparisonResult                  [1]
│   │   ├── Report/             verification report                               [1]
│   │   └── Verifying/          Verifier, VerifierOutput                          [1]
│   ├── Fortran2Cpp.Ai/                                                           [3]
│   └── Fortran2Cpp.Cli/        Program.cs                                        [1]
├── runtime/f2c/                runtime, array, strings, io, ops, stop [1]
├── samples/                    free-form/ [1], negative/, multi-file/ [later], fixed-form/ [later]
├── tests/Fortran2Cpp.Tests/    Parsing/, Semantics/, CodeGen/, Verification/, EndToEnd/
└── docs/                       decisions.md, limitations.md, diagnostics/ (code explanations)
```

## Team

Built by [@anja-sreckovic](https://github.com/anja-sreckovic) and [@nole78](https://github.com/nole78), with guidance from our mentors. Who does what, the weekly plan and how to contribute are in [CONTRIBUTING.md](CONTRIBUTING.md).
