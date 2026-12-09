# Doprinos projektu

Ovaj dokument opisuje ko šta radi, plan po nedeljama i pravila rada. Kako alat funkcioniše i kako izgleda arhitektura opisano je u [README.md](README.md).

## Tim i podela odgovornosti

| Ko | Uloga | Delovi koda |
|---|---|---|
| **Anja** | Front-end: razumevanje Fortrana | `Grammar/`, `Preprocessing/`, `Parsing/`, `Semantics/` |
| **David** | Back-end: pravljenje i provera C++-a | `CodeGen/`, `runtime/`, `Fortran2Cpp.Verification/` (sa izveštajem) |
| **Zajedno** | Ugovor i povezivanje | `Ast/`, `Diagnostics/`, `Semantics/SemanticModel.cs`, `Transpiler.cs`, `Fortran2Cpp.Cli/`, `Fortran2Cpp.Ai/`, `samples/`, `docs/` |

Na dijagramu arhitekture u README-u: ljubičasto je Anjin deo, zeleno Davidov, a narandžasto zajednički.

Vlasnik nekog dela je onaj ko ga razvija i ko ima poslednju reč o njemu. Drugi može da menja taj kod, ali kroz PR koji vlasnik pregleda.

## Ugovor (Anja ↔ David)

Ugovor čine `Ast/`, `Diagnostics/` i `Semantics/SemanticModel.cs`. To je jedina tačka gde se delovi dodiruju:

- Anja ga popunjava (`AstBuilder` pravi AST, `SemanticAnalyzer` pravi `SemanticModel`).
- David ga čita (emiteri prave C++ iz AST-a i `SemanticModel`-a).
- Dogovara se zajedno u prva dva dana nedelje 1.
- Posle toga se menja samo kroz PR koji oboje pregledate.
- David u testovima ručno pravi AST i `SemanticModel`, pa ne čeka parser.

## Plan po nedeljama

Oznake fajlova (`[1]`, `[3]`, `[kasnije]`) u README-u odgovaraju fazama. Kad se deo posla pomeri, važi raspored odavde.

> **2026-12-04:** posle prezentacije mentorima obim je smanjen na jedan fajl u podskupu Fortrana 90. Više fajlova, pretprocesiranje i novine iz Fortrana 2003+ su izbačeni, a prioritet je čitljiv generisani kod. Detalji su u [docs/odluke.md](docs/odluke.md) („Obim za poslednju nedelju” i „Čitljiviji generisani kod”).

### Nedelja 1: jedan fajl (faza 1)

Cilj: spremni ugovor, front-end za jedan fajl, runtime i osnova verifikacije. CodeGen i `convert` su prešli u nedelju 2.

| Ko | Zadaci |
|---|---|
| Zajedno (dani 1–2) | Inicijalizacija solution-a, CI, devcontainer. Ugovor: `AstNodes`, `SourceSpan`, `Diagnostic`, `DiagnosticBag`, `SemanticModel`. Korpus od 8–10 malih programa sa ulazima. `docs/analiza.md` sa podržanim skupom. |
| Anja | Integracija ANTLR-a i provera gramatike na korpusu (velika/mala slova, `&`). `SyntaxErrorListener`. `AstBuilder` za konstrukte faze 1. `SemanticAnalyzer` za jedan fajl: deklaracije, implicitni tipovi, niz ili poziv, `INTENT`. `UnsupportedDetector`. Snapshot testovi AST-a. |
| David | Runtime: `array.hpp`, `io.hpp`, `ops.hpp`, `strings.hpp`, `stop.hpp`. `CompilerRunner`, `ProgramRunner`, `OutputComparer`. |

### Nedelja 2: CodeGen i CLI za jedan fajl (kraj faze 1)

Cilj: korpus `samples/free-form/` prolazi end-to-end (Fortran → C++ → g++ → poređenje sa gfortranom), a alat se pokreće iz terminala nad jednim fajlom.

