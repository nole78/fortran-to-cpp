# Translation verification: possible approaches and a proposal

Status: **proposal**, not a decision. Whatever is adopted from this goes into [decisions.md](decisions.md).

## Starting point

The current verification (README, "Verification and testing") is differential testing of the whole program. Fortran and C++ run on the same inputs, and stdout, the exit code and the `STOP` message are compared.

Limitations:

- It only shows that the programs do not differ **for the inputs that were tried**, not that they are equivalent.
- Someone has to come up with the inputs and maintain them. The larger the project, the less likely they are to cover every branch.
- Console output is compared, so a difference that is never printed (e.g. a wrong intermediate value that is later overwritten) goes unnoticed.
- Real numbers are compared as text, and printing rounds them, so the tolerance is coarse.

The question is how to get a stronger guarantee without writing more tests by hand.

## Approaches considered

### 1. Comparing assembly or GCC intermediate code (GIMPLE)

Idea: gfortran and g++ share the same GCC backend, so the same program should produce similar assembly.

**Verdict: not worth it.**

- Fortran and C++ generate different code even when they do the same thing: Fortran passes arguments by reference, arrays have descriptors and column-major layout, and `PRINT` becomes a call to `_gfortran_st_write`. On the C++ side there are `f2c::` calls and a different memory layout.
- The logic works in one direction only. Identical assembly proves equivalence, but it almost never happens. Different assembly means nothing.
- A GIMPLE dump (`-fdump-tree-optimized`) reduces the noise, but does not solve the problem.

### 2. Comparing trees (Fortran AST versus Clang AST)

Idea: the generated C++ is parsed with Clang and its structure is compared with the `SemanticModel`: number of loops, variables, types.

**Verdict: a useful sanity check, but it does not verify semantics.**

- The comparison has to use the same Fortran → C++ mapping rules as CodeGen. If a rule is wrong (e.g. the semantics of a `DO` loop with a negative step), the bug is in both CodeGen and the check, so it stays hidden.
- It can catch gross errors (a lost statement, a wrong variable type), but snapshot tests already catch those.

### 3. Function-level differential testing with an automatically generated harness

Idea: instead of the whole program, individual functions and subroutines are compared, on many machine-generated inputs.

- From the `SemanticModel` the translator knows the signature of every function (types, `intent`, array dimensions), so it **builds the harness itself**. Nobody writes it by hand.
- The Fortran function is exposed through `bind(C)` (ISO_C_BINDING), and the C++ version is linked into the same binary.
- The harness calls both with the same arguments and compares the return value and the `intent(out)`/`intent(inout)` arguments **in binary form**, not through printed output.
- Inputs:
  - random, with a fixed seed (property-based);
  - boundary values per type: 0, -1, `huge`, `tiny`, NaN, ±Inf, an empty array, a lower bound other than 1;
  - coverage-guided fuzzing: libFuzzer (`-fsanitize=fuzzer`) looks for inputs that open new branches by itself, so it also finds cases a person would not think of.

**Verdict: the biggest gain for the effort.** It solves both the problem of coming up with inputs and the problem of coarse comparison through printed output. It depends on support for subroutines and functions (a TODO in the plan).

### 4. Sanitizers as an additional oracle

- C++ side: `-fsanitize=address,undefined`.
- Fortran side: `-fcheck=all`.

They catch errors that do not show in the output: an out-of-bounds array access that happens not to change the result, signed overflow (UB in C++, not necessarily in Fortran), reading uninitialized memory.

**Verdict: almost free**, since these are just extra compile options in the existing verification.

### 5. Symbolic execution / bounded model checking

Idea: the same harness as in approach 3, but instead of random inputs the tool **proves** `f_fortran(x) == f_cpp(x)` for all inputs, up to some bound (loop length, array size).

- KLEE works on LLVM IR. The Fortran side needs `flang` (LLVM Fortran), because gfortran does not produce LLVM IR.
- CBMC works on C/C++, but not on Fortran.
- It works well for small numeric functions, but for larger ones the number of paths explodes.

**Verdict: a serious but expensive experiment.** It makes sense on a few selected functions, not as a general solution.

### 6. Mutation testing of the verification itself

Idea: measure how much the verification is worth. Errors are deliberately injected into the generated C++ (`<` to `<=`, `+1` to `-1`, two swapped arguments, a deleted statement), and we check whether verification catches them.

- The result is a number, e.g. "verification catches 87% of the injected errors".
- Surviving mutants show where inputs or checks are missing.
- Mutants go into fixtures in `tests/`, not into `samples/`.

**Verdict: it answers the question "how much can I trust the verification"** and gives a concrete number for the report.

### 7. Locating the first difference (trace)

Idea: when verification finds a difference, report **where** the programs diverged, not just that they did.

- The translator emits a Fortran → C++ line map (or `#line` directives in the generated code).
- A gdb script stops both programs at the matching lines, compares local variables and reports the first point of divergence.

**Verdict: a diagnostic tool, not a verification tool.** Useful once projects grow.

## Tolerance for real numbers

When values are compared, rather than printed output:

- **ULP distance** (the number of representable values between two numbers) is a better measure than a fixed epsilon, because it does not depend on the magnitude of the number. It is combined with an absolute threshold around zero, where ULP loses meaning.
- NaN is handled separately: NaN on both sides is a match.
- Some differences do not come from the translation but from the compiler: FMA contraction, summation order. For verification both sides are compiled with `-O0 -ffp-contract=off`, so a difference becomes a signal of a translation error rather than noise.
- The user is shown levels:
  - exact match;
  - within tolerance, with the largest ULP difference and where it occurred;
  - out of tolerance.

## Proposal for Fortran2Cpp

Ordered by benefit relative to cost:

| # | What | When | Cost |
|---|-----|-----|--------|
| 1 | Sanitizers (`-fsanitize=address,undefined`, `-fcheck=all`) in the existing verification | now | small |
| 2 | Comparing real numbers with a tolerance (already planned), with `-O0 -ffp-contract=off` | now | small |
| 3 | Mutation testing of the verification, a few hand-made mutants as fixtures | after 1 and 2 | medium |
| 4 | An auto-generated harness per function + random inputs and boundary values, with binary comparison and ULP tolerance | once subroutines and functions are supported | medium |
| 5 | libFuzzer over the harness from step 4 | after 4 | small, once 4 exists |
| 6 | Symbolic execution (KLEE + flang) on a few functions | if time allows | large |

Not recommended: comparing assembly/GIMPLE, and comparing the Clang AST, as verification methods.

Why in this order:

- Steps 1 and 2 strengthen the existing flow without new infrastructure.
- Step 3 measures how good the verification is before and after the next steps, so progress shows up as a number.
- Steps 4 and 5 remove the need to come up with inputs by hand, which is the main problem of the current approach on larger projects.
- Step 6 is the only one that gives a proof rather than a sample, but it is expensive and limited to small functions.
