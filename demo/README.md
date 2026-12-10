# Demo: obrada merenja sa senzora

[main.f90](main.f90) je jedan veći program (~300 linija) iz podržanog podskupa: interne funkcije i potprogrami, rekurzija, `DO`, `DO WHILE`, `EXIT`, `CYCLE`, nizovi kao argumenti, `LOGICAL`, `CHARACTER`, intrinsici, `**` i `STOP` sa kodom.

| Ulaz | Šta pokazuje | Izlazni kod |
|---|---|---|
| `01_tipican.txt` | statistika, histogram, upozorenja iznad praga | 0 |
| `02_bez_upozorenja.txt` | sve vrednosti iste: std. dev. 0, jedna korpa histograma | 0 |
| `03_los_n.txt` | neispravan broj merenja | `STOP 1` |
| `04_rasuto.txt` | negativne vrednosti, velika rasutost | `STOP 2` |

```bash
# bez AI-ja
dotnet run --project src/Fortran2Cpp.Cli -- convert demo -o demo/generated

# sa AI imenima (Ollama mora da radi i model da je preuzet)
dotnet run --project src/Fortran2Cpp.Cli -- convert demo -o demo/generated-ai --ai-names
```

`demo/generated/` i `demo/generated-ai/` git ignoriše.