| Ko | Zadaci |
|---|---|
| Anja | Učitavanje svih fajlova projekta. `IncludeResolver` uz `SourceMap`. Parsiranje `MODULE`, `USE`, `ONLY`, preimenovanja, `PUBLIC`/`PRIVATE`. Globalna tabela simbola. `ModuleGraph`: topološki redosled i detekcija ciklusa. |
| David (CodeGen) | `Verifier` i izveštaj u konzoli. `CppWriter`, `TypeMapper`, `ExprEmitter`, `StmtEmitter`, `DeclEmitter`, `CMakeGenerator`. Snapshot testovi generisanog C++-a. |
| David (CLI, posle CodeGen-a) | Komande `convert` i `verify` za jedan fajl: opcije, ispis dijagnostika, izlazni kodovi. |
| Zajedno | Dogovor o ugovoru za `MODULE` i `USE`. `Transpiler.cs` i `Cli` komanda `convert`. |
| Zajedno | Korpus `samples/multi-file/`: 3–4 projekta sa modulima i jedan sa namernim ciklusom. Komanda `verify`. |

Zadaci za više fajlova (Anjin red, dogovor o ugovoru za `MODULE` i `USE`, korpus `samples/multi-file/`) su izbačeni iz obima 2026-12-04.

### Nedelja 3: završetak podskupa, čitljiv kod, AI

Redosled je po prioritetu. Sledeći korak počinje kad je prethodni gotov.

| Korak | Ko | Zadaci |
|---|---|---|
| 1 | Anja | Popravke u front-end-u. Preostali delovi podskupa Fortrana 90 u parseru i analizatoru, uključujući intrinsike (`Intrinsics.cs`: potpisi, tipovi rezultata). |
| 1 | David | Preostale naredbe u CodeGen-u. Intrinsici koji se ponašaju isto kao u C++-u prevode se direktno (`mod` → `%`). |
| 2 | David | Čitljiviji CodeGen: promenljive programa lokalne u `main()`, host promenljive kao reference za interne procedure, `DO` petlje bez `_step`/`_stop` kad nisu potrebni. |
| 3 | Zajedno | `Fortran2Cpp.Ai` (opcioni projekat): Ollama klijent, JSON predlozi imena, primena kroz tabelu simbola, ponovna verifikacija i povratak na deterministički izlaz. |
| 4 | Zajedno | Čitljiviji ispis dijagnostika i izveštaja, prvo bez modela (pravac u `odluke.md`, „Ispis dijagnostika i izveštaja”). |
| 5 | Zajedno | Ako ostane vremena: verifikacija po funkcijama ([docs/verifikacija-predlozi.md](docs/verifikacija-predlozi.md)). |
| kraj | Zajedno | README, demo skripta, prezentacija. |

## Inicijalno postavljanje

Ovo se radi jednom, na početku:

```bash
dotnet new sln -n Fortran2Cpp   # .NET 10 može da napravi .slnx; to je u redu

dotnet new classlib -n Fortran2Cpp.Core         -o src/Fortran2Cpp.Core         -f net10.0
dotnet new classlib -n Fortran2Cpp.Verification -o src/Fortran2Cpp.Verification -f net10.0
dotnet new console  -n Fortran2Cpp.Cli          -o src/Fortran2Cpp.Cli          -f net10.0
dotnet new xunit    -n Fortran2Cpp.Tests        -o tests/Fortran2Cpp.Tests      -f net10.0
# Fortran2Cpp.Ai se pravi u nedelji 3

dotnet sln add src/Fortran2Cpp.Core src/Fortran2Cpp.Verification src/Fortran2Cpp.Cli tests/Fortran2Cpp.Tests

dotnet add src/Fortran2Cpp.Verification reference src/Fortran2Cpp.Core
dotnet add src/Fortran2Cpp.Cli reference src/Fortran2Cpp.Core src/Fortran2Cpp.Verification
dotnet add tests/Fortran2Cpp.Tests reference src/Fortran2Cpp.Core src/Fortran2Cpp.Verification

dotnet add src/Fortran2Cpp.Core package Antlr4.Runtime.Standard
dotnet add src/Fortran2Cpp.Core package Antlr4BuildTasks
dotnet add src/Fortran2Cpp.Verification package CliWrap
dotnet add src/Fortran2Cpp.Cli package System.CommandLine
dotnet add src/Fortran2Cpp.Cli package Spectre.Console
dotnet add tests/Fortran2Cpp.Tests package Verify.Xunit
dotnet add tests/Fortran2Cpp.Tests package Shouldly
```

