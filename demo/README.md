# Demo: projectile motion

[main.f90](main.f90) (~90 lines) computes the flight time, range and maximum height for a given initial speed and angle, then stores the trajectory points in arrays and prints them as a table.

The translation shows:

| Fortran | C++ |
|---|---|
| `do i = 1, n` | `for (i = 1; i <= n; i++)` |
| `sin`, `cos`, `sqrt`, `max` | `std::sin`, `std::cos`, `std::sqrt`, `std::max` |
| `real :: x(max_n)` | `Array<float, 1> x(max_n)` |
| `real function`, `subroutine` with `intent(out)` | functions, output arguments by reference |
| `real, parameter` | `constexpr` |

Input (each value on its own line): initial speed in m/s, angle in degrees (0–90), number of trajectory points (2–20).

| Input | What it shows | Exit code |
|---|---|---|
| `01_45_stepeni.txt` | 20 m/s at 45°, a symmetric trajectory | 0 |
| `02_nizak_ugao.txt` | 30 m/s at 15° | 0 |
| `03_los_ugao.txt` | an angle of 95° | `STOP 1` |

```bash
# without AI
dotnet run --project src/Fortran2Cpp.Cli -- convert demo -o demo/generated

# with AI names (Ollama must be running and the model pulled)
dotnet run --project src/Fortran2Cpp.Cli -- convert demo -o demo/generated-ai --ai-names
```

`demo/generated/` and `demo/generated-ai/` are ignored by git.
