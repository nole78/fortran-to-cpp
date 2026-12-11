# Demo: C++ runtime

A small Fortran program ([main.f90](main.f90)) and its hand-written C++ translation ([main.cpp](main.cpp)), written the way CodeGen would generate it with `runtime/f2c`. The script runs both on the same inputs and checks that the outputs and exit codes are the same.

```bash
./run.sh
```

Requires: `gfortran` and `g++` 11 or newer. Binaries go to `build/`, which git ignores.

## What the program shows

| Part of the program | Runtime |
|---|---|
| `read *, n`, `read *, v` (values over two lines, comma as a separator), `read *, name` | `f2c::Read` |
| `real :: v(0:4)`, lower bound 0 | `f2c::Array<float, 1>` with `f2c::Bounds(0, 4)` |
| `real :: m(2, 3)`, `print *, m` prints column by column | `f2c::Array<float, 2>` |
| `call scale(v, n)` modifies the array, `mean(v)` only reads it (`INTENT(IN)`) | `Array&` and `const Array&` |
| `1.0 / 3.0` and `1.0d0 / 3.0d0`: 9 and 17 digits, as in gfortran | `f2c::Print` |
| `2**10`, `2**(-1)` (= 0), `1.5**2`, `2.0**0.5` | `f2c::ipow`, `f2c::rpow` |
| `character(len=5)`: padding with blanks, truncation `'Aleksandra'` → `'Aleks'`, `name == 'Ana'` is true | `f2c::FixedString` |
| `'Fort' // 'ran'` | `f2c::concat` |
| `stop 1` on bad input: `STOP 1` on stderr and exit code 1 | `f2c::stop` |

## Inputs

- `inputs/01_tipican.txt`: a regular input, the program runs to the end (exit code 0).
- `inputs/02_los_n.txt`: `n = 0`, the program stops with `stop 1` (exit code 1).

Spacing in the output differs from gfortran (gfortran aligns columns), so the script compares only tokens, like `OutputComparer`.
