# Known limitations of subroutines and functions

What still does not work after issue #17, and where to start when adding it. The behavior was checked on 2026-12-08 with small programs. The reasoning behind the decisions is in [decisions.md](decisions.md), "Subroutines and functions in CodeGen".

Paths are relative to `src/Fortran2Cpp.Core/`.

## Incorrect tool behavior

These cases are wrong behavior, not just missing support, so they take priority.

### Fortran names that are taken in C++

```fortran
integer :: new
new = 1
```

- **Resolved:** `CppNameMap` gives `new_` to variables and parameters (#75) and to procedures (#77, `subroutine delete` → `delete_`). The decisions are in [decisions.md](decisions.md), "Names from `CppNameMap` in CodeGen" and "Procedure names in `CppNameMap`".

### Procedures and variables named after the C library or the runtime

```fortran
double precision function sqrt(a)   ! internal function
    double precision, intent(in) :: a
```

- **Now:** the tool reports success (exit code 0), and the outcome depends on the name and the signature (checked 2026-12-09):
  - a C library name (`sqrt`, `abs`...): the C++ does not compile when the signature matches the C function (`call of overloaded 'sqrt(double)' is ambiguous`), because `<cmath>` and `<cstdlib>` also declare the global `::sqrt` and `::abs`. A variable with such a name is fine;
  - runtime names (`ipow`, `rpow`, `concat`, `compare`) are resolved: `CppNameMap` changes them to `ipow_`... for both variables (#75) and procedures (#77).
- `stop` does not belong here: the parser does not accept it as a name (F2C1001).
- **Improvement:** add the C library names that `<cmath>` and `<cstdlib>` declare globally to `ReservedNames` in `Semantics/CppNameMap.cs`.

## `CONTAINS` in a subroutine or function

- **Now:** F2C3001. The host of an internal procedure can only be a `PROGRAM` (contract #12).
- Fortran does not allow nesting inside an internal procedure either. Only an external procedure as a host is missing.
- **Improvement:**
  - the parser and the AST are ready (`Contains` is filled in);
  - analyzer: remove the report in `SemanticAnalyzer.Declarations.cs` and look up names in a host that is a procedure;
  - `CodeGen/Generation/HostVariableAnalyzer.cs`: currently accepts only the program as a host; the host's dummy arguments would also be host variables;
  - `CodeGen/Generation/CodeGenerator.cs`: `Check` throws an exception for this case, and prototypes are collected only from the program and external procedures. Two internal procedures with the same name in different hosts need different C++ names.

## Arguments

| Fortran | Now | What is needed |
|---|---|---|
| `call s(a(2))` (array starting at an element) | F2C3002 | the analyzer must allow an element for a dummy array; CodeGen must build an `ArrayView` from that element |
| `call s(a(2:3))` (section) | F2C3002 and F2C3003 | support for sections; a section with a stride needs a copy or a strided view |
| `b(:)`, `b(*)` as a dummy | F2C3003 | the analyzer must accept an unknown upper bound. `b(:)` also needs an explicit interface and passing the argument's shape |
| `call s(a=1)` (keyword argument) | F2C1001 | grammar, AST (contract) and argument reordering |
| `optional` | F2C3001 | AST and model (contract), `present()`, the parameter as a pointer or `std::optional` |
| procedure as an argument (`external`) | F2C3001 | a model for procedure types, CodeGen through a function pointer or a template |

The analyzer does not check whether an argument for `INTENT(OUT)` and `INTENT(INOUT)` may be modified. CodeGen catches this now (F2C4002), but the natural place for the check is the analyzer (F2C2xxx).

When a dummy array is unsupported (`b(:)`, `b(*)`), the call also gets a confusing report, "Expected an array, but got an array element", even though the argument is a whole array.

## Return values and attributes

| Fortran | Now | What is needed |
|---|---|---|
| function that returns an array | F2C4002 | return type `Array<T, Rank>` and whole-array assignment |
| `character` result without a numeric length | F2C4002 | the result length from an expression, computed on entry to the function |
| `character` length known only at run time (`len=m`, `m` is an argument) | F2C3002 | the length as an expression in the model (contract change), a `FixedString` with that length |
| intrinsic in a constant (`parameter :: t = trim(x)`) | F2C2007 | `TryEvalConstant` must evaluate intrinsics; `trim` and the other string functions must exist first |
| `SAVE` attribute or statement | F2C3001 | `VariableSymbol.IsSaved` currently applies only to a local variable with an initializer; it should also cover `SAVE` (contract change). CodeGen already writes `static` when `IsSaved` is set |
| internal and external procedure with the same name | F2C4002 | different C++ names |
