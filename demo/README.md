# Demo: kosi hitac

[main.f90](main.f90) (~90 linija) računa vreme leta, domet i maksimalnu visinu za zadatu početnu brzinu i ugao, pa upisuje tačke putanje u nizove i ispisuje ih kao tabelu.

U prevodu se vidi:

| Fortran | C++ |
|---|---|
| `do i = 1, n` | `for (i = 1; i <= n; i++)` |
| `sin`, `cos`, `sqrt`, `max` | `std::sin`, `std::cos`, `std::sqrt`, `std::max` |
| `real :: x(max_n)` | `Array<float, 1> x(max_n)` |
| `real function`, `subroutine` sa `intent(out)` | funkcije, izlazni argumenti preko reference |
| `real, parameter` | `constexpr` |

Ulaz (svaka vrednost u svom redu): početna brzina u m/s, ugao u stepenima (0–90), broj tačaka putanje (2–20).

| Ulaz | Šta pokazuje | Izlazni kod |
|---|---|---|
| `01_45_stepeni.txt` | 20 m/s pod 45°, simetrična putanja | 0 |
| `02_nizak_ugao.txt` | 30 m/s pod 15° | 0 |
| `03_los_ugao.txt` | ugao 95° | `STOP 1` |

```bash
# bez AI-ja
dotnet run --project src/Fortran2Cpp.Cli -- convert demo -o demo/generated

# sa AI imenima (Ollama mora da radi i model da je preuzet)
dotnet run --project src/Fortran2Cpp.Cli -- convert demo -o demo/generated-ai --ai-names
```

`demo/generated/` i `demo/generated-ai/` git ignoriše.
