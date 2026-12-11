# Decisions

Format: date, what was decided, why, rejected alternatives.

## 2026-11-25: Contract between the front end and the back end

Files: `src/Fortran2Cpp.Core/Ast/`, `Diagnostics/`, `Semantics/SemanticModel.cs`.

1. **The AST is a faithful image of the syntax.** It holds no types and no resolved symbols; those live in the `SemanticModel`.
   *Why:* `AstBuilder` stays simple, and a change to the typing rules does not touch the AST.
   *Rejected:* an AST with a `Type` field filled in later (mutable, easily left empty).

2. **Names in the AST are lowercase.** Fortran is case-insensitive, so this is handled once, in `AstBuilder`.

3. **`SemanticModel` identifies nodes by reference** (`ReferenceEqualityComparer`).
   *Why:* records have value equality, so two identical `i` nodes would be the same key.

4. **Symbols are classes, not records**, and are created only through `SemanticModelBuilder`.
   *Why:* they contain cycles (variable → unit → variables), on which a record's `Equals` and `ToString` would recurse forever.

5. **`UnitSymbol.Variables` contains every variable of the unit**, including implicitly typed ones. CodeGen builds declarations from it, not from `TypeDecl` nodes, because implicit variables have no declaration.

6. **`SemanticModel.GetType` exists for every expression**, including literals and intermediate results. CodeGen never infers types on its own.

7. **`PRINT *` and `WRITE(*,*)` are the same node (`PrintStmt`).** Any other unit or format is reported as `Unsupported`.

8. **Unsupported statements stay in the AST as `UnsupportedStmt`**, so the diagnostic has an exact location. CodeGen does not run if `DiagnosticBag.CanGenerate` returns `false`.

9. **Real literals keep their original text** (`RealLiteral.Text`), not a `double`, so no precision is lost.

10. **Diagnostic code ranges:** `F2C1xxx` parsing, `2xxx` semantics, `3xxx` unsupported, `4xxx` CodeGen, `5xxx` verification, `9xxx` internal errors (`DiagnosticCodes.cs`).

11. **Implicit conversions:** there is no `ConvertExpr` node. `SemanticAnalyzer` records the type of every expression, and CodeGen compares `GetType(expr)` with the type the context requires (left-hand side of an assignment, parameter, promoted type of an operation) and emits `static_cast` only when the types differ. The promotion rules are a single function, `SemanticAnalyzer.Promote` in Semantics, used by both the analyzer and CodeGen.
*Why:* `SemanticModel` is keyed by node references (decision 3), so inserting nodes changes the AST and breaks the model. C++ already does what Fortran does when mixing types in arithmetic, so a cast is needed only on assignment, argument passing and for literals.

