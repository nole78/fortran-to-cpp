# Fortran2Cpp

Alat za prevođenje podržanog skupa Fortran koda u funkcionalno ekvivalentan C++ kod.

Alat prevodi jedan Fortran fajl (program sa internim procedurama) u podskupu Fortrana 90. Generisani kod proverava tako što pokrene originalni Fortran program i njegov prevod na istim ulazima i uporedi izlaze. Na kraju pravi izveštaj: šta je prevedeno, šta je prevedeno uz upozorenje i šta nije podržano.

> Status: u izradi (praksa, 3 nedelje). Plan i podela posla su u [CONTRIBUTING.md](CONTRIBUTING.md).

## Kako radi

```
Fortran izvor → preprocesiranje → ANTLR (CST) → AstBuilder (AST)
             → SemanticAnalyzer (SemanticModel) → C++ emiteri → C++ projekat
             → g++ build → poređenje sa gfortran izlazom → izveštaj
```

1. **Preprocesiranje.** Spajanje linija nastavljenih sa `&`. Dijagnostike pokazuju originalni fajl i liniju.
2. **Parsiranje.** ANTLR gramatika daje CST (parse tree). `AstBuilder` od njega pravi naš AST: čiste, nepromenljive C# record-e nezavisne od gramatike. Ako se gramatika promeni, menja se samo `AstBuilder`.
3. **Semantička analiza.** `SemanticAnalyzer` pravi tabelu simbola, određuje tipove (uključujući implicitne: imena koja počinju sa I–N su `INTEGER`) i razrešava dvosmislenosti, npr. da li je `a(i)` element niza ili poziv funkcije. Rezultat je `SemanticModel`, koji za svaki čvor kaže na koji simbol se odnosi i kog je tipa. Nepodržani konstrukti (`GOTO`, `COMMON`...) dobijaju dijagnostiku, a ne pogrešan kod.
4. **Generisanje koda.** Emiteri prevode AST u C++. `PROGRAM` postaje `main()`, `SUBROUTINE` postaje `void` funkcija sa argumentima po referenci, a `INTENT(IN)` postaje `const T&`. Uz kod se kopira runtime (`f2c/`), pa se projekat build-uje jednim `g++` pozivom.
5. **Verifikacija.** Originalni program se kompajlira sa `gfortran`, a prevod sa `g++` (Debug, da radi provera granica nizova). Oba se pokreću na istim ulazima, uz vremensko ograničenje, i porede se izlaz, izlazni kod i `STOP` poruka.
6. **Izveštaj.** Sve faze upisuju dijagnostike u zajednički `DiagnosticBag`, a iz njega nastaje izveštaj (konzola, JSON, HTML) sa mapiranjem Fortran linija na C++ linije.

### Van obima

Više fajlova (`MODULE`, `USE`, `INCLUDE`, eksterne procedure u drugim fajlovima), pretprocesiranje i novine iz Fortrana 2003 i kasnijih verzija izbačeni su iz plana posle dogovora sa mentorima. Prioritet je čitljiv generisani kod. Obrazloženje je u [docs/odluke.md](docs/odluke.md) („Obim za poslednju nedelju”).

## Arhitektura

Pune strelice prikazuju tok podataka, a isprekidane znače "koristi ugovor".

