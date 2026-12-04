# Fortran2Cpp

Alat za prevođenje podržanog skupa Fortran koda u funkcionalno ekvivalentan C++ kod.

Alat prevodi ceo projekat (više fajlova, module i `USE`), a ne samo pojedinačne funkcije. Generisani kod proverava tako što pokrene originalni Fortran program i njegov prevod na istim ulazima i uporedi izlaze. Na kraju pravi izveštaj: šta je prevedeno, šta je prevedeno uz upozorenje i šta nije podržano.

> Status: u izradi (praksa, 3 nedelje). Plan i podela posla su u [CONTRIBUTING.md](CONTRIBUTING.md).

## Kako radi

```
Fortran izvor → preprocesiranje → ANTLR (CST) → AstBuilder (AST)
             → SemanticAnalyzer (SemanticModel) → C++ emiteri → C++ projekat
             → g++ build → poređenje sa gfortran izlazom → izveštaj
```

1. **Preprocesiranje.** Spajanje linija nastavljenih sa `&` i umetanje `INCLUDE` fajlova. `SourceMap` pamti odakle je došla svaka linija, pa dijagnostike pokazuju originalni fajl i liniju.
2. **Parsiranje.** ANTLR gramatika daje CST (parse tree). `AstBuilder` od njega pravi naš AST: čiste, nepromenljive C# record-e nezavisne od gramatike. Ako se gramatika promeni, menja se samo `AstBuilder`.
3. **Semantička analiza.** `SemanticAnalyzer` pravi tabelu simbola, određuje tipove (uključujući implicitne: imena koja počinju sa I–N su `INTEGER`) i razrešava dvosmislenosti, npr. da li je `a(i)` element niza ili poziv funkcije. Rezultat je `SemanticModel`, koji za svaki čvor kaže na koji simbol se odnosi i kog je tipa. Nepodržani konstrukti (`GOTO`, `COMMON`...) dobijaju dijagnostiku, a ne pogrešan kod.
4. **Generisanje koda.** Emiteri prevode AST u C++. `PROGRAM` postaje `main()`, `SUBROUTINE` postaje `void` funkcija sa argumentima po referenci, a `INTENT(IN)` postaje `const T&`. Uz kod se generiše `CMakeLists.txt` i kopira runtime.
5. **Verifikacija.** Originalni program se kompajlira sa `gfortran`, a prevod sa `g++` (Debug, da radi provera granica nizova). Oba se pokreću na istim ulazima, uz vremensko ograničenje, i porede se izlaz, izlazni kod i `STOP` poruka.
6. **Izveštaj.** Sve faze upisuju dijagnostike u zajednički `DiagnosticBag`, a iz njega nastaje izveštaj (konzola, JSON, HTML) sa mapiranjem Fortran linija na C++ linije.

### Više fajlova (`MODULE`, `USE`, `INCLUDE`)

- Svi fajlovi u folderu se parsiraju posebno. Prvi prolaz prikuplja šta svaki modul izvozi.
- `ModuleGraph` gradi graf `USE` zavisnosti i topološki određuje redosled obrade. Ciklus je greška sa jasnom porukom.
- `USE A` uvozi simbole modula A, `USE A, ONLY: x` samo `x`, a `USE A, y => x` ih preimenuje. Poštuju se `PUBLIC` i `PRIVATE`.
- Svaki `MODULE A` daje `A.hpp` (`namespace A`, deklaracije) i `A.cpp` (definicije), a `USE A` postaje `#include "A.hpp"`. Eksterne procedure dobijaju zajednički `externals.hpp` sa prototipovima.
- Verifikacija kompajlira i originalni Fortran istim topološkim redosledom, jer gfortran mora prvo da napravi `.mod` fajl modula.

## Arhitektura

Pune strelice prikazuju tok podataka, a isprekidane znače "koristi ugovor".