U nedelji 3 se u `Fortran2Cpp.Ai` dodaju `Microsoft.Extensions.AI` i `OllamaSharp`.

Napomene:

- `Antlr4BuildTasks` generiše parser iz `Fortran.g4` pri build-u. U `.csproj` dodati `<Antlr4 Include="Grammar\Fortran.g4" />` i proveriti da li traži Javu.
- U `.gitignore` idu `bin/`, `obj/`, generisani ANTLR kod i `out/`.
- Oboje koristite isti devcontainer ili Docker image, da verzije `gfortran` i `g++` budu iste.
- CI: GitHub Actions na `ubuntu-latest`, uz instaliran `gfortran`.

## Pravila zavisnosti

- `Core` ne zavisi ni od jednog drugog projekta.
- `Verification` i `Ai` zavise samo od `Core`.
- `Cli` jedini spaja sve delove.
- `CodeGen` koristi samo `Ast`, `Diagnostics` i `SemanticModel`, a nikada `Parsing` ili ANTLR tipove.

## Način rada

### Grane i PR-ovi

- `main` je zaštićena grana i uvek se build-uje.
- Radi se na feature granama sa imenom autora: `anja/ast-builder`, `david/runtime-array`, `zajedno/contract`.
- Svaki PR pregleda onaj drugi.
- PR je spreman za merge kad prolaze build i `dotnet test --filter "Category!=E2E"`, a E2E testovi prolaze u CI-ju.

### Novi podržani konstrukt

1. Dodati uzorak u `samples/free-form/`: jedan `.f90` fajl, a ako program koristi `READ`, folder sa `main.f90` i `inputs/*.txt` (struktura je u [docs/odluke.md](docs/odluke.md)).
2. Dodati snapshot test (AST i/ili C++).
3. Ažurirati tabelu podržanog skupa u README-u i `docs/analiza.md`.

### Nepodržan konstrukt

Dodati uzorak u `samples/negative/` (od nedelje 2) sa očekivanom šifrom dijagnostike. Alat nikad ne sme da generiše pogrešan kod bez upozorenja.

### Odluke

Svaka važna tehnička odluka ide u `docs/odluke.md`, uz datum, šta je odlučeno, zašto i koje su alternative odbačene. Isto važi za zaključke sa sastanaka sa mentorima.

### Konvencije koda

- AST čvorovi su nepromenljivi `record`-i i svaki ima `SourceSpan`.
- Namespace prati folder (`Verification/Comparison/` → `Fortran2Cpp.Verification.Comparison`).
- Spoljni programi se pokreću preko CliWrap-a, a argumenti se zadaju kao lista, ne kao jedan string (putanje mogu da imaju razmake).
- Greške se ne bacaju kao izuzeci, nego se upisuju u `DiagnosticBag`. Izuzetak je samo za greške u samom alatu.
- Šifre dijagnostika su stabilne (npr. `F2C1001`) i navode se u `docs/diagnostics/` (jedan fajl po šifri).
- Za obilazak AST-a se jednom odlučuje između visitora i `switch` pattern matching-a. Odluka ide u `odluke.md`.

### Testovi

- Framework je xUnit (`[Fact]`, `[Theory]`), uz Shouldly za provere i Verify za snapshot testove.
- Jedna test klasa po klasi koja se testira (`DiagnosticBag` → `DiagnosticBagTests`), u folderu koji prati `src/` (`Semantics/`, `CodeGen/`...).
- Ime testa ima oblik `Akcija_Uslov_OčekivaniRezultat`, na engleskom i bez dijakritika, npr. `CanGenerate_UnsupportedDiagnostic_ShouldBeFalse` ili `EmitDoLoop_NegativeStep_ShouldCountDown`.
- Telo testa je podeljeno komentarima `// Arrange`, `// Act`, `// Assert`.
- Testovi koji pozivaju prave kompajlere ili pokreću programe označeni su sa `[Trait("Category", "E2E")]`.