```mermaid
flowchart LR
    SRC[/"Fortran izvor<br/>.f90 fajl"/]

    subgraph CORE["Fortran2Cpp.Core"]
        PRE["Preprocessing<br/>nastavljene linije"]
        PAR["Parsing<br/>ANTLR CST → AST"]
        SEM["Semantics<br/>simboli, tipovi"]
        CON["Ast + Diagnostics<br/>(ugovor)"]
        GEN["CodeGen<br/>C++ emiter"]
    end

    RT["runtime/f2c<br/>C++ headeri"]
    OUT[/"C++ projekat<br/>.cpp + f2c/"/]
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
| `Fortran2Cpp.Ai` | Opcioni lokalni AI (nedelja 3); alat radi i bez njega | `Core` |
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
| `loop.hpp` | `f2c::tripCount`: broj prolaza `DO` petlje sa `REAL` ili `DOUBLE PRECISION` promenljivom, po formuli gfortrana | `do x = 0.0, 1.0, 0.1` → `for (long x_n = f2c::tripCount<float>(x, 1.0f, 0.1f); x_n > 0; x_n--, x += 0.1f)` |
| `ops.hpp` | `**` | `i ** n` → `ipow(i, n)`, `x ** y` → `rpow(x, y)` |
| `stop.hpp` | `STOP`, sa porukom i izlaznim kodom kao kod gfortrana | `stop 3` → `stop(3);` |

Intrinsici koji se u C++-u ponašaju isto kao u gfortranu prevode se direktno, bez runtime funkcije: `mod(a, b)` → `a % b`, `sqrt(x)` → `std::sqrt(x)`. Runtime funkcija se dodaje samo kad C++ nema isto ponašanje (npr. `ipow`).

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
| `[1]` | `PROGRAM`, `SUBROUTINE`, `FUNCTION`, `CONTAINS`, `CALL`, `RECURSIVE`; `INTEGER`, `REAL`, `DOUBLE PRECISION`, `LOGICAL`, `CHARACTER`, `PARAMETER`, `IMPLICIT NONE` i implicitni tipovi; statički 1D/2D nizovi; `+ - * / **`, relacioni i logički operatori; `IF / ELSE IF / ELSE`, `DO`, `DO WHILE`, `EXIT`, `CYCLE`; `PRINT *`, `WRITE(*,*)`, `READ *` |
| `[3]` | Matematički intrinsici (`MOD`, `ABS`, `SQRT`, `SUM`, `MIN`/`MAX`...) |
| Nepodržano | `GOTO`, `COMMON`, `EQUIVALENCE`, `FORMAT`, pokazivači, izvedeni tipovi. Prijavljuje se kao `Unsupported`. |
| Van obima | Više fajlova (`MODULE`, `USE`, `INCLUDE`, eksterne procedure u drugim fajlovima), pretprocesiranje, fixed-form (Fortran 77), novine iz Fortrana 2003 i kasnijih verzija |

Na šta treba paziti pri prevođenju:

- `REAL` je `float`, a literal `1.0` je single precision (`1.0f`). Double precision je `1.0d0`.
- Broj prolaza `DO` petlje se računa unapred, `max((kraj - start + korak) / korak, 0)`, pa izmena granica u telu ne menja petlju. Promenljiva posle petlje ima vrednost `start + broj_prolaza * korak`, što je `kraj + korak` samo kad korak tačno pogađa kraj (`do i = 1, 10, 4` ostavlja `i = 13`, a prazna petlja ostavlja `i = start`).
- Svi argumenti procedura se prosleđuju po referenci.

Detalji i obrazloženja su u [docs/analiza.md](docs/analiza.md) i [docs/odluke.md](docs/odluke.md), a poznata ograničenja potprograma i funkcija u [docs/ogranicenja.md](docs/ogranicenja.md).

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

U nedelji 3, lokalni model (Ollama, preko `Microsoft.Extensions.AI`) predlaže čitljivija imena promenljivih. Model je opcion: alat radi i bez njega, a AI deo se uključuje posebno. Objašnjenja dijagnostika uz pomoć modela su otvoreno pitanje (`docs/odluke.md`, „Ispis dijagnostika i izveštaja”). AI nikada ne piše kod, samo vraća predloge u JSON-u. Alat ih primenjuje deterministički, kroz tabelu simbola, pa ponovo kompajlira i verifikuje. Ako verifikacija padne, ostaje deterministički izlaz. Zato AI ne može da promeni logiku ni matematiku.

## Zahtevi

- .NET 10 SDK
- `gfortran`, `g++` 11 ili noviji (generisani kod je C++20)
- (opciono, nedelja 3) [Ollama](https://ollama.com) sa lokalnim modelom; podrazumevani je `qwen2.5-coder:7b` (`ollama pull qwen2.5-coder:7b`, oko 4,7 GB), a manji se bira sa `--ai-model qwen2.5-coder:3b`

## Korišćenje

> Komande su planirane i mogu se menjati tokom razvoja.

```bash
dotnet build

# prevođenje fajla ili foldera uzorka u projekat (<ime>.cpp + f2c/), pa provera prevoda; bez -o C++ ide na stdout
# izveštaj provere ide na stderr; --no-verify samo prevodi (bez gfortrana i g++)
dotnet run --project src/Fortran2Cpp.Cli -- convert samples/free-form/14_zbir -o out/14_zbir
dotnet run --project src/Fortran2Cpp.Cli -- convert samples/free-form/14_zbir --no-verify > 14_zbir.cpp
# opcioni predlozi čitljivih imena lokalno preko Ollama, sa fallback-om na deterministička imena
# Ollama mora da bude pokrenuta i izabrani model preuzet
# Prihvaćene promene imena prikazuju se na stderr kao "AI name: staro -> novo"
 dotnet run --project src/Fortran2Cpp.Cli -- convert samples/free-form/14_zbir --no-verify --ai-names