12. **Host association:** phase 1 supports only a `PROGRAM` host. Main program variables live at file level (anonymous `namespace`), and internal procedures are plain functions above `main`. `CONTAINS` in a subroutine or function is reported as `Unsupported` (F2C3xxx). The model gets `UnitSymbol.IsInternal => Host is not null`. Name lookup in the analyzer: local → host → implicit typing.
*Why:* the program is not recursive and its variables have an implicit `SAVE`, so global variables give the same semantics. Lambdas and definition order are avoided.
*Superseded (2026-12-04, More readable generated code #1):* program variables are local to `main()`, and internal procedures receive host variables as references. Name lookup in the analyzer stays the same.

13. **`DO` without loop control:** a separate `DoInfinite` node, not `DoWhile` with `Condition = null`.

14. **`STOP` and `RETURN`:** both in phase 1. `STOP` goes through `stop(...)` from `runtime/f2c/stop.hpp` (without `f2c::`, "Runtime names in generated code") and supports `stop`, `stop <int>` and `stop 'text'`. `RETURN` in a subroutine is `return;`, in a function `return <result>;`, and in the main program it is a semantic error (F2C2xxx).
*Why:* trivial and common in the corpus. Verification must also compare the process exit code (`stop 3` returns 3), and a runtime function keeps that behavior in one place.

15. **AST traversal:** `switch` pattern matching. The ANTLR visitor is used only to go from the parse tree to the AST.
*Why:* with `record`s, a `switch` is shorter than a visitor, and a reflection test makes up for the missing exhaustiveness check.

- Does `SemanticAnalyzer` insert implicit conversions as nodes (e.g. `ConvertExpr`), or does CodeGen add them itself by comparing the operands' `GetType`? The draft assumes the latter.
- Host association (`CONTAINS` in `PROGRAM`): how does CodeGen translate access to program variables from an internal procedure? That is a CodeGen decision, but it affects what the model must expose (`VariableSymbol.Owner` is enough for the draft).
- `DO` without loop control is `DoWhile` with `Condition = null`. Is that fine, or does it need its own node?
- Does phase 1 support `STOP` and `RETURN`? They are in the AST because they are common in the corpus.
- AST traversal: visitor or `switch` pattern matching (not part of the contract, but decided now).

## 2026-11-27: C++ runtime for phase 1 (`runtime/f2c/`)

Files: `array.hpp`, `strings.hpp`, `ops.hpp`, `io.hpp`, `stop.hpp`, `runtime.hpp`. The behavior was checked with hand-translated programs against gfortran 14.2 (same output tokens and same exit codes).

1. **The runtime is C++20, header-only, with no external dependencies.** The generated `CMakeLists.txt` sets `CMAKE_CXX_STANDARD 20`; g++ 11 or newer is required.
   *Why:* `requires`/concepts, `operator<=>` and `std::from_chars` shorten the runtime (one array class instead of two, one `operator>>` for all numbers, string comparison without 12 operators).
   *Rejected:* C++17 (tried: ~20% more code, two array classes and hand-written overloads); C++23 `std::mdspan` (not in g++ 14, and its indices start at 0 anyway).
   *Superseded (2026-12-09, "Building the generated project without CMake"):* no `CMakeLists.txt` is generated; C++20 is set with `-std=c++20` in the `g++` call.

2. **One generic array, `f2c::Array<T, Rank>`**, indexed from the lower bound (1 by default) with column-major layout. Access is `a(i)` / `m(i, j)`, as in Fortran, and the number of indices is checked at compile time (`m(1)` on a 2D array is an error).
   *Rejected:* two classes `Array1D`/`Array2D` (more code); `vector<vector<T>>` (memory is not contiguous, not column-major, and `a(i, j)` would become `a(j)(i)`).

3. **Array elements live in a `std::vector` (heap).**
   *Why:* dummy arrays (`real :: a(n)`) have a size known only at run time, and large arrays would overflow the stack (~8 MB).
   *Rejected:* C arrays and VLAs (`float a[n]` with a variable `n` is not standard C++).

4. **An array element is wrapped in `detail::Cell<T>`.**
   *Why:* `std::vector<bool>` is special (it packs bits) and cannot return a `bool&`, so `LOGICAL` arrays would not work.

5. **Bounds checking only in debug builds (`#ifndef NDEBUG`)**, the equivalent of `gfortran -fcheck=bounds`. `std::cout` is flushed before `abort()` so no output is lost. **The Verifier builds the generated code in Debug mode**, so the check catches translation errors (e.g. a wrong lower bound).

6. **`CHARACTER(len=n)` is `f2c::FixedString`** with a length known at run time: assignment pads with blanks or truncates, and comparison ignores trailing blanks. The length is not a template parameter, because a `character(len=*)` dummy argument takes its length from the actual argument.

7. **I/O is one temporary object per statement:** `f2c::Print() << a << b;` and `f2c::Read() >> x >> y;`.
   *Why:* the `Print` destructor ends the line, and every `Read` starts on a new line, just like Fortran `READ`.
   *Rejected:* a variadic `f2c::print(a, b)` from the first example in the README (the README needs updating).

8. **Output follows gfortran's token format**: 9 significant digits for `REAL`, 17 for `DOUBLE PRECISION`, exponent `E+XX` / `E+XXX`, `T`/`F`, no space between two adjacent strings. Spacing between items does not match, because `OutputComparer` ignores it anyway.

9. **Errors behave as in gfortran:** end of input or a bad value in `READ` gives exit code 2, `STOP n` prints `STOP n` to stderr and returns `n`, and integer `**` "overflows" like gfortran (computed in `unsigned`, with no undefined behavior).

10. **`**` without `std::pow` wherever possible:** `f2c::ipow` for an integer exponent (squaring and multiplying), `f2c::rpow` (`std::pow`) only for a real exponent.

### Notes for CodeGen

- Initialize declarations to zero (`int c = 0;`): gfortran main program variables start at 0, while local variables in C++ hold garbage.
- An array of strings needs an initial value: `Array<FixedString, 1> names({Bounds(1, 2)}, FixedString(3));`.
- A string literal is written as `"..."`; `Print` has a dedicated overload for `const char*`, otherwise the literal would print as `T`.

## 2026-11-29: Samples folder structure

1. **Folder layout:**
```text
samples/free-form/
  01_hello.f90               # a sample without input stays a single file
  14_zbir/
    main.f90
    inputs/                 # stdin, only for samples that use READ
      01_tipican.txt    
      02_los_unos.txt
```
2. **Supported samples:** samples without input as `*.f90`, and samples with input in a `[sample_name]/` folder that must contain `main.f90` and a separate `/inputs` folder holding `.txt` files that simulate `READ` from stdin.

3. **No expected files:** samples with input have no `/expected` folder or files, because gfortran and g++ produce the outputs themselves and the validator compares them.

4. **Verification limitation:** verification checks only the inputs that were tried, which should already exist in legacy codebases for testing.

5. **Later extension:** add `samples/multi-file/` for multi-file programs and their tests, and `samples/negative/` for negative tests **[week 2]**.

6. **Running samples with `/inputs`:** a sample runs once with empty stdin if `/inputs` is empty, otherwise once for each `.txt` in `inputs`.

## 2026-11-30: Verification (`Fortran2Cpp.Verification`)

Files: `Verifying/` (`Verifier`), `Running/` (`CompilerRunner`, `ProgramRunner`), `Comparison/` (`OutputComparer`).

1. **Compilers and programs are run through CliWrap.**
   *Why:* arguments are passed as a list (spaces in paths), both outputs are read concurrently, and the timeout goes through a `CancellationToken`.
   *Rejected:* `System.Diagnostics.Process` (a single argument string and a possible deadlock while reading output).

2. **Build commands:** `gfortran -g` and `g++ -std=c++20 -g -Wall -Wextra -I <runtime>`, without `-DNDEBUG` (runtime #5). Success is determined by the exit code, so warnings are not errors. The caller supplies the runtime path and the output file.
   *Note (2026-12-09):* on Windows, `-static` is added to both commands (decision 10 below).

3. **Failures go into the `DiagnosticBag`, they are not thrown:**

   | Code | When |
   |---|---|
   | `F2C5001` / `F2C5002` | Fortran / C++ does not compile, or the compiler cannot be started |
   | `F2C5003` | difference in stdout or in the `STOP` message |
   | `F2C5004` | difference in the exit code |
   | `F2C5005` | the program exceeded the time limit |
   | `F2C5006` | the output folder cannot be created |
   | `F2C5007` | the program cannot be started |
   | `F2C5008` | the input file cannot be read |

4. **A non-zero exit code is not an error in `ProgramRunner`.** The result has the status `Completed`, `Timeout` or `Failed`, and `ExitCode` is `null` if the program did not finish.
   *Why:* `STOP n` and bad input are expected behavior (runtime #9), which is compared.

5. **`OutputComparer` takes a `ProgramOutput` (stdout, stderr, exit code), without the status.** `Verifier` checks the status and compares only programs that finished.
   *Why:* the empty outputs of two failed runs must not look like a match.
   *Rejected:* comparing two `ProgramRunnerOutput`s.

6. **Comparison rules:** stdout is compared by whitespace-separated tokens, as text; the first difference is reported with a 0-based index, and a missing token is `null`. From stderr only the first line starting with `STOP` is compared. Each kind of difference (stdout, exit code, `STOP`) has its own diagnostic.

7. **`Verifier` handles one sample per call and returns one result per input.** Both programs are built once. Without inputs they run once, with empty stdin. A difference or error on one input does not stop the others. If either build fails, every input gets `BuildFailed`.
   *Why:* the report shows the status per sample and input. Finding samples and looping over them is the caller's job.

8. **A `RunFailed` status** next to `Match`, `Mismatch`, `BuildFailed` and `Timeout`: at least one of the two programs could not be started (`F2C5007`) or the input could not be read (`F2C5008`). It takes precedence over `Timeout`.
   *Why:* none of the other four statuses describes this.
   *Rejected:* reporting it as `Mismatch` or `BuildFailed`, which points to the wrong cause.

9. **The sample name** is the name of the `.f90` file without the extension, and for `main.f90` the name of its folder. Executables go to `<output folder>/<sample name>/fortran` and `cpp` (with `.exe` on Windows) and are not deleted after verification. The caller supplies the output folder, the runtime path and the timeout.
   *Why:* samples in folders are all called `main.f90`, so they would otherwise overwrite each other. Keeping the programs helps when investigating a difference.

10. **On Windows both programs are linked statically (`-static`)** (2026-12-09). `CompilerRunner` adds `-static` to both `gfortran` and `g++` when running on Windows; on Linux and macOS the commands stay as in #2. The constructor has an optional `staticLinking` that overrides this (tests).
    *Why:* a MinGW program loads `libstdc++-6.dll` and `libgfortran-5.dll` by default, and Windows looks for them in the program's folder, in `System32`, and then through PATH in order. If a DLL from another package (Git, Strawberry Perl, Anaconda, another MinGW) comes before MinGW on PATH, the program can crash before its first output (`0xC0000005`, exit code `-1073741819`), so every check reports `Mismatch` even though the translation is correct. A static program does not depend on PATH.
    *Rejected:* `-static-libstdc++ -static-libgcc` (does not cover `libgfortran`, and `winpthread` is still a DLL); copying DLLs from the compiler folder next to the program (requires finding out which ones are needed); `-static` on Linux too (glibc discourages static linking, macOS does not support it, and the problem does not exist there).

Open:

- Whether real numbers are compared with a tolerance or as text (currently as text).

## 2026-12-01: Generated C++ code format (`CodeGen/CppWriter`)

1. **Indentation is one tab per level.**
   *Why:* one character per level, and everyone sets the display width in their own editor.
   *Rejected:* 4 spaces.

2. **Lines end with `\n` on every system.**
   *Why:* the same Fortran input gives the same output on Windows and Linux, so tests can compare text character by character.
   *Rejected:* `Environment.NewLine` and `StringBuilder.AppendLine`, which write `\r\n` on Windows.

## 2026-12-01: Runtime names in generated code

1. **Generated code writes `using namespace f2c;` after `#include "f2c/runtime.hpp"`, and writes runtime names (`Array`, `FixedString`, `Bounds`, `Print`, `Read`, `ipow`, `rpow`, `stop`, `concat`) without `f2c::`.** That is why `TypeMapper` returns `FixedString` and `Array<T, Rank>`.
   *Why:* the code is more readable, and the hand-written pair in `tests/Fortran2Cpp.Tests/Verification/Fixtures/demo-runtime/` already uses the same form.
   *Rejected:* `f2c::` in front of every name.
   *Note:* the runtime still lives in `namespace f2c`, and earlier decisions and issues (#14, #16, #17) write `f2c::` as the full name. The examples in the README and in the notes for CodeGen follow this decision.

Open:

- **Fortran names that are taken in C++.** Fortran has no reserved words, so `integer :: new, class, int, this` is valid Fortran, while `int new = 0;` does not compile. The same holds for other C++ keywords (`delete`, `template`, `switch`, `case`, `default`, `char`, `long`, `auto`...) and for `main`. The other case is lowercase runtime functions (`ipow`, `rpow`, `concat`, `compare`, `stop`): because of `using namespace f2c;`, a variable named `ipow` makes the call `ipow(...)` ambiguous. Capitalized names (`Print`, `Read`, `Array`, `FixedString`, `Bounds`) are not a problem, because Fortran names in the AST are always lowercase (contract #2).
  Possible solutions: renaming in CodeGen (e.g. `new` → `new_`, checking that the new name is not already taken), an `F2C4xxx` diagnostic that rejects such a program, or `f2c::` in front of runtime functions (solves only the second case). The phase 1 samples have no such names, so this is not solved now.
  *Resolved (2026-12-09, Names from `CppNameMap` in CodeGen #1) for variables:* `CppNameMap` gives `new_`, and CodeGen writes the name from the map. Procedure names are still not changed.

## 2026-12-02: CodeGen errors (`ExprEmitter`, `TypeMapper`)

1. **A node the parser supports but CodeGen does not yet goes into the `DiagnosticBag`**; no exception is thrown. The code is `F2C4002` (`DiagnosticCodes.CodeGenUnsupportedNode`), severity `Unsupported`, and the `Span` is the node's location. Examples: `NameOrCall`, `RangeExpr`, `ArrayConstructor` until they were implemented (#16, #17).
   *Why:* this is valid Fortran, so the user should get the exact location, not a crash. An exception would report only the first error.
   *Note:* the name is `CodeGenUnsupportedNode` so it is not confused with `F2C3xxx`. That range is for what the parser does not support; this one is for what the parser supports but CodeGen does not yet.

2. **Emission continues.** In place of an unsupported node the emitter returns the placeholder `/* unsupported */`, so a single pass reports every unsupported node.
   *Rejected:* an empty string (in `a + <empty>` it looks like valid code); aborting through an internal `CodeGenException` caught by `CodeGenerator` (reports only the first error); a `(string, bool)` return value (threaded through every recursion, while the bag already carries that information).

3. **Success is checked once, at the end, in `CodeGenerator.Generate`.** If the bag contains an `Error` or `Unsupported` after emission, `Generate` returns `null` (the return type is `string?`). The same applies when the bag is already non-empty before the call, in which case CodeGen does not even run. The caller (`Transpiler`, CLI) therefore never writes or reports as success anything that is `null`. An emitter result containing a placeholder must never be used without that check.
   *Why `null`:* the type forces every caller to handle the "nothing was generated" case, and `TranspileResult.Cpp` is already `string?`. With `""`, `convert` used to write an empty `.cpp` and return exit code 0.
   *Rejected:* `""` (indistinguishable from success without an extra bag check, which is easy to skip).

4. **`ExprEmitter` is an instance** (`new ExprEmitter(diagnostics)`), not a static class, because it needs the `DiagnosticBag`. When type conversion is added (decision 11), it will also get the `SemanticModel`.

5. **Exceptions remain for bugs in the tool itself.** `MapBinaryOp`, `MapUnaryOp` and `TypeMapper.MapBaseType` throw `NotSupportedException` for an enum value they do not know. All current values are mapped (`Pow` and `Concat` are emitted as calls, before `MapBinaryOp`), so this happens only when the enum is extended and the mapper is not. The methods have `<exception>` in their doc comments.
   *Why:* user input cannot reach that branch, because unsupported types (`real(8)`, rank above 2) are reported by earlier phases (`F2C3xxx`). A diagnostic there would hide a bug in the code behind a placeholder.
   *The same holds for `SemanticModel`:* a missing type for an expression is an analyzer bug (`SemanticModel.Missing`).

6. **`TypeMapper` stays static and without a `DiagnosticBag`.**
   *Why:* it has no branch that user input can trigger, so a bag and a `SourceSpan` would serve only unreachable code.

## 2026-12-02: CodeGen declarations (`DeclEmitter`, `CodeGenerator`)

1. **Declarations are built from the `SemanticModel`, statements and expressions from the AST.** `CodeGenerator` walks `UnitSymbol.Variables` (contract #5) and hands `unit.Node.Body` to `StmtEmitter`. CodeGen does not visit `TypeDecl`, `ParameterStmt` or `ImplicitNone` nodes.
   *Why:* implicitly typed variables have no `Decl` node, so a declaration built from the AST would be missing and the C++ would not compile. The type, kind (`NamedConstant`) and initializer are already resolved in the `VariableSymbol`, while from `TypeDecl` CodeGen would have to infer them itself (contract #6).

2. **`DeclEmitter` emits one variable (`VariableSymbol`) per call.** It takes neither the whole `UnitSymbol` nor the `Decl` node.
   *Why:* it gets only what it needs. The unit context, if needed, is available through `VariableSymbol.Owner` and `IsSaved`.
   *Rejected:* `Emit(UnitSymbol)` with a loop inside `DeclEmitter` (the emitter would know about things it does not need, e.g. the body and internal procedures).

3. **The caller (`CodeGenerator`) chooses where declarations go, not `DeclEmitter`.** For a `PROGRAM` the caller opens an anonymous `namespace` block (contract #12), and for a procedure (#17) declarations go into the function body. The caller also filters by `VariableSymbol.Kind`: a `Dummy` goes into the function signature, not the declarations; a `FunctionResult` is a local variable.
   *Why:* a declaration (`int i = 0;`) looks the same in both places, so the same `DeclEmitter` serves both the program and procedures without changes.

4. **Main program variables stay in an anonymous file-level `namespace`, not local to `int main()`.** This confirms contract #12 and records the reasons with procedures coming later in mind.
   *Why:*
   - Internal procedures (`CONTAINS` in a program) use program variables (host association). As plain functions above `main`, they see them only if they are at file level.
   - Program variables in Fortran have an implicit `SAVE`, i.e. they live as long as the program, like global variables in C++. C++ zero-initializes them itself, like gfortran.
   - That external procedures can also "see" them does not change behavior: whether a procedure may use a name is decided by `SemanticAnalyzer`, and a local (or implicit) procedure variable in C++ shadows the global one. The anonymous `namespace` hides them from other `.cpp` files.

   *Rejected:*
   - Local variables in `main`, with internal procedures as lambdas in `main`: a lambda cannot easily be recursive, and procedures that call each other must be defined in the right order, which Fortran does not require.
   - Local variables in `main`, with host variables passed as parameters: the C++ function signature no longer matches Fortran, and CodeGen would have to work out which host variables each procedure uses, including through other procedures.

   *Open:* a program variable with the same name as an external procedure (`integer :: foo` and `subroutine foo`) causes a name clash in C++. It is solved by renaming once procedures are implemented, without changing this structure.

   *Superseded (2026-12-04, More readable generated code #1):* the rejected alternative of passing host variables is now adopted, because readability of the generated code became the priority.

5. **A program without variables gets no `namespace` block.** If `UnitSymbol.Variables` is empty, `CodeGenerator` does not open the anonymous `namespace`, so the output goes straight from `using namespace f2c;` to `int main()`.
   *Why:* an empty `namespace { }` is valid C++, but it is noise in the generated code (e.g. `01_hello`) and in snapshots.
   *Rejected:* an always-open block (simpler, but leaves an empty block).
   *Obsolete (2026-12-04):* the `namespace` block no longer exists (More readable generated code #1).

6. **Conversions between base types are one table, `Semantics/TypeConversions`.** For a pair (variable type, value type), `TypeConversions.Get` returns one of five outcomes (`ConversionKind`). The table follows gfortran 14.2 (every pair checked):

   | variable ↓ / value → | Integer | Real | Double | Logical | Character |
   |---|---|---|---|---|---|
   | **Integer** | `Same` | `LossyCast` | `LossyCast` | `Implicit` | `Invalid` |
   | **Real** | `Cast` | `Same` | `Cast` | `Invalid` | `Invalid` |
   | **Double** | `Cast` | `Cast` | `Same` | `Invalid` | `Invalid` |
   | **Logical** | `Implicit` | `Invalid` | `Invalid` | `Same` | `Invalid` |
   | **Character** | `Invalid` | `Invalid` | `Invalid` | `Invalid` | `Same` |

   Meaning in CodeGen (contract #11): `Same` and `Implicit` write the expression unchanged; `Cast` and `LossyCast` write `static_cast<T>(expr)`, where `T` comes from `TypeMapper` and the cast wraps the whole expression (`static_cast<float>(n * 2)`); `Invalid` is an exception, because the analyzer must reject such a pair (F2C2006, contract #8). The table looks only at `BaseType`: a different string length is `Same`, because `FixedString` truncates or pads with blanks itself, and the caller checks the array rank.
   *Why:* the analyzer (is an assignment or initializer allowed) and CodeGen (how it is written) need the same rules. One table keeps them from drifting apart, and every pair has exactly one outcome, with no conditions that can miss. A real literal keeps its own type, so `double precision :: d = 0.1` gives `static_cast<double>(0.1f)` and the same value as gfortran (`0.1` is `REAL(4)`).
   *Rejected:* a chain of `if` conditions in `DeclEmitter` (hard to read and easy to miss a pair); the table in `CodeGen/` (Semantics would depend on CodeGen, which runs after it).
   *Open:* `SemanticAnalyzer.AssignCompatible` should use `TypeConversions.IsAllowed`, both for assignment and for the initializer in a declaration. It currently does not check the initializer and rejects integer ↔ logical in an assignment (`ok = i`).

7. **`LossyConversion` (F2C4001, Warning) only for `LossyCast`, i.e. real/double → integer.** It is reported when the cast drops the fraction (`integer :: i = 2.7` → `2`). A double → real conversion is not reported.
   *Why:* truncation changes the value in a way the user easily overlooks, while the output is still the same as gfortran's, so a warning is enough (it does not block generation). Double → real only loses precision, and a warning on every `real :: x = 1.0d0` would be noise.
   *Rejected:* a warning for double → real as well.

8. **Integer ↔ logical is allowed (`Implicit`), with no cast and no warning.** `logical :: ok = 2` → `bool ok = 2;`, `integer :: i = .true.` → `int i = true;`.
   *Why:* this is not standard Fortran, but gfortran accepts it (with "Extension: Conversion from INTEGER(4) to LOGICAL(4)"), and the goal is the same output as gfortran. A non-zero number is `.true.` and `.true.` is 1, and C++ converts `int` ↔ `bool` the same way, so a cast adds nothing.
   *Rejected:* `static_cast<bool>`/`static_cast<int>` (correct, but extra code in the output); rejecting it as an error (gfortran accepts it, so working code would be rejected).

## 2026-12-03: CodeGen control flow (`StmtEmitter`, #15)

These are rules the translation must respect, not a choice of C++ code shape. The shape is up to whoever implements it, and the tests check behavior through E2E (`EndToEnd/Phase1SamplesTests`, `Phase1Samples.DoLoopCases`). Every case was checked against gfortran 14.2.

1. **`DO var = start, end[, step]`**:
   - The trip count for an `INTEGER` variable is computed once, before the first iteration: `max((end - start + step) / step, 0)`. This formula does not hold for `REAL` (#5). Changing a bound variable in the body (`do i = 1, n` then `n = 0`) does not change the trip count.
   - The direction is known only at run time: the step can be a variable (`k = -2`, `do i = 6, 1, k` goes `6 4 2`), so the translation must not choose `<=` or `>=` based on the shape of a literal.
   - After the loop the variable holds `start + trip_count * step`: `do i = 10, 1, -3` leaves `-2`, `do i = 1, 10, 4` leaves `13` (not `end + step`), and an empty loop (`do i = 5, 1`, `do i = 1, 5, -1`) leaves `start`.
   - `EXIT` leaves the variable at the value of the iteration it exited in. `CYCLE` skips the rest of the body, but the loop still advances: a translation that moves the variable at the end of the body must not let `continue` skip that.
   - Overflow (`do i = 2147483646, 2147483647`) is not tested: the last increment of `i` overflows in Fortran too, and the gfortran 14.2 binary (`-g`) loops forever there.

2. **`EXIT` is `break`, `CYCLE` is `continue`** (unnamed, they act on the innermost loop). **`CONTINUE` does nothing** and must not become a C++ `continue`, which would skip the rest of the body.

3. **A `PRINT` item that is a logical expression or a comparison must stay a single value.** In C++, `&&`, `||`, `==`, `!=`, `<`, `<=`, `>`, `>=` bind more loosely than `<<`, so `Print() << p && q` means `(Print() << p) && q` and does not compile. That is why `StmtEmitter` puts such an item in parentheses: `Print() << (p && q);`. The parentheses are not added in `ExprEmitter`, because they would then also appear where they are not needed (`if ((x > 10))`, `((x > 3)) && ...`). Arithmetic, `.not.` and calls (`ipow`, `concat`) bind more tightly than `<<`, so they need no parentheses.

4. **The shape the unit tests expect** (`StmtEmitterTests`): a block is opened by `CppWriter.OpenBlock`, so `{` is on a new line; `IF / ELSE IF / ELSE` is one chain of `if (...)`, `else if (...)`, `else`; a one-line IF is the same `if` with a block; `DO WHILE (c)` is `while (c)`; `DO` without loop control (contract #13) is `while (true)`; an empty body gives an empty block. The unit tests do not prescribe the shape of a `DO` loop.

5. **`REAL` in a `DO` loop is supported, not rejected.** It was deleted from the Fortran standard, but gfortran accepts it (with "Deleted feature"), it appears in legacy code, and `SemanticAnalyzer` already lets it through.
   - **`REAL` bounds and step with an `INTEGER` variable** are converted to the variable's type by truncation before the loop, like a value in an assignment (`EmitConverted`, with F2C4001): a step of `2.7` is `2`, and `do i = 1.9, 4.9` is `do i = 1, 4`.
   - **A `REAL` or `DOUBLE PRECISION` loop variable** is translated through the trip count, computed in the variable's type, with an integer counter; the variable is only incremented by the step (#51, shape in "2026-12-09: `DO` loop with a `REAL` variable"). A form with the condition `x <= end` accumulates rounding error: `do x = 0.0, 1.0, 0.1` has 11 iterations in gfortran (`x = 1.10000014`), but such a `for` has 10 (`x = 1.00000012`).
   - **The trip count for `REAL`** is computed by gfortran as `(unsigned long)((end - start) / step) + 1`, in the variable's type, and an empty loop is detected by comparing `step > 0 ? end < start : end > start`. The formula from #1 holds only for `INTEGER`: for `REAL` it does not match gfortran (e.g. `-2.0, -1.2, 0.1` has 8 iterations in gfortran).
   *Rejected:* rejecting it in the analyzer (legacy code could not be translated); a `for` with a condition (wrong trip count).

Open:

- **`mod` in `04_do` and `05_do_while`**: resolved in the section "2026-12-05: Intrinsics" (a general mechanism, `IntrinsicCall`, only `mod` in phase 1). Implemented in #50.
- **Named loops** are outside the scope of #15. `AstBuilder` always sets `ConstructName = null`, so CodeGen currently cannot get the name. If that changes, `EXIT name` targeting an outer loop must not silently become `break`.

## 2026-12-03: CLI (`Fortran2Cpp.Cli`, #39)

1. **Tool exit codes:**

   | code | meaning |
   |---|---|
   | `0` | success: for `convert` the translation was written, for `verify` all inputs are `Match` |
   | `1` | bad usage (unknown command or option, missing argument), the input (Fortran or C++ file, inputs folder) does not exist or cannot be read, the output folder cannot be written, a tool (`gfortran`, `g++`) or the runtime (`f2c/`) next to the tool is missing |
   | `2` | translation error: `CanGenerate` is `false` (`Error` or `Unsupported`, including internal error F2C9001). Only `convert`; `verify` does not translate (#9), so it does not return 2 |
   | `3` | `Mismatch` or `RunFailed` |
   | `4` | `BuildFailed` |
   | `5` | `Timeout` |

   When `verify` has several inputs, the tool returns the highest code among them.
   *Why:* System.CommandLine returns 1 for invalid arguments on its own, so 1 is reserved for usage, and a translation error gets its own code. A separate code for each kind of failure lets a script tell "the translation is wrong" from "the build fails" without reading the output.
   *Rejected:* 1 for a translation error (clashes with System.CommandLine's code); a single code for all verification failures.
   *Superseded (2026-12-09, `convert` with verification #3):* `convert` now also verifies the translation by default, so code 0 also means all inputs are `Match`, and after a successful translation it can also return 3, 4 or 5. Code 2 is still returned only by `convert`.

2. **`-o <folder>` is the generated project folder.** `convert` writes `<sample name>.cpp` and a copy of the runtime (`f2c/`) into it, and later also `CMakeLists.txt` (#52). Without `-o`, only the C++ goes to stdout and the runtime is not copied. Diagnostics and tool messages always go to stderr.
   *Why:* without `-o`, stdout stays pure C++, so quick inspection and redirection work (`convert x.f90 > x.cpp`); when a buildable project is needed, a folder is given.
   *Rejected:* a default folder (`out/<sample name>/`) without `-o` (no quick inspection); `-o` as a path to a single `.cpp` file (nowhere to copy the runtime).
   *Superseded (2026-12-09, "Building the generated project without CMake"):* `CMakeLists.txt` is not written; `-o` contains only `<sample name>.cpp` and `f2c/`.

3. **The generated file is `<sample name>.cpp`.** The sample name is determined as in the Verifier (Verification #9): the name of the `.f90` file without the extension, and for `main.f90` the name of its folder (`14_zbir/main.f90` → `14_zbir.cpp`).
   *Rejected:* always `main.cpp` (every translation would have the same name, so they are easily mixed up).

4. **The runtime is copied next to the tool's executable** when the CLI project is built (`f2c/` in the build output folder), and the tool looks for it relative to its own location, not relative to the current folder.
   *Why:* the tool must also work when run outside the repo root, and the executable's location is always known; the current folder is not.
   *Rejected:* searching upward from the current folder for `runtime/f2c` (works only inside the repo).

5. **The Fortran input is a path to a `.f90` file or to a sample folder (`main.f90` + `inputs/`),** both for `convert` and for the first argument of `verify`. `verify` picks the inputs (stdin) in this order:
   1. `--inputs <folder>`, if given: every `.txt` in it is one stdin. It takes precedence over the sample's `inputs/`.
   2. If the input is a sample folder: its `inputs/` (Samples #2, #6).
   3. Otherwise: a single run with empty stdin.

   An empty inputs folder means a single run with empty stdin (Samples #6). An `--inputs` that does not exist is a usage error (code 1).
   *Why:* a folder with `inputs/` is the convention of our samples; in practice the user gives a path to a `.f90` file from existing code and supplies the inputs (if any) through `--inputs`.
   *Rejected:* only `--inputs`, without looking for `inputs/` in the sample folder (every one of our samples would need its path written twice).

6. **Tools are checked before `Verifier` runs**, through PATH: `gfortran` and `g++` (and `cmake` once the build moves to CMake, #52). If one is missing, the tool prints which one and returns 1, without a stack trace.
   *Why:* `CompilerRunner` currently turns a `Win32Exception` into F2C5001/F2C5002 with the system message, which looks like a compile error rather than a tool that is not installed.
   *Superseded (2026-12-09, "Building the generated project without CMake"):* `cmake` is not checked; the build remains a direct `g++` call.

7. **`verify` writes executables to a temporary folder and has no `-o`.** The Fortran and C++ programs are compiled into a new folder under the system temp folder (`Path.GetTempPath()`), separate for each run. The given `.cpp` stays where it is and is not copied. The folder next to the tool that contains `f2c/` (#4) is passed as the runtime (`-I` for g++), so a `.cpp` with no `f2c/` beside it also compiles. When all inputs are `Match`, the temporary folder is deleted at the end. When something fails, the folder stays and its path is printed to stderr.
   *Why:* `verify` checks, it does not create files for the user, so it should leave nothing in the working folder or next to the input. Executables left after a failure can be run and inspected, as Verification #9 intends.
   *Rejected:* `-o` for `verify` (nothing to write other than executables); always deleting (nothing to inspect after a failure); never deleting (the temp folder grows with every run).

8. **`verify --timeout <ms>`** sets the maximum time a single program run may take (both Fortran and C++, for each input). The default is 10 000 ms (10 s) and the minimum is 1 000 ms; a smaller value is a usage error (code 1). Compilation has no timeout (`Verifier` applies it only to running).
   *Why:* a program with an infinite loop or a `READ` waiting for input would otherwise block `verify` forever, and 10 s is enough for every sample (`VerifierTests` use the same). The lower bound prevents a timeout that would fail even a correct program just because of process startup.
   *Rejected:* a fixed timeout without an option (slow but correct programs could not be verified).

9. **`verify <fortran> <cpp>` only verifies, it does not translate.** Both arguments are required: the Fortran input (#5) and the C++ file being verified. The C++ file must exist and have the extension `.cpp`, `.cc` or `.cxx` (case-sensitive); otherwise it is a usage error (code 1). The command runs `Verifier` on that pair and prints the report; only `convert` produces a translation.
   *Why:* what gets verified is the translation the user has (from `convert -o` or fixed by hand), not a new translation that would be thrown away afterward. When a whole codebase is translated, nothing is translated twice. Each command has one job (`convert` produces the translation, `verify` checks it), and `verify` can be tested with a deliberately broken `.cpp` (codes 3, 4 and 5).
   *Why the extension:* swapped arguments (`verify x.cpp x.f90`) or a wrong file give a clear message right away, instead of a compile error (`BuildFailed`).
   *Rejected:* a `verify <fortran>` that translates into a temp folder by itself and then verifies (the previous version of this section): it verifies its own translation instead of the user's and throws it away after the check.
   *Open:* `convert --verify` (translate and verify in one step) can be added later, as a call into the same verification flow.
   *Superseded (2026-12-09, `convert` with verification #1):* `convert` verifies by default, and `--no-verify` skips verification. `verify` stays as it is.

## 2026-12-04: Scope for the final week

Agreed with the mentors after the presentation.

1. **A single file is translated, in the planned subset of Fortran 90.** That subset is being completed (front-end fixes and the remaining statements in CodeGen).
2. **Dropped from the plan:**
   - multiple files: `MODULE`, `USE`, `INCLUDE`, external procedures in other files, generating `.hpp` files;
   - preprocessing (`IncludeResolver`, fixed form);
   - features from versions after Fortran 90/95 (2003 and later) and the old Fortran 77 format.
3. **Priority after the subset is done:** more readable generated code, first deterministically in CodeGen ("More readable generated code"), then an AI model that suggests names.

*Why:* there is not enough time for both multiple files and readable code, and the mentors care more about how the generated code looks. A smaller subset that works and produces readable code is worth more than a wider one that is half done.
*Rejected:* multiple files through an AI model (`.hpp` files and a working build are still needed, and the model would not speed up development, it would only add uncertainty to the translation).
*Consequence:* the week 2 plans in the README and CONTRIBUTING (`ModuleGraph`, `IncludeResolver`, the `[2]` tag) no longer apply.

## 2026-12-04: More readable generated code (CodeGen)

After the presentation to the mentors: the generated C++ is correct, but it does not look like code a person would write. The biggest offenders are the anonymous `namespace` holding the program variables and the `{ }` block with `_step` and `_stop` around every `DO` loop. This is solved deterministically, in CodeGen. The rules from "CodeGen control flow" (trip count, variable value after the loop, `EXIT`, `CYCLE`) still apply; only the shape of the code changes.

1. **Program variables are local to `int main()`, without an anonymous `namespace`. Internal procedures receive the host variables they use as parameters by reference.** Replaces contract #12 and "CodeGen declarations" #4 and #5.
   - Parameters for host variables come after the parameters from the Fortran signature, in the same order as in the program's `UnitSymbol.Variables`.
   - A procedure also receives the host variables used by the procedures it calls (transitively), because it passes them on. The set is computed from the `SemanticModel`.
   - Zero initialization stays explicit (`int i = 0;`), because C++ does not zero local variables on its own.

   *Why:* the data flow is visible from the function signature, and variables are where the reader expects them. `main` runs once, so local variables give the same semantics as an implicit `SAVE`. Arrays are in an `Array`, whose elements are on the heap (`std::vector`), so a large array as a local variable does not fill the stack.
   *Rejected:* an anonymous `namespace` (the earlier decision: correct, but it does not look like C++ and hides where a procedure gets its values from); internal procedures as lambdas in `main` (recursion and mutual calls require the right definition order).

2. **A `DO` loop gets temporary variables for the end and the step only when they are needed.** Otherwise the expression goes straight into the `for`, without a `{ }` block around the loop.
   - A **step** that is a literal or a named constant (`PARAMETER`) has a known sign, so the condition is written with `<=` (positive) or `>=` (negative), without a ternary. A variable step still needs a run-time sign check (Control flow #1).
   - The **end** goes directly into the condition if it is a literal, a constant, or an expression whose value the body cannot change:
     - it does not contain the loop variable;
     - it does not contain a function call;
     - none of its variables is changed in the body: by assignment, by `READ`, as a call argument, or as a host variable of a called procedure (#1).

     If any condition does not hold, the end is computed once, into a temporary variable.
   - CodeGen picks the names of the **temporary variables**. When they exist, the block around the loop stays.

   *Why:* most loops have a literal or a variable that the body does not change, so a temporary variable only repeats the value. The trip count is the same, because the end cannot change while the loop runs.
   *Rejected:* always using temporary variables (the current shape, correct but hard to read).
   *Open:* what the temporary variables should be called, and whether the block can be removed even when they exist (e.g. with a unique name per loop). The AI could also suggest names later.
   *Resolved (2026-12-09, Names from `CppNameMap` in CodeGen #3 and #4):* `i_stop`, `i_step`, `x_n`, unique within the unit, so there is no block.

3. **Arrays stay `f2c::Array`.** They are not translated to `int[]` or `std::array`, and indices are not shifted to 0.
   *Why:* `Array` covers lower bounds other than 1, printing a whole array and sections (`v(2:4)`), column-major layout, and arrays as arguments. Shifting indices gives `v[i - 1]` on every access, and shifting the whole loop to 0 requires analyzing every use of the loop variable and its value after the loop. That is expensive and risky for the end of the internship.
   *Rejected:* native 0-based arrays.

4. **Intrinsics that behave the same as in C++ are translated directly to C++, without a runtime function:** `mod` for `INTEGER` is `%`, and for reals `std::fmod` (both take the sign of the dividend, like Fortran); `abs`, `sqrt` and similar go to `std::` functions. A runtime function is used only when C++ does not behave the same (e.g. `ipow`, because `std::pow` computes in `double`). This resolves the open question about `mod` from "CodeGen control flow".
   - `%` has the same precedence as `*` and `/`, so `x * mod(a, b)` must become `x * (a % b)`, not `x * a % b`, which would be `(x * a) % b`.

   *Why:* `a % b` reads like C++, and gfortran gives the same result, so verification passes without extra runtime code.

## 2026-12-05: Diagnostic and report output

Status: **open**, an agreed direction, not an implementation. The mentors suggested that the user should get more readable output, not just a list of diagnostics and a verification report, e.g. text polished by AI.

1. **Deterministic output first**, without a model:
   - a Fortran code snippet from the `SourceSpan`, with `^` under the error location;
   - an explanation per diagnostic code, from a hand-written table (e.g. for `GOTO`: how to rewrite it as a `DO` with `EXIT`);
   - a summary at the end (number of errors and warnings; for `verify`, how many inputs passed and where the first difference is);
   - colors and grouping (Spectre.Console is already in the CLI project).
2. **AI explanation only behind an option** (e.g. `--explain`), in the same optional AI project as name suggestions. The model gets structured diagnostics or the report and a code snippet, and returns an explanation in the context of the user's code: why something is not supported, how to rewrite the Fortran into the supported subset, what the failing inputs have in common.
3. **AI text only supplements the output:**
   - the original diagnostics and the tool's exit code do not change, because scripts and CI depend on them;
   - the AI text goes to stderr, after the original output, and is clearly marked;
   - when the model is not available, the tool works as without the option and says so in one message.
4. **Tests** check what surrounds the model (what the model receives, that the exit code does not change, working without a model), with a fake `IChatClient`. The AI text itself is not snapshot-tested, because it differs from run to run.

*Why:* the deterministic part provides most of the value and is always correct. The model adds what a table cannot (an explanation for specific code), but it can get the line or the cause wrong, so it must not replace the original output.
*Rejected:* AI text instead of the original diagnostics (an invented cause or a wrong line could not be recognized, and the output would no longer be stable for scripts).
*Open:* the name of the AI explanation option (it must not be `--explain`, so it is not confused with the `explain` command).
*Superseded (2026-12-09, "Readable output and `explain` (#79)"):* part 1 (deterministic output) is resolved there. Parts 2–4 remain open.

## 2026-12-05: `DO` loop without a block even when temporary variables exist

Extends "More readable generated code" #2 (2026-12-04) and answers its open question about the block around the loop. When temporary variables are needed (the body changes the end or the step), the `{ }` block around the loop is removed:

1. **The loop variable is set before the `for`, and `_step` and `_stop` are declared in the for-init:**
   ```cpp
   i = 1;
   for (int _stop = n; i <= _stop; i++)
   ```
   When both are needed, they go into the same declaration, step then end: `for (int _step = k, _stop = n; ...)`. Shapes without temporary variables do not change.
2. **Exception: the end or the step reads the loop variable** (`do i = 1, i + 5`). Fortran computes them with the old value, before setting `i = start`, so the temporary variables are computed in a block before the `for`, as before:
   ```cpp
   {
       int _stop = i + 5;
       for (i = 1; i <= _stop; i++)
   ```
   *Superseded (2026-12-09, Names from `CppNameMap` in CodeGen #4):* the temporary variable is still computed before the `for`, but without a block, because its name is unique within the unit (`int i_stop = i + 5;`).

*Why:* the temporary variables still live only in the loop (the for-init scopes them just like a block), the trip count and the value after the loop are the same, and the code has no extra indentation level. In the exception, `i = 1` before the `for` would change the value the end is computed from (for `i = 3` and `do i = 1, i + 5`, gfortran has 8 iterations, and such a translation 6).
*Rejected:* always a block when temporary variables exist (the previous shape); for-init for the exception too (wrong trip count).
*Open:* the names `_step` and `_stop` (still, as in #2). *Resolved (2026-12-09, Names from `CppNameMap` in CodeGen #3):* `i_step` and `i_stop`.

## 2026-12-05: Intrinsics (`Semantics/Intrinsics`, `ExprEmitter`, #50)

1. **The analyzer marks an intrinsic as `IntrinsicCall`**, not as a `FunctionCall` without a symbol. A name is resolved in this order: variable, function from the file (`FunctionCall`), intrinsic, unknown name. An `IntrinsicCall` has no symbol (`GetSymbol` returns `null`), and the result type is in `GetType` like for every expression.
   *Why:* CodeGen should not have to guess that a call without a symbol is an intrinsic. A single enum value says it clearly.
   *Rejected:* a `FunctionCall` without a symbol (a silent convention that breaks easily).
   *Superseded (2026-12-09, Intrinsics in CodeGen #5):* the order is variable, internal function, intrinsic, external function. The rest still applies.

2. **The mechanism is general, and phase 1 supports only `mod`.** The list of intrinsics is a table in `Semantics/Intrinsics.cs` (name, number of arguments, result type rule). An intrinsic that is in the table but not supported in phase 1 (`sqrt`, `abs`, `max`...) is reported as `F2C3001` (Unsupported), so it never reaches CodeGen. Argument types are promoted by a single function, `SemanticAnalyzer.Promote` (decision 11 from 2026-11-25).
   *Why:* the runtime does not have them yet, and the plan schedules them for week 3. Adding a new intrinsic is one row in the table and one emitter, without changing the flow.
   *Rejected:* `mod` built into `ExprEmitter` (every new intrinsic would require changing the analyzer and the switch in the emitter).
   *Superseded (2026-12-08, Intrinsics in CodeGen):* every intrinsic in the table is supported. The mechanism (a table in the analyzer, an emitter table in CodeGen) stays.

3. **CodeGen has an emitter table keyed by intrinsic name.** `mod` is `(a % b)` for integers and `std::fmod(a, b)` for reals. Fortran `MOD` takes the sign of the dividend, like C++ `%` and `fmod`, so the result matches. Arguments are converted to the promoted type with the same mechanism as in assignment (decision 11, `static_cast` only when the types differ). A name the analyzer marks as `IntrinsicCall` but which is missing from the emitter table goes into the `DiagnosticBag` as `F2C4002`, without an exception.

Open:

- Division by zero (`mod(i, 0)`): gfortran aborts the program, while in C++ the behavior is undefined. Not tested in phase 1.
- Mixed argument types (`mod(5, 2.0)`, `max(1, 2.0d0)`): gfortran rejects them, while the analyzer currently promotes them. Argument checking is scheduled for week 3. *Resolved (2026-12-08, Intrinsics in CodeGen #1).*

## 2026-12-07: Arrays in CodeGen (#16)

Extends the runtime decisions (2026-11-27, #2) and "More readable generated code" #3: arrays are `Array<T, Rank>`, and this is the shape CodeGen writes.

1. **Declaration.** When all lower bounds are 1, the short form with upper bounds is written; when at least one is not 1, `Bounds` for every dimension:
   ```cpp
   Array<int, 1> v(5);                                      // integer :: v(5)
   Array<double, 2> m(2, 3);                                // real(8) :: m(2, 3)
   Array<double, 1> a({Bounds(0, 2)});                      // real(8) :: a(0:2)
   Array<int, 2> g({Bounds(1, 2), Bounds(-1, 1)});          // integer :: g(2, -1:1)
   Array<int, 1> z({Bounds(1, 3)}, 0);                      // integer :: z(3) = 0
   Array<int, 1> k({Bounds(1, 3)}, {1, 2, 3});              // integer :: k(3) = [1, 2, 3]
   Array<FixedString, 1> names({Bounds(1, 2)}, FixedString(3));
   ```
   - Bounds are expressions from the model (literal, `PARAMETER`, expression) and are translated like any expression.
   - A scalar initializer is the initial value of every element, goes in the `Bounds` form (the short form has no place for it), and is converted to the element type as for scalars ("CodeGen declarations" #6–#8).
   - An array of strings always uses the `Bounds` form, because every element must know its length.
   - An array without an initializer gets no initial value in the code: `Array` zeroes numbers itself and sets `LOGICAL` to `false`.
   - An array constructor (`[1, 2, 3]` or `(/ 1, 2, 3 /)`) as the initializer of a rank-1 array goes in the `Bounds` form, with a list of values. Each value is converted to the element type as for scalars, and a `LossyCast` gives F2C4001 per value. An exception to the conversion table: an integer value in a `LOGICAL` array is written with `static_cast<bool>`, because `{2}` for `bool` in a C++ list is "narrowing" and does not compile.
   - In an array of strings every value becomes `FixedString(array length, value)`, so it is padded or truncated to the array's length rather than keeping the literal's length.
   - `Array` has a constructor with bounds and a `std::initializer_list` for this. A number of values that does not match the array size aborts the program in a Debug build, like an out-of-bounds index (runtime #5).
   - F2C4002 remains for: an array as a `PARAMETER`, an array initializer that is not a constructor, an array as a value inside a constructor, and a constructor in an assignment (`v = [1, 2, 3]`, whole-array assignment). The parser does not know implied-do (`(/ (i, i = 1, 5) /)`), so it gives F2C1001.

   *Why:* the short form reads like a Fortran declaration, and `Bounds` for every dimension avoids mixing two notations in one declaration (`Array` has no such constructor anyway).
   *Rejected:* always `Bounds` (longer for the most common case).

2. **Array sections (`v(2:4)`) are not supported.** The analyzer reports them as F2C3003 (`UnsupportedArrayShape`), so they do not reach CodeGen (`samples/negative/array_section.f90`). Support is left for later (#63).
   *Why:* the runtime has no sections, and a view of part of an array or a copy needs its own decision (lower bound, empty section, negative step).

3. **Whole-array operations give F2C4002:** whole-array assignment (`v = 0`, `v = w`) and an array as an operand in an expression (`v + 1`, `-v`, `mod(v, 2)`). A whole array may be a `PRINT` item and a `READ` target, because the runtime handles that.
   *Why:* `v = w` would translate to C++ and behave differently: `Array`'s default assignment also copies the bounds of `w`, while Fortran keeps the bounds of `v` and copies only the elements. `v = 0` and `v + 1` would not even compile.
   *Rejected:* `v.fill(0)` for `v = 0` (a special case outside the scope of #16).

*Open:* the analyzer does not check whether the number of values in a constructor matches the array size. gfortran does not compile such a program, while `convert` translates it and the error only shows up at run time.

## 2026-12-08: Subroutines and functions in CodeGen (#17)

1. **Output order:** header, prototypes of all procedures (external and internal, in source order), their definitions, then `int main()`.
   *Why:* mutual calls and recursion work regardless of the order in Fortran.
   *Rejected:* sorting definitions by calls (does not handle cycles).

2. **Signature.** A subroutine is `void`, and a function returns the result type. A dummy argument is `T&`, and for `INTENT(IN)` `const T&`; a string is `FixedString&`, an array `Array<T, Rank>&`. The function result is a local variable (the function name or the name from `RESULT`), zero-initialized, with a `return` at the end of the body, unless the body already ends with `RETURN`.
   *Rejected:* passing `INTENT(IN)` scalars by value (the signature would depend on the type, and behavior changes when the argument and a host variable overlap).

3. **Host variables** ("More readable generated code" #1) are computed by `HostVariableAnalyzer`. A program constant (`PARAMETER`) is in that list like a variable, but as `const T&`; a procedure's local constant that depends on it is therefore `const`, not `constexpr`. When a procedure has its own variable with the same name and only passes the host variable on, that parameter is called `name_host`.

4. **An argument that is not a variable** (literal, expression, `(x)`, `PARAMETER`) for a parameter without `INTENT` is written as `Temporary(value)` (`runtime/f2c/args.hpp`). For `INTENT(IN)` it is passed directly, except `(x)`, which stays a copy.
   *Why:* C++ does not bind a temporary to `T&`, and a helper variable before the statement does not work in a `DO WHILE` or `ELSE IF` condition, which is evaluated several times or only sometimes.
   *Rejected:* temporary variables before the statement.

   - An `INTENT(IN)` variable passed to a parameter without `INTENT` is written with `const_cast`, because gfortran passes the same variable.
   - For `INTENT(OUT)` and `INTENT(INOUT)`, an argument that must not be modified gives F2C4002 (gfortran does not compile it, and the analyzer does not check it yet).
   - The argument and parameter types always match, because the analyzer rejects a difference (F2C2006), so CodeGen has no `static_cast` for arguments; a mismatch is an exception.
   - A subroutine that modifies a dummy bound to a literal is not valid Fortran (gfortran crashes in that case), and the translation modifies a temporary copy.

5. **String arguments.** A literal and `//` are wrapped in `FixedString(length, value)`, with the parameter's length or, for `len=*`, the value's length (in bytes, like gfortran). F2C4002 is given for: a variable whose length differs from the parameter's fixed length, a value shorter than the parameter, and a parameter whose length is neither a number nor `*`.
   *Why:* `FixedString&` carries the argument's length, so the procedure would see more or fewer characters than in Fortran.
   - A `character` length can be any constant integer expression (`len=n`, `len=2*n`); the analyzer computes it, and a negative one becomes 0. A non-constant length gives F2C3002, and a constant that is not an integer gives F2C2006. `len=*` on a local variable also gives F2C2006.

6. **`SAVE`.** A procedure's local variable with an initializer (`VariableSymbol.IsSaved`) is `static`. The `SAVE` attribute and statement are not supported (F2C3001), now also in internal procedures.

7. **A function type declaration** (`integer :: kvadrat` alongside an external function `kvadrat` that is called) does not produce a variable, because in C++ it would shadow the function.

8. **F2C4002 remains for:** a function that returns an array, a `character` result without a numeric length, and an internal and an external procedure with the same name.

9. **A dummy array is a view, `ArrayView<T, Rank>`** (`runtime/f2c/array.hpp`), and for `INTENT(IN)` `ArrayView<const T, Rank>`. It is passed by value, does not own the elements (writes change the actual argument), and gets its bounds in the body, in declaration order:
   ```cpp
   void s(ArrayView<int, 1> a, const int& n)
   {
       a.setBounds({Bounds(1, n)});
   ```
   Replaces `Array<T, Rank>&` from issue #17. Local arrays and host arrays stay `Array` (a host array is `Array<T, Rank>&`).
   - Every dummy array has a view, even when its bounds match the argument.
   - The argument's bounds and rank do not have to match the parameter (Fortran sequence association): the view sees the elements in column-major order. A dummy larger than the argument aborts the program in a Debug build, like an out-of-bounds index (runtime #5).
   - An `INTENT(IN)` dummy array passed to a parameter without `INTENT` is written as `a.asMutable()`.
   - F2C4002 remains when the argument is not a whole array (`(v)`) and when the element length of a string array differs from the parameter's fixed length.

   *Why:* a Fortran dummy array has the bounds from its own declaration (`a(n)`, `a(0:n-1)`), while `Array&` carries the argument's bounds. One rule for all dummy arrays is simpler than a special case for matching bounds.
   *Rejected:* translating only when the bounds are the same constants, otherwise F2C4002 (`a(n)`, the most common form, would not work); the same with a run-time bounds check (a correct program would abort); copy-in/copy-out, because it copies the whole array on every call and changes behavior when the argument is also visible another way (host variable).

10. **`RECURSIVE`** is accepted before `SUBROUTINE` and `FUNCTION`, and for a function before or after the type. The AST does not record it, because CodeGen does not need it: prototypes come before definitions, so a function may call itself and others. The word is not reserved (`procPrefix : ID`, checked by `AstBuilder`).
    - Recursion without `recursive` is not rejected (it is valid since Fortran 2018).
    - `f(...)` inside a function `f` without `RESULT` gives F2C2006, as an error in gfortran.

    *Rejected:* recording `recursive` in the AST to reject recursion without it (a contract change for a program that fails verification anyway); a reserved word in the lexer (a variable named `recursive` could no longer be parsed).

11. **String `PARAMETER`.** The analyzer evaluates string literals and `//`. `ConstantValue` has exactly the declared length (padded with blanks or truncated), and for `len=*` the length in `FortranType.CharLength` is the length of the value in UTF-8 bytes, as in gfortran. The contract does not change.

*Open:* procedure names that are taken in C++ fall under the open question in "Runtime names". All known limitations and suggestions for improvement are in [limitations.md](limitations.md).

## 2026-12-08: Intrinsics in CodeGen (#50)

The behavior was checked against gfortran 14.2 (the command from Verification #2).

1. **Argument types are checked as in gfortran.** A wrong type, rank or dimension gives F2C2006, and a wrong number of arguments still gives F2C2005.

   | intrinsic | arguments | result |
   |---|---|---|
   | `abs` | number | argument type |
   | `mod`, `min`, `max` | all `INTEGER` or all real; `REAL` and `DOUBLE PRECISION` may be mixed | the wider of the types |
   | `sign` | numbers of the same type and kind | argument type |
   | `sqrt`, `exp`, `log`, `log10`, `sin`, `cos`, `tan`, `asin`, `acos`, `atan`, `atan2`, `sinh`, `cosh`, `tanh` | real, same type and kind | argument type |
   | `real`, `dble`, `int` | number | `REAL`, `DOUBLE PRECISION`, `INTEGER` |
   | `nint`, `floor`, `ceiling` | real | `INTEGER` |
   | `size` | array and, optionally, an integer `dim`; a constant `dim` must be from 1 to the rank | `INTEGER` |
   | `len` | `CHARACTER` (scalar or array) | `INTEGER` |
   | `sum`, `maxval`, `minval` | numeric array | element type |

   - `mod(5, 2.0)`, `max(1, 2.0d0)`, `sign(x, d)` and `atan2(x, d)` are errors in gfortran too, while `mod(x, d)` and `max(x, d)` are accepted (as a GNU extension) and computed in `DOUBLE PRECISION`.
   - `min`, `max`, `maxval` and `minval` over strings are valid Fortran that is not translated: F2C3005 (Unsupported).
   - An elemental intrinsic over an array (`sqrt(v)`) returns an array of the same rank, so CodeGen gives F2C4002 as for any whole-array operation ("Arrays in CodeGen" #3).

   *Why:* the analyzer must not accept a program gfortran rejects, nor reject one gfortran compiles.
   *Rejected:* promoting all mixed types (the earlier behavior); a strict standard check, which would reject `max(x, d)`.

2. **Shape in C++.** Direct, where C++ behaves the same:

   | Fortran | C++ |
   |---|---|
   | `sqrt(x)` and other math functions | `std::sqrt(x)`; a `REAL` literal has the `f` suffix, so the `float` overload is chosen |
   | `abs(a)` | `std::abs(a)` |
   | `mod(a, b)` | `(a % b)`, real `std::fmod(a, b)` |
   | `min(a, b)`, `max(a, b, c)` | `std::min(a, b)`, `std::max({a, b, c})` |
   | `sign(x, y)`, real | `std::copysign(std::abs(x), y)` |
   | `real`, `dble`, `int` | `static_cast`, only when the type changes (contract #11), without F2C4001 |
   | `nint(x)` | `static_cast<int>(std::lround(x))` |
   | `floor(x)`, `ceiling(x)` | `static_cast<int>(std::floor(x))`, `static_cast<int>(std::ceil(x))` |
   | `size(a)`, `size(a, d)` | `static_cast<int>(a.size())`, `static_cast<int>(a.size(d))` |
   | `len(s)` | `static_cast<int>(s.length())` |

   - Arguments of `mod`, `min` and `max` of different kinds get `static_cast<double>`.
   - `(a % b)` is always in parentheses ("More readable generated code" #4).
   - `sign(a, b)` for `-0.0` gives a negative result both in gfortran and with `copysign`.
   - `nint`: `lround` rounds half away from zero, like Fortran. *Rejected:* `static_cast<int>(x + 0.5f)`, wrong for negative numbers and for `0.49999997`.
   - `size` and `len` return `int`, because C++ returns `size_t`, and mixing it with `int` changes the result.
   - `len` of an expression that is not a variable but has a known length is written as a number (in bytes): gfortran does not call `f` for `len(f())`. `len` of a `character(len=*)` array gives F2C4002, because an empty array has no element that knows the length.
   - `size`, `sum`, `maxval` and `minval` require a whole array (also in parentheses); an expression (`sum(v + 1)`) gives F2C4002.
   - `NaN`, and `0.0` versus `-0.0`, in `min` and `max` are not emulated: gfortran gives different results for the same values with `-g` and with `-O2`.

3. **The runtime has only what C++ lacks:**
   - `intSign(a, b)` for integer `sign`. *Rejected:* `(b < 0 ? -std::abs(a) : std::abs(a))`, which writes the argument twice.
   - `size(dim)` on `Array` and `ArrayView`. A dimension out of range aborts the program in a Debug build, like an out-of-bounds index (runtime #5).
   - `sum()`, `maxval()` and `minval()` on `Array` and `ArrayView`, as in gfortran: an empty array gives 0, the lowest (`maxval`: `-2147483648`, `-3.40282347E+38`) or the highest value of the type respectively; `NaN` is skipped unless all are `NaN`; of `0.0` and `-0.0`, the first one is kept.

   *Why methods rather than functions `sum(a)`:* a user procedure named `sum` or `maxval` would clash with the runtime function, so C++ could silently call the wrong one. For the same reason `intSign` has an uppercase letter, which a Fortran name in the AST never has.
   - `mod` was removed from `ops.hpp`.

4. **Generated code includes the standard headers it uses itself** (`<algorithm>`, `<cmath>`, `<cstdlib>`), after `#include "f2c/runtime.hpp"`, in alphabetical order. `ExprEmitter` collects them while emitting (`RequiredHeaders`), and `CodeGenerator` writes them at the top when it emits the whole file. A program without such calls has none.
   *Why:* a `std::` function must not depend on what the runtime includes indirectly.
   *Rejected:* always all headers (noise in every file); including them from `runtime.hpp` (the generated code would not show what it depends on).

5. **An external function with an intrinsic's name does not shadow the intrinsic** (2026-12-09). A name is resolved in this order: variable, internal function, intrinsic, external function.
   - The external function is still translated, calls just do not target it. Inside its own body it targets itself (recursion).
   - Its declaration gets the warning F2C2011 (`IntrinsicShadow`), like gfortran's `-Wintrinsic-shadow`; the exit code does not change.
   - With `EXTERNAL`, gfortran calls the user's function. `EXTERNAL` is not supported (F2C3001), so such a program produces no translation. Once it is supported, such a name must bind to the external function.
   - An external subroutine with an intrinsic's name (`call sqrt(x)`) is called like any other.

   *Why:* that is how gfortran behaves, and calling the user's function would silently give different output.
   *Rejected:* the external function before the intrinsic (the earlier behavior); an error for such a name (gfortran compiles the program).

*Open:*

- The `kind` argument (`real(x, 8)`, `int(x, 4)`) is valid Fortran, but gives F2C2005.
- An intrinsic in a constant (`parameter :: n = max(2, 3)`) gives F2C2007.
- `mod(i, 0)`, and `int` or `nint` outside the `INTEGER` range: undefined behavior in C++.

## 2026-12-09: `DO` loop with a `REAL` variable (#51)

Continues "Control flow" #5. A loop whose variable is `REAL` or `DOUBLE PRECISION` is no longer F2C4002. The `INTEGER` shape does not change.

1. **Code shape** (`<double>` for `DOUBLE PRECISION`):
   ```cpp
   x = 0.0f;
   for (long _n = f2c::tripCount<float>(x, 1.0f, 0.1f); _n > 0; _n--, x += 0.1f)
   ```
   - The counter and the variable advance in the for-increment, so `continue` does not skip them, and `break` leaves `x` at that iteration's value. The default step is `x++`.
   - Start, end and step go through `EmitConverted`, as with an `INTEGER` variable.
   - The end is read exactly once, in `tripCount`, before the first iteration, so the body cannot change it (neither the variables in it nor a function call in it). `_stop` is therefore needed only when the end reads the loop variable (`x + 5.0`, `f(x)`, a host variable of a called function), because it has to be computed before `x = start`. The `INTEGER` shape still uses `IsStable`, because it reads the end on every iteration.
   - The step is added on every iteration, so `_step` is needed when the body changes it or it reads `x`.
   - If `_step` or `_stop` is needed: a block around the loop, in which they are computed before `x = start`. It goes in a block because `long _n` and `float _step` cannot share one for-init declaration.
     *Superseded (2026-12-09, Names from `CppNameMap` in CodeGen #4):* they are computed before `x = start`, without a block.
2. **`f2c::tripCount<T>(start, stop, step)`** is in `runtime/f2c/loop.hpp`: `0` for an empty loop, otherwise `(long)((stop - start) / step) + 1`, computed in `T`.
3. **The name `_n`** for the counter, like `_step` and `_stop`.

*Why:* the helper evaluates each argument once (an end with a function call is not evaluated twice), the code is shorter and free of parentheses and casts, and C++ has no counted loop that behaves like gfortran ("More readable generated code" #4: a runtime function when C++ does not behave the same).
*Rejected:* the formula from the issue, `max(int((end - start + step)/step), 0)` (wrong trip count for real loops because of rounding, e.g. `-2.0, -1.2, 0.1` and `-2.0, -0.5, 0.3`, which have 8 and 6 iterations in gfortran); an expression written inline in every loop (repeats the end and the step, needs casts); a `for` with the condition `x <= end` (wrong trip count); the same shape for `INTEGER` too (no need, the formulas are the same, and the existing shape is more readable).
*Open:* the name `_n` (like `_step` and `_stop`). *Resolved (2026-12-09, Names from `CppNameMap` in CodeGen #3):* `x_n`.

## 2026-12-09: AI name suggestions (`INameSuggester`, `NameValidator`)

1. **The AI only suggests variable names, it does not write C++.** The tool first determines deterministic names (`CppNameMap`), then the model, if enabled, suggests replacements. A suggestion changes only the entry in the map, and only once it passes validation.
   *Rejected:* letting the model generate C++ (correctness cannot be guaranteed); a loop with `verify` until it matches (always gives `Match` because the output does not depend on names, and every round is two compilations plus a model on the CPU).

2. **The contract is `INameSuggester` in `Core`** (`SuggestAsync(model, unit, names, ct)` returns `Symbol → name`), where `names` is the active `CppNameMap` used by `Transpiler`. `Core` does not depend on `Fortran2Cpp.Ai`; only `Cli` wires in the implementation. `SemanticModel` does not change.
   *Why:* the prompt and the validation must see the names already assigned in the unit and in earlier units; a new map would miss collisions.
   *Superseded (2026-12-10):* the previous contract without a `CppNameMap` argument, which forced the suggester implementation to build the context from a separate map.

3. **What gets renamed:** only local variables and arguments (`VariableKind.Local`, `Dummy`). Procedures, function results and `PARAMETER` constants are not renamed. For internal procedures, host variables are not sent to the model, because it sees them as references.
   *Superseded (2026-12-10, Procedure names in `CppNameMap` #2):* the procedure whose unit was sent to the model is also renamed.

4. **Validation rules** (`NameValidator`, deterministic, no model). A suggestion is rejected if:
   - the symbol is not in that unit or is not of an allowed kind (point 3),
   - the name does not match `^[a-z_][a-z0-9_]*$` or is longer than 40 characters,
   - it is a C++ keyword, `main` or a runtime name (`ipow`, `rpow`, `concat`, `compare`, `stop`; because of `using namespace f2c;`),
   - it equals a name already used in the same unit tree (unit, host, internal procedures) or a procedure name in the file,
   - it collides with another suggestion from the same response (the second suggestion in order is rejected).

5. **Fallback is per name.** A rejected suggestion keeps the deterministic name, and the other accepted suggestions apply. If there are rejected suggestions, the model gets one retry with the history of the first response; the retry results replace only the suggestions for the same symbols, and valid suggestions from the first response stay.
   *Why:* one invalid item should not cancel valid renames, while the model gets a chance to fix the rejected items.
   *Rejected:* discarding the whole first response, or retrying without a limit.

6. **A rejected suggestion is not a diagnostic.** It does not go into the `DiagnosticBag`; it shows only in the optional stderr output. An unavailable model, a timeout or bad JSON is not an error either.

7. **The AI is optional.** Without `--ai-names` the `Ai` module is not loaded, and the exit codes and diagnostics are the same as always. `verify` never goes through the model.

8. **The Ollama availability check has a 3-second limit.** The check uses a token linked to the caller's token; a timeout gives the same warning/fallback as an unavailable service.
   *Why:* the CLI must not hang for long before the user can continue without AI.
   *Rejected:* an unbounded HTTP request; ignoring user cancellation.

9. **The cache is keyed by a SHA-256 hash of the model and the exact prompt messages** (roles and text), not just the unit name. A change in the source code or the prompt therefore creates a new entry. The key also includes `IUnitPromptFormat.CacheKey` (the retry template and the JSON schema), because they do not appear in the first messages. The cache stores the first response and, if one was needed, the retry response.
   *Why:* the same unit name can have a different source or name context; a stale response must not be applied.
   *Rejected:* a key from the model/unit only (collisions between inputs); caching only the final retry response (the valid suggestions of the first response would be lost).

*Resolved:* on a suggestion conflict, the first one in order is accepted and the later one is rejected. The 40-character limit remains a validation rule.

## 2026-12-09: `convert` with verification (`Fortran2Cpp.Cli`)

Resolves the "Open" item from CLI #9.

1. **After translating, `convert` runs the same verification as `verify` by default;** `--no-verify` skips it. The verification flow (CLI #5–#8) is in `VerificationRun`, and the `--timeout` and `--inputs` options are in `VerificationOptions`, so both commands call the same code.
   *Why:* a translation nobody compared against gfortran does not mean it behaves the same, and that is what the tool promises. When verification is the default, it cannot be forgotten.
   *Rejected:* `convert --verify` as an opt-in option (easy to forget, and an unverified translation stays the default); verification only through `verify` (two calls for every translation).

2. **Order:** translation → verification setup (inputs folder, tools from CLI #6, runtime) → write (stdout or `-o`) → verification. When translation fails, the tool returns 2 and verification is never reached, so compilers are not needed. When setup fails, the tool returns 1 and writes nothing, neither to stdout nor to `-o`.
   *Why:* a translation error is reported even on a machine without gfortran, and a missing tool or inputs folder does not leave half a project behind.
   *Rejected:* checking tools before translation (without gfortran the user would not even see translation errors).

3. **Exit codes are from CLI #1:** 0 when the translation was written and all inputs are `Match`, 2 for a translation error, and 3, 4 and 5 from verification (the highest among the inputs). The translation stays written even when verification fails, so it can be inspected and fixed.

4. **Without `-o` the C++ goes to stdout, and for verification it is written as `<sample name>.cpp` into the verification temp folder** (CLI #7). When all inputs are `Match`, the folder is deleted. Otherwise it stays, with the `.cpp` and the executables, and its path is printed to stderr. With `-o`, the written `<sample name>.cpp` is verified, and the runtime for g++ is the `f2c/` next to the tool, as with `verify` (CLI #7).
   *Rejected:* `--verify` only with `-o` (quick inspection on stdout would stay unverified).

5. **For `convert` the verification report goes to stderr;** for `verify` it still goes to stdout.
   *Why:* `convert`'s stdout stays pure C++ (CLI #2), so `convert x.f90 > x.cpp` also works with verification.
   *Rejected:* the report on stdout when `-o` is given (the same report would go to different places depending on an option).

6. **`--timeout` and `--inputs` mean the same as for `verify`** (CLI #5, #8). Together with `--no-verify` they are a usage error (code 1).
   *Why:* an option that does nothing is not accepted silently.

*Open:* nicer verification report output (a mentor suggestion; "Diagnostic and report output").

## 2026-12-09: AI options in the CLI (`AiOptions`)

1. **`convert` gets `--ai-names`, `--ai-model` and `--ai-endpoint`.** The default model is `qwen2.5-coder:3b`, and the address `http://localhost:11434` (#69). The address must be an absolute `http` or `https` URL. `verify` does not have these options (AI name suggestions #7).
   *Superseded (2026-12-10, Procedure names in `CppNameMap` #5):* the default model is `qwen2.5-coder:7b`.
2. **`--ai-model` and `--ai-endpoint` without `--ai-names` are a usage error** (code 1), for the same reason as `--timeout` with `--no-verify`.
3. **`--ai-names` connects the Ollama implementation to `Transpiler.RunAsync` through `INameSuggester`.** `Cli` builds `OllamaNameSuggester` from the chosen model and endpoint, and `Transpiler` builds the deterministic `CppNameMap`, calls the model per unit, and applies the acceptable suggestions through `NameValidator` before `CodeGenerator`. Every change actually accepted goes into `TranspileResult.NameChanges` and to stderr as `AI name: old -> new (unit unit_name)`. An unavailable model, a timeout and a bad response fall back to the deterministic names, with no change lines.
   *Why:* `Core` does not depend on the Ollama package, and a single name table prevents collisions in the generated C++.
   *Rejected:* the model generating C++ directly (correctness is not guaranteed) and a loop between `verify` and the model (inputs and the exit code do not depend on names).

*Resolved:* the model timeout (#69), in the section "AI name suggestions" (#8 and `AiOptions.Timeout`).

## 2026-12-09: Readable output and `explain` (#79)

Resolves part 1 of the section "Diagnostic and report output" and its open questions. Depends on "`convert` with verification".

1. **Two output styles, `plain` and `pretty`, and the option `--style auto|pretty|plain`** for `convert` and `verify` (default `auto`; the value is case-insensitive, and an unknown one is a usage error, code 1).
   - `plain` is the output as it was before this section, byte for byte: `Diagnostic.ToString()` in `Ordered()` order, `ConsoleReporter` for the verification report, then `Build files kept in: …`. This is the contract for scripts, CI and agents (CLI #2).
   - `pretty` writes a header `severity[code]: message`, `--> file:line:column`, a snippet of the line with `^` (from `StartColumn` to `EndColumn`, and a single `^` when the span covers several lines), `= help:` and `= more: fortran2cpp explain <code>`; the verification report as one line per input (symbol and color by result, the first difference indented below); a translation and verification summary.
   - Channels do not change: diagnostics and tool messages go to stderr, the verification report as before (`verify` stdout, `convert` stderr). There is no log file.
   *Why:* readable output is for a person at a terminal, while plain stays stable for machines. The name `--style` does not get in the way of the `explain` command or a future AI option.
   *Rejected:* `--pretty`/`--no-pretty` (the two styles are not a boolean, and `auto` would have no name); a log file (CI and agents read stderr directly).

2. **`auto` looks at the output that part of the output goes to.** `Program.cs` passes `CliApp.StartCli` the terminal state (`TerminalInfo`: `!Console.IsOutputRedirected`, `!Console.IsErrorRedirected`, `NO_COLOR`); without it (tests with a `StringWriter`) `auto` is always `plain`. Diagnostics and the translation summary depend on stderr, the verification report and its summary on the report's output. When the two differ (e.g. `verify > report.txt`), each part chooses on its own (`SplitReportWriter`). `--style pretty` on an output that is not a terminal writes the same output without colors and without wrapping to the width.
   *Colors:* only on a terminal and only when `NO_COLOR` is unset or empty (no-color.org); with `NO_COLOR` the output is `pretty` without colors. Colors come from Spectre.Console (`IAnsiConsole` over the writer passed in), so they do not mix with the C++ output.
   *Rejected:* `auto` based on stdout only (`convert > x.cpp` would leave an ugly plain output on the terminal, while stderr is the terminal there); a single writer for both outputs (the mixed case would put pretty output into a file).

3. **A code's title is in `Core`, its explanation in `docs/diagnostics/<code>.md`.**
   - `[Description("…")]` above every constant in `DiagnosticCodes` is a short English title, alongside `DiagnosticCodes.All()` (by reflection, sorted by code) and `TryGetTitle`. This adds metadata to `Diagnostics/` (part of the contract) and does not change behavior.
   - An explanation file has a fixed shape: `# CODE: title` (the same as `[Description]`), text, then an optional `## Help`. The first sentence of that section is the `help:` line in `pretty` output. The files are embedded into `Fortran2Cpp.Cli` as resources, and the same text reads on GitHub. A test requires a file for every code and a code for every file, and the same title in both places.
   - They are written in English (that is what the tool prints) from the places where the code is reported, and F2C1002 is reserved and not reported anywhere.
   *Why:* the title is part of the code's meaning, so it sits next to it; the explanation is longer and belongs in the documentation. One list (code + files) replaces `docs/analiza.md`, which does not exist.
   *Rejected:* a table of explanations in code (unreadable on GitHub, two places to edit); the title only in the `.md` (`explain` without an argument would depend on resources).
   *Section format:* the issue proposed "How to rewrite"; `## Help` was chosen, because the first sentence must fit on one line and does not always mean rewriting (e.g. F2C9001).

4. **`Info` in `pretty` output** (e.g. F2C2003) gets a header, `-->`, `help` and `more`, but no code snippet. It is not counted in the translation summary.
   *Why:* an implicit type is a notice, not an error, so it should not take five lines; `help` says what to do (`implicit none`).
   *Rejected:* collapsing all `Info` into one line with an option for details (another option for little benefit).

5. **`ConsoleReporter` no longer colors.** It used to set `Console.ForegroundColor`, i.e. it colored the actual console, not the writer it writes to (with `convert`, colors could end up around the C++ output). The text is the same. Colors now come only from `pretty`.

6. **Summary.** Translation: `Translation: 1 error, 0 unsupported, 0 warnings, no C++ generated (exit code 2: translation failed)`; not printed when there are no errors, unsupported constructs or warnings. Verification: `Summary: 1/2 inputs match, build files kept in <folder> (exit code 3: output differs from gfortran)`. In `pretty` mode the kept folder is in the summary, not on a separate line.
   *Rejected:* a summary that repeats every diagnostic (the output would double).

7. **`explain [code]`.** Without an argument it prints the code and title of every code to stdout, and with a code (case-insensitive) the full explanation text (the title without `#`). An unknown code: a message on stderr, code 1. It works without compilers and without an input file.
   *Rejected:* severity in the list (severity belongs to a `Diagnostic`, not to a code, so the list of codes has nowhere to take it from; the issue mentioned it).

*Open:* the AI explanation (section "Diagnostic and report output", parts 2–4).

## 2026-12-09: Names from `CppNameMap` in CodeGen (#75)

Follows #66. `Transpiler` already built a `CppNameMap`, but CodeGen wrote the Fortran names, so `integer :: new` gave `int new` (does not compile).

1. **`CodeGenerator` receives the `CppNameMap` through its constructor, and every emitter writes the variable name from the map:** declarations, expressions, array elements, procedure signatures, the result `return`, the `DO` loop variable and host variables. Procedure names are not in the map and stay Fortran names. `SemanticModel` does not change.
   - An emitter created without a map (emitter unit tests) builds one from the model (`CppNameMap.Build`), so it gets the same names as `Transpiler` without AI suggestions.
   - A node not bound to a variable keeps its Fortran name. In the real flow this does not happen, because the analyzer binds every name; it happens only in a hand-built AST in a test.

2. **`CppNameMap.Generated(unit, owner, base)` gives a name that CodeGen introduces itself:** `base`, and if that is taken `base2`, `base3`... A name is taken if it is a Fortran name in the same unit tree, a keyword, a runtime name, a procedure name in the file, or a name `Generated` already gave out. The new name is recorded as taken, so an AI replacement cannot get it either (`IsTaken`). The same owner and base always return the same name, so two calls to `Generate` give the same code. The owner is compared by reference, like a node in the `SemanticModel` (contract #3): two loops with the same content are equal `record`s, but they get different names.

3. **Temporary variable names are `{variable}_stop`, `{variable}_step` and `{variable}_n`** (the C++ name of the loop variable), and a host variable alias is `{name}_host`. A second loop with the same variable gets `i_stop2`.

4. **A `DO` loop has no `{ }` block even when temporary variables are needed:**
   ```cpp
   int i_stop = i + 5;               // the end reads the loop variable
   for (i = 1; i <= i_stop; i++)

   float x_step = s;                 // REAL loop
   x = 0.0f;
   for (long x_n = f2c::tripCount<float>(x, 1.0f, x_step); x_n > 0; x_n--, x += x_step)
   ```
   Temporary variables are still computed before `i = start` (Fortran computes the end and the step with the old value). The for-init shape (`i = 1; for (int i_stop = n; ...)`) for an `INTEGER` loop whose end does not read the loop variable does not change.

*Why:* a name unique within the unit is what the block used to guarantee (that two temporaries with the same name do not collide), and the code has no extra indentation level. A name with the loop variable says what it belongs to (`i_stop`), unlike `_stop`. One name table for everything CodeGen writes prevents a temporary name from colliding with a Fortran variable (`integer :: i_stop`) or with an AI suggestion.
*Rejected:* a block around the loop (the previous shape); the fixed names `_stop`, `_step`, `_n` (collisions without a block); a per-loop counter (`_stop1`, `_stop2`), because it does not say which variable it belongs to; comparing the owner with `Equals` (two loops with the same content would get the same name).
*Open:* procedure names that are C++ keywords or `main` (`subroutine delete`) still give C++ that does not compile; for that, `CppNameMap` needs to map procedures too.
*Resolved (2026-12-10, Procedure names in `CppNameMap` #1).*

## 2026-12-09: Building the generated project without CMake (#52)

1. **The generated project (`convert -o`) is `<sample name>.cpp` and `f2c/`, without `CMakeLists.txt`.** It is built with a single call, as verification does (CLI #7): `g++ -std=c++20 -I <folder> <folder>/<sample name>.cpp -o <program>`, where `<folder>` is the one containing `f2c/`. The tool does not look for `cmake`, neither for `convert` nor for `verify`. An example is in the README ("Usage").
   *Why:* the project is a single `.cpp` file and a header-only runtime, so CMake adds nothing that `-std=c++20` and `-I` do not cover, while requiring yet another tool on the machine. Multiple files and modules are out of scope ("Scope for the final week" #2), and only with them would a build system make sense.
   *Rejected:* a `CMakeLists.txt` in `convert -o` and a `cmake` check before `verify` (the original plan in #52; dropped from the plan with the mentors).

2. **CLI E2E tests run over all of `samples/free-form/`.** The list of samples is read from the folder (every `.f90` and every folder with a `main.f90`), not written by hand, so a new sample enters the `convert` and `verify` tests on its own. For samples with `inputs/`, verification must report `Match` for every input.
   *Rejected:* a hand-written list of supported samples (needed while CodeGen did not cover the whole corpus, #39).

## 2026-12-10: The `cache` command (`Fortran2Cpp.Cli`)

1. **`fortran2cpp cache info` and `fortran2cpp cache clear`.** `info` prints the AI response cache folder, the number of entries and the total size; `clear` deletes the entries and prints how many were deleted. The command without a subcommand is a usage error (code 1).
   *Why:* the cache is never cleaned up on its own ("AI name suggestions" #9), and a new entry appears with every change to the source, the prompt or the model, so entries nobody will read pile up. The path depends on the system, so deleting it by hand requires the README.
   *Rejected:* a `--clear-cache` option on `convert` (deletion is not part of translation); automatic deletion of old entries (needs an age policy, and the cache is small).

2. **The folder is the same as for `convert --ai-names`:** `AiCache.DefaultDirectory` in `Fortran2Cpp.Ai`, which `AiOptions.CacheDirectory` also uses. `CliApp.StartCli` takes an optional folder, for tests only, so a test never touches the real cache.

3. **Only `*.json` directly in the cache folder is deleted**, not subfolders or other files, so a misconfigured path does not delete someone else's files. An empty or missing folder is a success (code 0) with a message, and `info` does not create the folder.

4. **A file that cannot be deleted** is printed to stderr, the others are deleted, and the exit code is 1, as for a folder that cannot be written (CLI #1). No new exit code is introduced.

5. **The command works without a model and without Ollama:** it uses only `AiCache` (file operations), so `OllamaSharp` and the model client are not loaded.

## 2026-12-10: Procedure names in `CppNameMap` (#77)

1. **`CppNameMap` gives a C++ name to procedures too** (the `UnitSymbol` of subroutines and functions; the program is `main` and is not in the map). CodeGen writes the procedure name from the map in the prototype, the definition and every call (`CALL` and function call), so a call always follows the definition: both read the same symbol from the `SemanticModel`. A procedure name that is a C++ keyword, `main` or a runtime name gets a `_` like a variable (`subroutine delete` → `delete_`), checking that no procedure or variable in the file uses the new name. A function result without `RESULT` has the same C++ name as the function and changes together with it. `SemanticModel` and the AST do not change.
   *Why:* `subroutine delete` gave C++ that does not compile (the open question from #75), and AI renaming of procedures (point 2) needs the same place for the name.
   *Rejected:* renaming by the name's text in CodeGen (the call and the definition could diverge); a separate map for procedures (two sources of taken names).

2. **The AI also suggests the procedure name.** Besides the unit's variables (`v1`, `v2`...), the model also gets the procedure itself as `p1` (e.g. `p1: faktorijel (FUNCTION)`), if the unit is not the program. A procedure is renamed only while its own unit is being processed; internal procedures and other procedures are in the list of taken names. The validation rules are the same as for variables ("AI name suggestions" #4), and a procedure name is taken if any procedure or variable in the file uses it, because a function in C++ is visible in the whole file and a local variable with the same name would shadow it. An accepted procedure name is taken for all variables afterward. The old procedure name stays taken, as with variables.
   *Why:* procedure names do not appear in the program's output, so renaming does not affect verification, and readability depends on them just as much as on variable names.
   *Rejected:* renaming a procedure from the unit that calls it (several units would suggest different names for the same symbol).

3. **The AI change output** (`AiNameChange`) has a line for the procedure too; a function result that changed its name together with the function does not get a separate line.

4. **The prompt asks for names for C++ code, in English.** `Prompts/system.txt` says that the Fortran source is there only to show what a name does, that all names are in English (Serbian ones are translated: `brojac` → `counter`), that a name does not carry a kind or type (`_subroutine`, `_argument`, `_int`), and that a clear English name stays the same. Short examples of good and bad names come with the rules. The validator does not change: these rules are not checked deterministically, because "English" and "clear" cannot be checked without a dictionary.
   *Why:* without this, `qwen2.5-coder:3b` mixed Serbian and English and copied the description from the list into the name (`odbrojavanje_subroutine`, `n_argument`).
   *Rejected:* removing the description (`SUBROUTINE`, `argument`) from the list (the model loses the name's role); rejecting suffixes in the validator (a suffix list is never complete, and `total_count` is a valid name).

5. **The default model is `qwen2.5-coder:7b`** (`--ai-model`, `AiOptions`). On four samples with procedures (09, 10, 15, 16), 7b gave names by meaning (`call_count`, `length`/`width`, `factorial`, `square`), while 3b copied the example from the prompt (`item_count` for every counter) and added prefixes (`calculate_factorial`). 7b still changes short, clear names (`i` → `index`, `n` → `number`).
   *Why:* better names are the whole point of `--ai-names`, and the model is called once per unit, so a slower response is acceptable.
   *Rejected:* staying on 3b with more rules in the prompt (a small model does not follow individual rules); a larger model (slow on a CPU, and 7b already gives good procedure names).
   - The model is about 4.7 GB (3b about 1.9 GB) and slower on a CPU. Anyone who wants a smaller one passes `--ai-model qwen2.5-coder:3b`.

## 2026-12-11: Model timeout in the CLI (`--ai-timeout`)

Extends "AI options in the CLI" and "AI name suggestions" (`AiOptions.Timeout`).

1. **`convert` gets `--ai-timeout <seconds>`**, the time to wait for the model's response for one unit. The default is 60 s, like `AiOptions.Timeout`, and the minimum is 1 s. A value that is not an integer or is less than 1 is a usage error (code 1). Like `--ai-model` and `--ai-endpoint`, it is a usage error without `--ai-names` (#2 in "AI options in the CLI"). A unit without a response in time still keeps the deterministic names and does not go into the cache.
   *Why:* on a slow machine the 7b model does not respond within 60 s for some units, so they never get names, and every run waits another 60 s for each such unit.
   *Rejected:* milliseconds like `--timeout` (a model response takes tens of seconds, so the values would be unreadable, e.g. `180000`); waiting without a limit (the CLI could hang forever); sharing the limit with `--timeout` (that is the program run limit during verification and has nothing to do with the model).

2. **The timeout warning names the unit and suggests a larger `--ai-timeout`:** `AI: model '…' did not respond within 60s for unit 'position', keeping the default names. Try a larger --ai-timeout.` It still goes to stderr and is not a diagnostic ("AI name suggestions" #6).
   *Why:* without the unit name, several warnings do not show which procedures were left without names, and the user does not know the limit can be extended.
   *Rejected:* the advice only once, after all units (`Transpiler` does not know why the suggester returned an empty response, and adding that changes `INameSuggester`, part of `Core`).

## 2026-12-11: English as the project language

1. **Documentation, code comments and every message the tool prints are in English.** `docs/odluke.md` became `docs/decisions.md`, `docs/ogranicenja.md` became `docs/limitations.md`, and `docs/verifikacija-predlozi.md` became `docs/verification-proposals.md`. Earlier sections were translated without changing their content; section titles in references (e.g. "More readable generated code #1") follow the translated titles.
   *Why:* the project is public on GitHub, and English makes it readable to anyone who wants to use it or contribute.
   *Rejected:* bilingual documentation (two copies that drift apart).
   - Samples in `samples/` and the programs' own output (Fortran strings, file names such as `14_zbir`) are not changed: E2E tests and expected diagnostics depend on them.