```mermaid
flowchart LR
    SRC[/"Fortran izvor<br/>.f90 fajlovi"/]

    subgraph CORE["Fortran2Cpp.Core"]
        PRE["Preprocessing<br/>INCLUDE, SourceMap"]
        PAR["Parsing<br/>ANTLR CST → AST"]
        SEM["Semantics<br/>simboli, tipovi, moduli"]
        CON["Ast + Diagnostics<br/>(ugovor)"]
        GEN["CodeGen<br/>C++ emiter, CMake"]
    end

    RT["runtime/f2c<br/>C++ headeri"]
    OUT[/"C++ projekat<br/>.hpp / .cpp + CMake"/]
    VER["Fortran2Cpp.Verification<br/>gfortran vs g++, izveštaj"]
    AI["Fortran2Cpp.Ai<br/>lokalni model (Ollama)"]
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

| Boja | Sloj |
|---|---|
| Ljubičasta | Front-end: razumevanje Fortrana |
| Zelena | Back-end: pravljenje i provera C++-a |
| Narandžasta | Zajedničko: ugovor, CLI, AI |

### Projekti i zavisnosti

| Projekat | Uloga | Zavisi od |
|---|---|---|
| `Fortran2Cpp.Core` | Cela logika prevođenja: preprocesiranje, parsiranje, semantika, generisanje koda | ništa |
| `Fortran2Cpp.Verification` | Pokretanje kompajlera, poređenje izlaza, izveštaj | `Core` |
| `Fortran2Cpp.Ai` | Opcioni lokalni AI (nedelja 3) | `Core` |
| `Fortran2Cpp.Cli` | Konzolna aplikacija, spaja sve delove | sve |

Unutar `Core`, `CodeGen` koristi samo `Ast`, `Diagnostics` i `SemanticModel`, a nikada `Parsing` ili ANTLR tipove.

### Ugovor

`Ast/`, `Diagnostics/` i `Semantics/SemanticModel.cs` čine ugovor između front-end-a i back-end-a:

- **AST:** nepromenljivi record-i, svaki sa `SourceSpan` (fajl, linija, kolona).
- **SemanticModel:** čvor → simbol (promenljiva, procedura, modul) i tip (`Integer`, `Real`, `Double`, `Logical`, `Character(len)`, dimenzije, `Intent`).
- **Diagnostic:** `Severity` (`Info`, `Warning`, `Unsupported`, `Error`), šifra, poruka i `SourceSpan`.

```csharp
public abstract record Node(SourceSpan Span);
public abstract record Expr(SourceSpan Span) : Node(Span);
public abstract record Stmt(SourceSpan Span) : Node(Span);

public sealed record BinaryExpr(BinaryOp Op, Expr Left, Expr Right, SourceSpan Span) : Expr(Span);
public sealed record NameOrCall(string Name, ImmutableArray<Expr> Args, SourceSpan Span) : Expr(Span); // niz ili poziv, razrešava SemanticAnalyzer
public sealed record Assignment(Expr Target, Expr Value, SourceSpan Span) : Stmt(Span);
public sealed record DoLoop(string Var, Expr Start, Expr End, Expr? Step,
                            ImmutableArray<Stmt> Body, SourceSpan Span) : Stmt(Span);
