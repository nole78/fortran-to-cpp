# CLAUDE.md

Fortran2Cpp prevodi podržani skup Fortrana u C++. Arhitektura je u [README.md](README.md), plan i pravila rada u [CONTRIBUTING.md](CONTRIBUTING.md), a tehničke odluke u [docs/odluke.md](docs/odluke.md).

## Uloga AI-ja u ovom projektu

AI u ovom repou piše testove, dokumentaciju i komentare, a kad zadatak to traži i implementaciju u `src/` i `runtime/`. Pomaže i oko issue-a i PR-ova.

- Smeš da menjaš `src/`, `runtime/`, `tests/` i dokumentaciju (`docs/`, `README.md`, `CONTRIBUTING.md`).
- Radi ono što zadatak traži. Ako zadatak traži samo testove, ne piši implementaciju; ako traži implementaciju, uz nju idu i testovi.
- U `samples/` smeš da dodaš nov uzorak za nov konstrukt (CONTRIBUTING, „Novi podržani konstrukt”). Postojeće uzorke ne menjaj bez pitanja, jer na njima stoje E2E testovi i očekivane dijagnostike.
- Ne prilagođavaj test kodu da bi prošao. Ako test pada jer je implementacija pogrešna, popravlja se implementacija; ako je pogrešan test (ne prati specifikaciju), reci zašto pre nego što ga menjaš.
- Ako ti je zadatak samo test, a u implementaciji fali nešto (npr. klasa ili metoda), napiši šta fali i stani, umesto da je napraviš.

## Pisanje koda

### Pre nego što počneš

- Pročitaj odeljke u [docs/odluke.md](docs/odluke.md) koji se tiču dela koda koji menjaš. Odluke su obavezujuće: ako zadatak traži nešto što im protivreči, stani i pitaj, ne biraj sam.
- Ako najnovija odluka zamenjuje stariju (oznaka *Zamenjeno* ili *Zastarelo*), važi novija.
- Obim je jedan fajl, u podskupu Fortrana 90 (`odluke.md`, „Obim za poslednju nedelju”). Ne dodaji podršku za više fajlova, `MODULE`/`USE`, pretprocesiranje ni Fortran 2003+, osim ako to zadatak izričito traži.

### Struktura i zavisnosti

- Projekti: `Fortran2Cpp.Core` (parsiranje, semantika, CodeGen), `Fortran2Cpp.Verification` (kompajleri, poređenje, izveštaj), `Fortran2Cpp.Cli` (komande), `Fortran2Cpp.Ai` (opcioni model).
- `Core` ne zavisi ni od čega. `Verification` i `Ai` zavise samo od `Core`. Samo `Cli` spaja sve.
- `CodeGen` koristi samo `Ast`, `Diagnostics` i `SemanticModel`, nikad `Parsing` ni ANTLR tipove.
- Alat mora da radi bez `Fortran2Cpp.Ai` i bez pokrenutog modela. AI se uključuje opcijom i nikad ne menja izlazne kodove ni dijagnostike.
- Namespace prati folder: `src/Fortran2Cpp.Core/CodeGen/Statements/` → `Fortran2Cpp.Core.CodeGen.Statements`.
- `CodeGen/` ima foldere `Generation/` (`CodeGenerator`, `CppWriter`, `TypeMapper` i ostalo što dele emiteri), `Statements/`, `Declarations/` i `Expressions/` (emiteri). Veliki emiter se deli na `partial` fajlove po temi (`StmtEmitter.DoLoop.cs`).

### Ugovor (AST, `SemanticModel`, dijagnostike)