# --ai-timeout: koliko sekundi se čeka model po jedinici (podrazumevano 60); duže za spore mašine
dotnet run --project src/Fortran2Cpp.Cli -- convert samples/free-form/14_zbir --no-verify --ai-names --ai-timeout 180

# verifikacija prevoda: Fortran i C++ na istim ulazima (inputs/ uzorka ili --inputs) + izveštaj
dotnet run --project src/Fortran2Cpp.Cli -- verify samples/free-form/14_zbir out/14_zbir/14_zbir.cpp

# objašnjenje šifre dijagnostike (bez argumenta: spisak svih šifara); ne traži kompajlere
dotnet run --project src/Fortran2Cpp.Cli -- explain F2C3003

# ispis: --style auto (podrazumevano: lep ispis kad je izlaz terminal), pretty ili plain
dotnet run --project src/Fortran2Cpp.Cli -- convert samples/negative/array_section.f90 --style pretty

# build generisanog projekta bez alata: samo g++, -I do foldera u kom je f2c/
g++ -std=c++20 -I out/14_zbir out/14_zbir/14_zbir.cpp -o out/14_zbir/14_zbir
./out/14_zbir/14_zbir < samples/free-form/14_zbir/inputs/01_tipican.txt

# testovi (bez E2E testova kojima trebaju kompajleri)
dotnet test --filter "Category!=E2E"