```

### Runtime

`runtime/f2c/` je mala C++20 biblioteka (samo headeri, bez zavisnosti) koja se kopira uz svaki generisani projekat. Generisani kod uključuje samo `f2c/runtime.hpp`. Pokriva ono što Fortran ima, a C++ nema direktno:

| Header | Sadrži | Fortran → C++ |
|---|---|---|
| `array.hpp` | `f2c::Array<T, Rank>`: indeksi od 1 ili od zadate donje granice, column-major raspored, provera granica u debug build-u | `real :: m(2, 3)` → `Array<float, 2> m(2, 3);`<br>`real :: z(0:9)` → `Array<float, 1> z({Bounds(0, 9)});` |
| `strings.hpp` | `f2c::FixedString` za `CHARACTER(len=n)`: dopunjava razmacima, odseca višak, poredi bez razmaka na kraju | `character(len=5) :: s` → `FixedString s(5);`<br>`s // t` → `concat(s, t)` |
| `io.hpp` | `PRINT *`, `WRITE(*,*)` i `READ *`, sa formatom brojeva kao kod gfortrana i `T`/`F` za logičke vrednosti | `print *, x, 'a'` → `Print() << x << "a";`<br>`read *, n` → `Read() >> n;` |
| `ops.hpp` | `**` | `i ** n` → `ipow(i, n)`, `x ** y` → `rpow(x, y)` |
| `stop.hpp` | `STOP`, sa porukom i izlaznim kodom kao kod gfortrana | `stop 3` → `stop(3);` |
| `intrinsics.hpp` | `MOD`, `ABS`, `SQRT`, `SUM`... | nedelja 3 |

Obrazloženja (zašto C++20, zašto `std::vector`, zašto `Print()` objekat...) su u [docs/odluke.md](docs/odluke.md).

Primer prevoda:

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
	Array<float, 1> a(5);              // indeksi 1..5
	for (i = 1; i <= 5; ++i) {
		a(i) = static_cast<float>(ipow(i, 2));
	}
	Print() << a(3);                   // 9.00000000, kao gfortran
}
```

## Podržani skup

| Faza | Konstrukti |
|---|---|
| `[1]` | `PROGRAM`, `SUBROUTINE`, `FUNCTION`, `CONTAINS`, `CALL`; `INTEGER`, `REAL`, `DOUBLE PRECISION`, `LOGICAL`, `CHARACTER`, `PARAMETER`, `IMPLICIT NONE` i implicitni tipovi; statički 1D/2D nizovi; `+ - * / **`, relacioni i logički operatori; `IF / ELSE IF / ELSE`, `DO`, `DO WHILE`, `EXIT`, `CYCLE`; `PRINT *`, `WRITE(*,*)`, `READ *` |
| `[2]` | Više fajlova, `MODULE`, `USE` (`ONLY`, preimenovanje), `PUBLIC`/`PRIVATE`, `INCLUDE`, eksterne procedure |
| `[3]` | Matematički intrinsici (`MOD`, `ABS`, `SQRT`, `SUM`, `MIN`/`MAX`...) |
| Nepodržano | `GOTO`, `COMMON`, `EQUIVALENCE`, `FORMAT`, pokazivači, izvedeni tipovi, fixed-form `[kasnije]`. Prijavljuje se kao `Unsupported`. |

Na šta treba paziti pri prevođenju:

- `REAL` je `float`, a literal `1.0` je single precision (`1.0f`). Double precision je `1.0d0`.
- Broj prolaza `DO` petlje se računa unapred, `max((kraj - start + korak) / korak, 0)`, pa izmena granica u telu ne menja petlju. Promenljiva posle petlje ima vrednost `start + broj_prolaza * korak`, što je `kraj + korak` samo kad korak tačno pogađa kraj (`do i = 1, 10, 4` ostavlja `i = 13`, a prazna petlja ostavlja `i = start`).
- Svi argumenti procedura se prosleđuju po referenci.

Detalji i obrazloženja su u [docs/analiza.md](docs/analiza.md) i [docs/odluke.md](docs/odluke.md).

## Verifikacija i testiranje

Glavni metod je diferencijalno testiranje: originalni program i prevod se pokreću na istim ulazima i porede im se izlazi. Očekivani izlazi se ne čuvaju u repou, nego ih gfortran pravi pri svakom pokretanju.

Uzorak bez ulaza je jedan `.f90` fajl, a uzorak koji koristi `READ` je folder:

```
samples/free-form/
  01_hello.f90               # bez ulaza
  14_zbir/
    main.f90
    inputs/                  # svaki .txt je jedan stdin
      01_tipican.txt
      02_los_unos.txt