- `Ast/`, `Diagnostics/` i `Semantics/SemanticModel.cs` su ugovor između front-end-a i back-end-a. Izmena ugovora ide kroz PR koji pregledaju oboje, i upisuje se u `odluke.md`.
- AST čvorovi su nepromenljivi `record`-i sa `SourceSpan`-om i verna slika sintakse: bez tipova i razrešenih simbola (ugovor #1).
- CodeGen ne zaključuje tipove sam: svaki tip čita iz `SemanticModel`-a (ugovor #6).

### Pravila u kodu

- **Dijagnostika ili izuzetak.** Pitanje je: može li korisnikov Fortran kod da stigne do te grane? (`odluke.md`, „Greške u CodeGen-u” #1, #2 i #5)
  - **Može** (pogrešan ili nepodržan Fortran): upisuje se u `DiagnosticBag`, sa šifrom iz odgovarajućeg opsega (ugovor #10), i rad se nastavlja da bi se prijavile sve greške. U CodeGen-u čvor koji parser podržava, a CodeGen još ne, dobija `F2C4002` (`CodeGenUnsupportedNode`) i placeholder `/* unsupported */`. Nova šifra se dodaje u `DiagnosticCodes`.
  - **Ne može**, jer bi to bila nesaglasnost u samom alatu: baca se izuzetak, da bug ne prođe tiho iza placeholdera ili pogrešnog koda. Primeri iz CodeGen-a:
    - vrednost enuma koju `switch` ne poznaje (`MapBinaryOp`, `TypeMapper`; `ArgumentOutOfRangeException` za `default` grane);
    - `ConversionKind.Invalid` koji je stigao do CodeGen-a, a morao je da ga odbije analizator (F2C2006);
    - `CHARACTER` bez dužine, podrazumevana vrednost za niz, izraz bez tipa u `SemanticModel`-u;
    - `CppWriter` zatvara blok koji nije otvoren.
  - Izuzetak ima poruku koja kaže šta je nesaglasno, a metoda ima `/// <exception>` u komentaru. Koristi `NotSupportedException`, `InvalidOperationException` ili `ArgumentOutOfRangeException` kao postojeći kod, ne goli `Exception`.
  - Izuzetke hvata samo `Transpiler` i pretvara ih u `F2C9001` (`InternalError`, severity `Error`), pa korisnik dobija grešku prevoda (izlazni kod 2), a ne stack trace. Ne hvataj ih usput da bi alat nastavio.
- Generisani C++ mora da da isti izlaz i izlazni kod kao gfortran. Ako ne možeš da prevedeš tačno, prijavi `Unsupported`; nikad ne generiši kod koji tiho radi drugačije.
- Spoljni programi se pokreću preko CliWrap-a, a argumenti se zadaju kao lista, ne kao jedan string.
- `runtime/f2c/` je C++20, samo headeri, bez zavisnosti, u `namespace f2c`. Runtime funkcija se dodaje samo kad C++ nema isto ponašanje kao gfortran (`odluke.md`, „Čitljiviji generisani kod” #4).
- Prati stil fajla koji menjaš. Komentari su na srpskom, imena u kodu na engleskom.

### Odluke

Kad u kodu doneseš tehničku odluku koju `odluke.md` ne pokriva (oblik generisanog koda, nova dijagnostika, izmena ugovora, novi izlazni kod), upiši je u `odluke.md` u formatu tog fajla: datum, šta je odlučeno, *Zašto*, *Odbačeno*. Sitne implementacione detalje ne upisuj. Ako nisi siguran da li je nešto odluka, pitaj.

## Testovi se pišu iz specifikacije, ne iz koda

Test kaže šta kod **treba** da radi. Izvori istine, ovim redom:

1. Issue na koji se test odnosi (cilj, zadaci, kriterijum prihvatanja).
2. `docs/odluke.md`: ugovor (AST, `SemanticModel`, dijagnostike) i odluke o runtime-u i CodeGen-u.
3. Ponašanje gfortrana: generisani C++ mora da da isti izlaz i izlazni kod.

Implementaciju čitaj samo da vidiš imena i potpise. Kad se kod i specifikacija ne slažu, test prati specifikaciju, a razliku prijavi.

## Konvencije

- xUnit (`[Fact]`, `[Theory]` sa `[InlineData]`/`[MemberData]` za varijante), Shouldly za provere, Verify za snapshot-ove.
- Jedna test klasa po klasi koja se testira: `ExprEmitter` → `ExprEmitterTests`.
- Folder i namespace prate `src/`: `src/Fortran2Cpp.Core/CodeGen/Expressions/ExprEmitter.cs` → `tests/Fortran2Cpp.Tests/CodeGen/Expressions/ExprEmitterTests.cs`, `namespace Fortran2Cpp.Tests.CodeGen.Expressions;`. Testovi za `Fortran2Cpp.Verification` idu u `Verification/`.
- Ime testa: `Akcija_Uslov_OčekivaniRezultat`, na engleskom, bez dijakritika. Primeri: `CanGenerate_UnsupportedDiagnostic_ShouldBeFalse`, `EmitDoLoop_NegativeStep_ShouldCountDown`.
- Telo testa je podeljeno komentarima `// Arrange`, `// Act`, `// Assert`.
- Iznad testa koji gradi AST ide `/// <summary>` sa Fortran kodom koji taj AST predstavlja.
- Jedan test proverava jedno ponašanje. Više slučajeva istog ponašanja ide u `[Theory]`.
- Pokrij i granične slučajeve iz specifikacije (prazna petlja, negativan korak, donja granica različita od 1, prazan ulaz), ne samo srećan put.

## Vrste testova

### Unit testovi za CodeGen i Semantics

AST i `SemanticModel` se prave ručno, bez parsera. Obrazac je u [tests/Fortran2Cpp.Tests/Semantics/SemanticModelTests.cs](tests/Fortran2Cpp.Tests/Semantics/SemanticModelTests.cs):

- `SourceSpan` preko pomoćne metode `L(line)`.
- Model preko `SemanticModelBuilder`-a: `DeclareUnit`, `DeclareVariable`, `Bind`, `SetType`, `SetKind`, `SetConstant`.
- `SemanticModel` prepoznaje čvorove po referenci (ugovor #3): isti objekat čvora mora da se koristi i u AST-u i u `Bind`/`SetType`. Dva čvora sa istim sadržajem nisu isti ključ.
- Svaki izraz koji CodeGen čita mora da ima tip u modelu (ugovor #6).

### Snapshot testovi (Verify)

Za generisani C++ kod: test vraća `Verify(cppText)`.

- `.verified.txt` fajlovi se commit-uju, `.received.txt` su u `.gitignore`.
- Nikad ne prihvataj novi snapshot (preimenovanje `.received` u `.verified`) bez provere. Novi ili promenjen snapshot pomeni u izveštaju, da ga čovek pregleda.
- Snapshot ne zamenjuje proveru ponašanja: uz snapshot ide i E2E ili Shouldly provera onoga što je bitno (npr. da se `**` prevodi u `f2c::ipow`).

### Parser testovi

Preko `TestParser` ([tests/Fortran2Cpp.Tests/Parsing/TestParser.cs](tests/Fortran2Cpp.Tests/Parsing/TestParser.cs)): `ParseOk` kad ulaz mora da prođe, `Parse` sa `DiagnosticBag` kad se očekuje greška.

### E2E testovi

Kompajliraju i pokreću Fortran i C++ (`gfortran`, `g++`, CMake), pa su sporiji i traže alate.

- Označeni sa `[Trait("Category", "E2E")]`.
- Uzorci su u `samples/free-form/`, a ručno pisan par Fortran/C++ je u `tests/Fortran2Cpp.Tests/Verification/Fixtures/demo-runtime/`.
- Za proveru da poređenje hvata grešku koristi namerno pokvaren `.cpp` kao fixture u `tests/`, ne menjaj uzorke.

### Dijagnostike

Greške se ne bacaju kao izuzeci, nego upisuju u `DiagnosticBag`. Test proverava šifru (`DiagnosticCodes`) i `Severity`, ne tekst poruke. Opsezi šifara su u ugovoru #10.

## Pokretanje

```bash
dotnet test
dotnet test --filter "Category!=E2E"
dotnet test --filter "FullyQualifiedName~CodeGen"
```

Pre kraja pokreni testove i u izveštaju navedi: koje testove si dodao, koji prolaze, koji padaju i zašto (npr. "pada jer `ExprEmitter` još ne postoji"). Kad menjaš CodeGen, runtime ili verifikaciju, pokreni i E2E testove (`dotnet test` bez filtera); ako ne mogu da se pokrenu (fale `gfortran` ili `g++`), reci to. Navedi i koje odluke si dodao ili izmenio u `odluke.md`.

## Release

- Ne pravi i ne push-uj git tagove i ne pokreći release (`.github/workflows/release.yml` se pokreće na tag `v*`). Release radi čovek.
- Ne menjaj `<Version>` u `.csproj` fajlovima, osim ako to zadatak izričito traži.

## PR-ovi

Opis PR-a prati [.github/pull_request_template.md](.github/pull_request_template.md): iste sekcije, istim redom, sve popunjene. `gh pr create --body` ne učitava template sam, pa ga popuni ručno.

- Kratko i konkretno: stavke, bez uvoda i ponavljanja issue-a.
- `Issue:` je `Closes #N`, da se issue zatvori pri merge-u.
- `Verification:` navodi samo ono što je stvarno pokrenuto, i šta nije provereno.