# svi testovi (trebaju gfortran i g++ na PATH-u)
dotnet test
```

#### Keš AI odgovora

Uz `--ai-names` alat čuva odgovore modela na disku, da isti ulaz ne bi ponovo čekao model. Jedan fajl je jedna jedinica (program ili procedura), a ime fajla je SHA-256 heš modela i prompta, pa izmena izvora ili prompta pravi nov unos. Fajlovi se ne brišu sami.

- Linux: `~/.local/share/fortran2cpp/ai-cache/`
- macOS: `~/Library/Application Support/fortran2cpp/ai-cache/`
- Windows: `%LOCALAPPDATA%\fortran2cpp\ai-cache\`

Stanje keša i brisanje unosa (`*.json` u tom folderu); sledeći `convert --ai-names` ponovo pita model:

```bash
dotnet run --project src/Fortran2Cpp.Cli -- cache info
dotnet run --project src/Fortran2Cpp.Cli -- cache clear
```

### Instalacija kao alat (`fortran2cpp`)

CLI se pakuje kao .NET alat (NuGet paket), pa posle instalacije radi kao komanda `fortran2cpp` iz bilo kog foldera. Paket za svaku verziju je na [GitHub Releases](https://github.com/nole78/fortran-to-cpp/releases) i u GitHub Packages (vidi „Izdanje” ispod). Za instalaciju iz izdanja preuzmi `.nupkg` u neki folder, pa:

```bash
dotnet tool install --global Fortran2Cpp.Cli --add-source <folder sa .nupkg>
```

Paket može da se napravi i lokalno, iz koda. Komande se pokreću iz korena repoa.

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

```bash
fortran2cpp explain F2C3003
```

Na terminalu `convert` i `verify` ispisuju isečak koda sa `^` ispod mesta greške, savet i sažetak, a kad se izlaz preusmeri (skripta, CI, agent) ispis je jedan red po dijagnostici i po ulazu. Stil se zadaje sa `--style auto|pretty|plain`; `NO_COLOR` isključuje boje. Objašnjenja šifara su u [docs/diagnostics/](docs/diagnostics/).

Uklanjanje:

```bash
dotnet tool uninstall --global Fortran2Cpp.Cli
```

#### Claude Code plugin

Repo je i marketplace za Claude Code. Plugin `fortran2cpp` donosi skill koji agentu kaže kada i kako da koristi alat: da pozove `fortran2cpp` umesto da Fortran prevodi ručno, da nepodržane konstrukte prijavi korisniku i da neuspešnu proveru ne predstavi kao uspeh. Sam alat se i dalje instalira kao gore.

```
/plugin install fortran2cpp --marketplace nole78/fortran-to-cpp
```

Na starijim verzijama Claude Code-a isto se radi u dva koraka:

```
/plugin marketplace add nole78/fortran-to-cpp
/plugin install fortran2cpp@fortran-to-cpp
```

Skill je u [plugins/fortran2cpp/skills/fortran2cpp/SKILL.md](plugins/fortran2cpp/skills/fortran2cpp/SKILL.md). Kad se promene komande ili opcije CLI-ja, menja se i skill, a `version` u `plugin.json` prati verziju alata.

#### Verzija

Verzija alata je `<Version>` u `src/Fortran2Cpp.Cli/Fortran2Cpp.Cli.csproj` (sada `1.0.0`). `update` uzima novi paket samo ako je njegova verzija veća od instalirane, pa se pre `dotnet pack` verzija diže:

- `PATCH` (`1.0.0` → `1.0.1`): ispravka greške, komande se ponašaju isto;
- `MINOR` (`1.0.1` → `1.1.0`): nova mogućnost, npr. nova opcija ili novi podržan konstrukt;
- `MAJOR` (`1.x` → `2.0.0`): izmena koja kvari postojeću upotrebu (argumenti, izlazni kodovi).

`1.0.0` je prvo stabilno izdanje: komande, opcije i izlazni kodovi iz ovog README-a se od tada menjaju samo uz `MAJOR`.

Za lokalnu probu verzija može da se zada samo za jedno pakovanje, bez izmene csproj-a:

```bash
dotnet pack src/Fortran2Cpp.Cli -o nupkg -p:Version=0.1.1
```

Ako verzija nije podignuta, `update` ne menja instalirani alat. Tada uradi `uninstall` pa `install`.

#### Izdanje

Izdanje pravi [.github/workflows/release.yml](.github/workflows/release.yml) kad se push-uje tag `v*` (npr. `v1.0.0`): proveri format verzije, instalira `gfortran` i `g++`, pokrene sve testove, napravi paket sa verzijom iz taga i objavi ga kao GitHub Release i u GitHub Packages. Tag sa sufiksom (npr. `v1.1.0-rc.1`) daje prerelease. Ako neki test padne, izdanja nema.

## Struktura repoa

Oznake: `[1]` jedan fajl (nedelje 1 i 2), `[3]` nedelja 3 (intrinsici i AI), `[kasnije]` van plana. Oznaka `[2]` (više fajlova) je ukinuta kad je više fajlova izbačeno iz obima.

```
Fortran2Cpp/
├── src/
│   ├── Fortran2Cpp.Core/
│   │   ├── Grammar/            Fortran.g4                                        [1]
│   │   ├── Preprocessing/      SourceMap, LineJoiner [1], IncludeResolver [kasnije], FixedFormConverter [kasnije]
│   │   ├── Ast/                AstNodes, SourceSpan                              [1]  ugovor
│   │   ├── Diagnostics/        Diagnostic, DiagnosticBag                         [1]  ugovor
│   │   ├── Parsing/            AstBuilder, SyntaxErrorListener                   [1]
│   │   ├── Semantics/          SymbolTable, SemanticAnalyzer, SemanticModel, UnsupportedDetector [1],
│   │   │                       Intrinsics [3], ModuleGraph [kasnije]
│   │   ├── CodeGen/            Generation/ (CodeGenerator, CppWriter, TypeMapper) [1],
│   │   │                       Statements/, Declarations/, Expressions/ (emiteri) [1],
│   │   │                       HeaderGenerator [kasnije]
│   │   └── Transpiler.cs                                                         [1]
│   ├── Fortran2Cpp.Verification/
│   │   ├── Running/            CompilerRunner, ProgramRunner                     [1]
│   │   ├── Comparison/         OutputComparer, ComparisonResult                  [1]
│   │   ├── Report/             izveštaj o verifikaciji                          [1]
│   │   └── Verifying/          Verifier, VerifierOutput                          [1]
│   ├── Fortran2Cpp.Ai/                                                           [3]
│   └── Fortran2Cpp.Cli/        Program.cs                                        [1]
├── runtime/f2c/                runtime, array, strings, io, ops, stop [1]
├── samples/                    free-form/ [1], negative/, multi-file/ [kasnije], fixed-form/ [kasnije]
├── tests/Fortran2Cpp.Tests/    Parsing/, Semantics/, CodeGen/, Verification/, EndToEnd/
└── docs/                       analiza.md, odluke.md, diagnostics/ (objašnjenja šifara)
```

## Tim

Anja i David, uz mentore. Ko šta radi i plan po nedeljama su u [CONTRIBUTING.md](CONTRIBUTING.md).