```

- Uzorak bez `inputs/` pokreće se jednom, sa praznim stdin-om, a uzorak sa `inputs/` po jednom za svaki `inputs/*.txt`.
- Verifikacija pokriva samo isprobane ulaze.
- Porede se tri stvari:
  - stdout, token po token. Razmaci i prelomi linija se ignorišu, a prijavljuje se prva razlika;
  - izlazni kod programa. Kod različit od 0 nije greška sam po sebi, bitno je da je isti;
  - `STOP` poruka na stderr. Ostale linije sa stderr se ne porede.
- Tokeni se za sada porede kao tekst. Poređenje realnih brojeva sa tolerancijom (npr. 1e-5 za `REAL`, 1e-12 za `DOUBLE PRECISION`) je planirano, ali još nije urađeno.
- Ulazi se biraju ovako:
  - klase ekvivalencije (tipični ulazi);
  - granične vrednosti (0, 1, prazan niz, petlja sa nula iteracija, negativan korak);
  - pokrivenost grana (svaki `IF` u obe grane, proverava se sa `gfortran --coverage` + `gcov`);
  - nasumični ulazi sa fiksnim seed-om.
- `samples/negative/` (od nedelje 2) proverava da alat za nepodržan kod prijavi tačnu dijagnostiku, a ne da pukne.
- Unit i snapshot testovi (xUnit + Verify) čuvaju odobreni AST i generisani C++ za svaki uzorak.
- Mogući jači pristupi (verifikacija po funkcijama, fuzzing, sanitizeri, mutaciono testiranje) i predlog redosleda su u [docs/verifikacija-predlozi.md](docs/verifikacija-predlozi.md).

## Opcioni AI

U nedelji 3, lokalni model (Ollama, preko `Microsoft.Extensions.AI`) predlaže čitljivija imena promenljivih, komentare i objašnjenja nepodržanih delova. AI nikada ne piše kod, samo vraća predloge u JSON-u. Alat ih primenjuje deterministički, kroz tabelu simbola, pa ponovo kompajlira i verifikuje. Ako verifikacija padne, ostaje deterministički izlaz. Zato AI ne može da promeni logiku ni matematiku.

## Zahtevi

- .NET 10 SDK
- `gfortran`, `g++` 11 ili noviji (generisani kod je C++20), `cmake`
- (opciono, nedelja 3) [Ollama](https://ollama.com) sa lokalnim modelom

## Korišćenje

> Komande su planirane i mogu se menjati tokom razvoja.

```bash
dotnet build

# prevođenje fajla ili foldera uzorka u projekat (<ime>.cpp + f2c/); bez -o C++ ide na stdout
dotnet run --project src/Fortran2Cpp.Cli -- convert samples/free-form/14_zbir -o out/14_zbir

# verifikacija prevoda: Fortran i C++ na istim ulazima (inputs/ uzorka ili --inputs) + izveštaj
dotnet run --project src/Fortran2Cpp.Cli -- verify samples/free-form/14_zbir out/14_zbir/14_zbir.cpp

# testovi (bez E2E testova kojima trebaju kompajleri)
dotnet test --filter "Category!=E2E"

# svi testovi (trebaju gfortran i g++ na PATH-u)
dotnet test
```

### Instalacija kao alat (`fortran2cpp`)

CLI se pakuje kao .NET alat, pa posle instalacije radi kao komanda `fortran2cpp` iz bilo kog foldera. Paket se pravi lokalno i ne objavljuje se nigde. Komande se pokreću iz korena repoa.

Pakovanje u `nupkg/`:

```bash
dotnet pack src/Fortran2Cpp.Cli -o nupkg
```

Instalacija iz tog foldera:

```bash
dotnet tool install --global Fortran2Cpp.Cli --add-source nupkg
```

Posle izmena u kodu podigni verziju (vidi „Verzija” ispod), ponovo `dotnet pack`, pa ažuriranje:

```bash
dotnet tool update --global Fortran2Cpp.Cli --add-source nupkg
```

Korišćenje:

```bash
fortran2cpp convert samples/free-form/14_zbir -o out/14_zbir
```

```bash
fortran2cpp verify samples/free-form/14_zbir out/14_zbir/14_zbir.cpp
```

Uklanjanje:

```bash
dotnet tool uninstall --global Fortran2Cpp.Cli
```

#### Verzija

Verzija alata je `<Version>` u `src/Fortran2Cpp.Cli/Fortran2Cpp.Cli.csproj` (sada `0.1.0`). `update` uzima novi paket samo ako je njegova verzija veća od instalirane, pa se pre `dotnet pack` verzija diže:

- `PATCH` (`0.1.0` → `0.1.1`): ispravka greške, komande se ponašaju isto;
- `MINOR` (`0.1.1` → `0.2.0`): nova mogućnost, npr. nova opcija ili novi podržan konstrukt;
- `MAJOR` (`0.x` → `1.0.0`): izmena koja kvari postojeću upotrebu (argumenti, izlazni kodovi). Dok je alat u razvoju, ostaje `0.x`.

Za lokalnu probu verzija može da se zada samo za jedno pakovanje, bez izmene csproj-a:

```bash
dotnet pack src/Fortran2Cpp.Cli -o nupkg -p:Version=0.1.1
```

Ako verzija nije podignuta, `update` ne menja instalirani alat. Tada uradi `uninstall` pa `install`.

## Struktura repoa

Oznake: `[1]` nedelja 1 (jedan fajl), `[2]` nedelja 2 (više fajlova), `[3]` nedelja 3 (intrinsici i AI), `[kasnije]` van plana.

```
Fortran2Cpp/
├── src/
│   ├── Fortran2Cpp.Core/
│   │   ├── Grammar/            Fortran.g4                                        [1]
│   │   ├── Preprocessing/      SourceMap, LineJoiner [1], IncludeResolver [2], FixedFormConverter [kasnije]
│   │   ├── Ast/                AstNodes, SourceSpan                              [1]  ugovor
│   │   ├── Diagnostics/        Diagnostic, DiagnosticBag                         [1]  ugovor
│   │   ├── Parsing/            AstBuilder, SyntaxErrorListener                   [1]
│   │   ├── Semantics/          SymbolTable, SemanticAnalyzer, SemanticModel, UnsupportedDetector [1],
│   │   │                       ModuleGraph [2], Intrinsics [3]
│   │   ├── CodeGen/            CppWriter, TypeMapper, Expr/Stmt/DeclEmitter, CMakeGenerator [1],
│   │   │                       HeaderGenerator [2]
│   │   └── Transpiler.cs                                                         [1]
│   ├── Fortran2Cpp.Verification/
│   │   ├── Running/            CompilerRunner, ProgramRunner                     [1]
│   │   ├── Comparison/         OutputComparer, ComparisonResult                  [1]
│   │   ├── Report/             izveštaj o verifikaciji                          [1]
│   │   └── Verifying/          Verifier, VerifierOutput                          [1]
│   ├── Fortran2Cpp.Ai/                                                           [3]
│   └── Fortran2Cpp.Cli/        Program.cs                                        [1]
├── runtime/f2c/                runtime, array, strings, io, ops, stop [1], intrinsics [3]
├── samples/                    free-form/ [1], negative/, multi-file/ [2], fixed-form/ [kasnije]
├── tests/Fortran2Cpp.Tests/    Parsing/, Semantics/, CodeGen/, Verification/, EndToEnd/
└── docs/                       analiza.md, odluke.md
```

## Tim

Anja i David, uz mentore. Ko šta radi i plan po nedeljama su u [CONTRIBUTING.md](CONTRIBUTING.md).
