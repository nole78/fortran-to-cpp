# Odluke

Format: datum, šta je odlučeno, zašto, odbačene alternative.

## 2026-11-25: Ugovor između front-end-a i back-end-a

Fajlovi: `src/Fortran2Cpp.Core/Ast/`, `Diagnostics/`, `Semantics/SemanticModel.cs`.

1. **AST je verna slika sintakse.** Ne sadrži tipove ni razrešene simbole; to je u `SemanticModel`-u.
   *Zašto:* `AstBuilder` ostaje jednostavan, a promena pravila tipova ne dira AST.
   *Odbačeno:* AST sa poljem `Type` koje se popunjava kasnije (mutabilno, lako ostane prazno).

2. **Imena su u AST-u mala slova.** Fortran ne razlikuje velika i mala slova, pa se to rešava jednom, u `AstBuilder`-u.

3. **`SemanticModel` prepoznaje čvorove po referenci** (`ReferenceEqualityComparer`).
   *Zašto:* record-i imaju vrednosnu jednakost, pa bi dva identična `i` čvora bila isti ključ.

4. **Simboli su klase, ne record-i**, i prave se samo preko `SemanticModelBuilder`-a.
   *Zašto:* imaju cikluse (promenljiva → jedinica → promenljive), na kojima bi record `Equals` i `ToString` upali u beskonačnu rekurziju.

5. **`UnitSymbol.Variables` sadrži sve promenljive jedinice**, uključujući implicitno tipizovane. CodeGen deklaracije pravi odatle, a ne iz `TypeDecl` čvorova, jer implicitne promenljive nemaju deklaraciju.

6. **`SemanticModel.GetType` postoji za svaki izraz**, i za literale i za međurezultate. CodeGen nikad sam ne zaključuje tipove.

7. **`PRINT *` i `WRITE(*,*)` su isti čvor (`PrintStmt`).** Drugi unit ili format prijavljuje se kao `Unsupported`.

8. **Nepodržane naredbe ostaju u AST-u kao `UnsupportedStmt`**, da bi dijagnostika imala tačno mesto. CodeGen se ne pokreće ako `DiagnosticBag.CanGenerate` vrati `false`.

9. **Realni literali čuvaju originalni tekst** (`RealLiteral.Text`), ne `double`, da se ne izgubi preciznost.

10. **Opsezi šifara dijagnostika:** `F2C1xxx` parsiranje, `2xxx` semantika, `3xxx` nepodržano, `4xxx` CodeGen, `5xxx` verifikacija, `9xxx` interne greške (`DiagnosticCodes.cs`).

11. **Implicitne konverzije:** Nema čvora `ConvertExpr`. `SemanticAnalyzer` beleži tip svakog izraza, a CodeGen poredi `GetType(izraz)` sa tipom koji kontekst traži (leva strana dodele, parametar, promovisani tip operacije) i emituje `static_cast` samo kad se tipovi razlikuju. Pravila promocije su jedna funkcija `SemanticAnalyzer.Promote` u Semantics, koju koriste i analizator i CodeGen.
*Zašto:* `SemanticModel` je vezan za reference čvorova (odluka 3), pa umetanje čvorova menja AST i kvari model. C++ pri mešanju tipova u aritmetici već radi isto što i Fortran, pa je cast potreban samo pri dodeli, prosleđivanju argumenata i za literale.

12. **Host association:** Faza 1 podržava samo domaćina `PROGRAM`. Promenljive glavnog programa su na nivou fajla (anonimni `namespace`), interne procedure su obične funkcije iznad `main`. `CONTAINS` u podprogramu ili funkciji prijavljuje se kao `Unsupported` (F2C3xxx). Model dobija `UnitSymbol.IsInternal => Host is not null`. Pravilo traženja imena u analizatoru: lokalno → host → implicitna tipizacija.
*Zašto:* program nije rekurzivan i njegove promenljive imaju implicitni `SAVE`, pa globalne promenljive daju istu semantiku. Izbegavaju se lambde i redosled definicija.
*Zamenjeno (2026-12-04, Čitljiviji generisani kod #1):* promenljive programa su lokalne u `main()`, a interne procedure dobijaju host promenljive kao reference. Pravilo traženja imena u analizatoru ostaje isto.

13. **`DO` bez kontrole:** Poseban čvor `DoInfinite`, a ne `DoWhile` sa `Condition = null`.

14. **`STOP` i `RETURN`:** Oba u fazi 1. `STOP` ide kroz `stop(...)` iz `runtime/f2c/stop.hpp` (bez `f2c::`, „Imena iz runtime-a u generisanom kodu”) i podržava `stop`, `stop <int>` i `stop 'tekst'`. `RETURN` u podprogramu je `return;`, u funkciji `return <rezultat>;`, a u glavnom programu je semantička greška (F2C2xxx).
*Zašto:* trivijalno i često u korpusu. Verifikacija mora da poredi i kod izlaza procesa (`stop 3` vraća 3), a runtime funkcija drži to ponašanje na jednom mestu.

15. **Obilazak AST-a:** `switch` pattern matching. ANTLR visitor ostaje samo za prelazak sa parse stabla na AST
*Zašto:* sa `record`-ima je `switch` kraći od visitora, a reflection test nadoknađuje nedostatak provere potpunosti.

- Da li `SemanticAnalyzer` umeće implicitne konverzije kao čvorove (npr. `ConvertExpr`), ili ih CodeGen ubacuje sam, poredeći `GetType` operanada? Nacrt pretpostavlja ovo drugo.
- Host association (`CONTAINS` u `PROGRAM`): kako CodeGen prevodi pristup promenljivim programa iz interne procedure? To je odluka za CodeGen, ali utiče na to šta model mora da kaže (`VariableSymbol.Owner` je dovoljan za nacrt).
- `DO` bez kontrole je `DoWhile` sa `Condition = null`. Da li je to u redu, ili treba poseban čvor?
- Da li faza 1 podržava `STOP` i `RETURN`? U AST-u su, jer su česti u korpusu.
- Obilazak AST-a: visitor ili `switch` pattern matching (nije deo ugovora, ali se odlučuje sada).

## 2026-11-27: C++ runtime za fazu 1 (`runtime/f2c/`)

Fajlovi: `array.hpp`, `strings.hpp`, `ops.hpp`, `io.hpp`, `stop.hpp`, `runtime.hpp`. Ponašanje je provereno ručno prevedenim programima protiv gfortrana 14.2 (isti tokeni u izlazu i isti izlazni kodovi).

1. **Runtime je C++20, samo headeri, bez spoljnih zavisnosti.** Generisani `CMakeLists.txt` postavlja `CMAKE_CXX_STANDARD 20`; potreban je g++ 11 ili noviji.
   *Zašto:* `requires`/concepts, `operator<=>` i `std::from_chars` skraćuju runtime (jedna klasa niza umesto dve, jedan `operator>>` za sve brojeve, poređenje stringova bez 12 operatora).
   *Odbačeno:* C++17 (probano: ~20% više koda, dve klase nizova i ručni overload-i); C++23 `std::mdspan` (nema ga u g++ 14, a indeksi su mu ionako od 0).
   *Zamenjeno (2026-12-09, „Build generisanog projekta bez CMake-a”):* `CMakeLists.txt` se ne generiše; C++20 se zadaje sa `-std=c++20` u `g++` pozivu.

2. **Jedan generički niz `f2c::Array<T, Rank>`**, sa indeksima od donje granice (podrazumevano 1) i rasporedom po kolonama. Pristup je `a(i)` / `m(i, j)`, kao u Fortranu, a broj indeksa se proverava pri kompajliranju (`m(1)` na 2D nizu je greška).
   *Odbačeno:* dve klase `Array1D`/`Array2D` (više koda); `vector<vector<T>>` (memorija nije u komadu, nije column-major, a `a(i, j)` bi postao `a(j)(i)`).

3. **Elementi niza su u `std::vector`-u (heap).**
   *Zašto:* dummy nizovi (`real :: a(n)`) imaju veličinu poznatu tek u toku rada, a veliki nizovi bi prepunili stek (~8 MB).
   *Odbačeno:* C nizovi i VLA (`float a[n]` sa promenljivim `n` nije standardni C++).

4. **Element niza je umotan u `detail::Cell<T>`.**
   *Zašto:* `std::vector<bool>` je specijalan (pakuje bitove) i ne može da vrati `bool&`, pa `LOGICAL` nizovi ne bi radili.

5. **Provera granica samo u debug build-u (`#ifndef NDEBUG`)**, ekvivalent `gfortran -fcheck=bounds`. Pre `abort()` se prazni `std::cout`, da se ne izgubi izlaz. **Verifier build-uje generisani kod u Debug režimu**, da provera uhvati greške u prevodu (npr. pogrešnu donju granicu).

6. **`CHARACTER(len=n)` je `f2c::FixedString`** sa dužinom poznatom u toku rada: dodela dopunjava razmacima ili odseca, poređenje ignoriše razmake na kraju. Dužina nije template parametar, jer `character(len=*)` dummy argument dobija dužinu od stvarnog argumenta.

7. **I/O je jedan privremeni objekat po naredbi:** `f2c::Print() << a << b;` i `f2c::Read() >> x >> y;`.
   *Zašto:* destruktor `Print`-a završava liniju, a svaki `Read` počinje od nove linije, isto kao Fortran `READ`.
   *Odbačeno:* variadic `f2c::print(a, b)` iz prvog primera u README-u (README treba ažurirati).

8. **Ispis prati gfortranov format tokena**: 9 značajnih cifara za `REAL`, 17 za `DOUBLE PRECISION`, eksponent `E+XX` / `E+XXX`, `T`/`F`, bez razmaka između dva susedna stringa. Razmaci između stavki se ne poklapaju, jer ih `OutputComparer` ionako ignoriše.

9. **Greške se ponašaju kao kod gfortrana:** kraj ulaza ili loša vrednost u `READ` daju izlazni kod 2, `STOP n` ispisuje `STOP n` na stderr i vraća `n`, a celobrojni `**` se "prelije" kao gfortran (računa se u `unsigned`, bez nedefinisanog ponašanja).

10. **`**` bez `std::pow` gde god može:** `f2c::ipow` za ceo eksponent (kvadriranje i množenje), `f2c::rpow` (`std::pow`) samo za realan eksponent.

### Napomene za CodeGen

- Deklaracije inicijalizovati na nulu (`int c = 0;`): gfortran promenljive glavnog programa kreću od 0, a lokalne promenljive u C++-u su smeće.
- Niz stringova traži početnu vrednost: `Array<FixedString, 1> names({Bounds(1, 2)}, FixedString(3));`.
- Literal kao string piše se kao `"..."`; `Print` ima poseban overload za `const char*`, inače bi se literal ispisao kao `T`.

## 2026-11-29: Samples struktura foldera

1. **Arhitektura folder strukture:**
```text
samples/free-form/
  01_hello.f90               # uzorak bez ulaza ostaje jedan fajl
  14_zbir/
    main.f90
    inputs/                 # stdin, samo za uzorke koji čitaju READ
      01_tipican.txt    
      02_los_unos.txt
```
2. **Podržani Samples:** samples bez inputa u formatu `*.f90` i samples sa inputom u folderu `[sample_name]/` koji mora imati `main.f90` i poseban `/inputs` folder u kome su `.txt` fajlovi za simuliranje `READ` sa stdin

3. **Nema expected fajlova:** u samples sa input nema `/expected` foldera i fajlova, jer će gfortran i g++ sami da generišu outpute i onda ih validator upoređuje

4. **Ograničenje verfikacije:** verifikacija proverava samo isprobane ulaze, koji bi već trebali da postoje u legacy codebase-ovima zbog testiranja

5. **Kasnije proširenje:** dodati `samples/multi-file/` za multifajl programe i njihovo testiranje, kao i `samples/negative/` za negativne testove **[nedelja 2]**

6. **Pokretanje sample-ova sa `/inputs`:** pokreće se samo jednom sa praznim stdin ako je `/inputs` prazan, u suprotnom po jednom za svaki `.txt` u `ìnputs`

## 2026-11-30: Verifikacija (`Fortran2Cpp.Verification`)

Fajlovi: `Verifying/` (`Verifier`), `Running/` (`CompilerRunner`, `ProgramRunner`), `Comparison/` (`OutputComparer`).

1. **Kompajleri i programi se pokreću preko CliWrap-a.**
   *Zašto:* argumenti se zadaju kao lista (razmaci u putanjama), oba izlaza se čitaju istovremeno i timeout ide preko `CancellationToken`-a.
   *Odbačeno:* `System.Diagnostics.Process` (jedan string argumenata i mogućnost deadlock-a pri čitanju izlaza).

2. **Komande za build:** `gfortran -g` i `g++ -std=c++20 -g -Wall -Wextra -I <runtime>`, bez `-DNDEBUG` (runtime #5). Uspeh se određuje po izlaznom kodu, pa upozorenja nisu greška. Putanju do runtime-a i izlaznog fajla zadaje pozivalac.
   *Napomena (2026-12-09):* na Windows-u se obema komandama dodaje `-static` (odluka 10 ispod).

3. **Neuspesi idu u `DiagnosticBag`, ne bacaju se:**

   | Šifra | Kada |
   |---|---|
   | `F2C5001` / `F2C5002` | Fortran / C++ se ne kompajlira, ili kompajler ne može da se pokrene |
   | `F2C5003` | razlika u stdout-u ili `STOP` poruci |
   | `F2C5004` | razlika u izlaznom kodu |
   | `F2C5005` | program je prekoračio vremensko ograničenje |
   | `F2C5006` | izlazni folder ne može da se napravi |
   | `F2C5007` | program ne može da se pokrene |
   | `F2C5008` | ulazni fajl ne može da se pročita |

4. **Izlazni kod različit od 0 nije greška u `ProgramRunner`-u.** Rezultat ima status `Completed`, `Timeout` ili `Failed`, a `ExitCode` je `null` ako program nije završio.
   *Zašto:* `STOP n` i loš ulaz su očekivano ponašanje (runtime #9), koje se poredi.

5. **`OutputComparer` prima `ProgramOutput` (stdout, stderr, izlazni kod), bez statusa.** `Verifier` proverava status i poredi samo programe koji su završili.
   *Zašto:* prazni izlazi dva neuspela pokretanja ne smeju da izgledaju kao poklapanje.
   *Odbačeno:* poređenje dva `ProgramRunnerOutput`-a.

6. **Pravila poređenja:** stdout po tokenima razdvojenim belinama, kao tekst; prijavljuje se prva razlika sa indeksom od 0, a token koji fali je `null`. Sa stderr se poredi samo prva linija koja počinje sa `STOP`. Svaka vrsta razlike (stdout, izlazni kod, `STOP`) ima svoju dijagnostiku.

7. **`Verifier` obrađuje jedan uzorak po pozivu i vraća po jedan rezultat za svaki ulaz.** Oba programa se build-uju jednom. Bez ulaza se pokreću jednom, sa praznim stdin-om. Razlika ili greška na jednom ulazu ne prekida ostale. Ako bilo koji build padne, svaki ulaz dobija `BuildFailed`.
   *Zašto:* izveštaj prikazuje status po uzorku i ulazu. Pronalaženje uzoraka i petlja kroz njih su posao pozivaoca.

8. **Status `RunFailed`** pored `Match`, `Mismatch`, `BuildFailed` i `Timeout`: bar jedan od dva programa nije mogao da se pokrene (`F2C5007`) ili ulaz nije mogao da se pročita (`F2C5008`). Ima prednost nad `Timeout`.
   *Zašto:* nijedan od ostala četiri statusa to ne opisuje.
   *Odbačeno:* prijavljivanje kao `Mismatch` ili `BuildFailed`, što navodi na pogrešan uzrok.

9. **Ime uzorka** je ime `.f90` fajla bez ekstenzije, a za `main.f90` ime njegovog foldera. Izvršni fajlovi idu u `<izlazni folder>/<ime uzorka>/fortran` i `cpp` (na Windows-u sa `.exe`) i ne brišu se posle verifikacije. Izlazni folder, putanju do runtime-a i timeout zadaje pozivalac.
   *Zašto:* uzorci u folderima se svi zovu `main.f90`, pa bi se inače prepisivali. Sačuvani programi pomažu pri istraživanju razlike.

10. **Na Windows-u se oba programa linkuju statički (`-static`)** (2026-12-09). `CompilerRunner` dodaje `-static` i `gfortran`-u i `g++`-u kad radi na Windows-u; na Linux-u i macOS-u komande ostaju kao u #2. Konstruktor ima opcioni `staticLinking`, koji to menja (testovi).
    *Zašto:* MinGW program po default-u učitava `libstdc++-6.dll` i `libgfortran-5.dll`, a Windows ih traži u folderu programa, u `System32`, pa redom kroz PATH. Ako se pre MinGW-a na PATH-u nađe DLL iz drugog paketa (Git, Strawberry Perl, Anaconda, drugi MinGW), program može da se sruši pre prvog ispisa (`0xC0000005`, izlazni kod `-1073741819`), pa svaka provera prijavi `Mismatch` iako je prevod dobar. Statički program ne zavisi od PATH-a.
    *Odbačeno:* `-static-libstdc++ -static-libgcc` (ne pokriva `libgfortran`, a `winpthread` i dalje ide kao DLL); kopiranje DLL-ova iz foldera kompajlera pored programa (treba tražiti koji su potrebni); `-static` i na Linux-u (glibc ne preporučuje statički link, macOS ga ne podržava, a problem tamo ne postoji).

Otvoreno:

- Da li se realni brojevi porede sa tolerancijom ili kao tekst (trenutno kao tekst).

## 2026-12-01: Format generisanog C++ koda (`CodeGen/CppWriter`)

1. **Uvlačenje je jedan tab po nivou.**
   *Zašto:* jedan znak po nivou, a širinu prikaza svako podešava u svom editoru.
   *Odbačeno:* 4 razmaka.

2. **Linije se završavaju sa `\n` na svim sistemima.**
   *Zašto:* isti Fortran ulaz daje isti izlaz na Windows-u i Linux-u, pa testovi mogu da porede tekst znak po znak.
   *Odbačeno:* `Environment.NewLine` i `StringBuilder.AppendLine`, koji na Windows-u pišu `\r\n`.

## 2026-12-01: Imena iz runtime-a u generisanom kodu

1. **Generisani kod piše `using namespace f2c;` posle `#include "f2c/runtime.hpp"`, a runtime imena (`Array`, `FixedString`, `Bounds`, `Print`, `Read`, `ipow`, `rpow`, `stop`, `concat`) piše bez `f2c::`.** `TypeMapper` zato vraća `FixedString` i `Array<T, Rank>`.
   *Zašto:* kod je čitljiviji, a isti oblik već koristi ručno pisan par u `tests/Fortran2Cpp.Tests/Verification/Fixtures/demo-runtime/`.
   *Odbačeno:* `f2c::` ispred svakog imena.
   *Napomena:* runtime i dalje živi u `namespace f2c`, a ranije odluke i issue-i (#14, #16, #17) pišu `f2c::` kao puno ime. Primeri u README-u i u napomenama za CodeGen su usklađeni sa ovom odlukom.

Otvoreno:

- **Fortran imena koja su u C++-u zauzeta.** Fortran nema rezervisane reči, pa je `integer :: new, class, int, this` ispravan Fortran, a `int new = 0;` se ne kompajlira. Isto važi za ostale C++ ključne reči (`delete`, `template`, `switch`, `case`, `default`, `char`, `long`, `auto`...) i za `main`. Drugi slučaj su runtime funkcije sa malim slovima (`ipow`, `rpow`, `concat`, `compare`, `stop`): zbog `using namespace f2c;` promenljiva `ipow` čini poziv `ipow(...)` dvosmislenim. Imena sa velikim slovom (`Print`, `Read`, `Array`, `FixedString`, `Bounds`) nisu problem, jer su Fortran imena u AST-u uvek mala slova (ugovor #2).
  Moguća rešenja: preimenovanje u CodeGen-u (npr. `new` → `new_`, uz proveru da novo ime nije već zauzeto), dijagnostika `F2C4xxx` koja odbija takav program, ili `f2c::` ispred runtime funkcija (rešava samo drugi slučaj). Uzorci za fazu 1 nemaju takva imena, pa se ovo ne rešava sada.
  *Rešeno (2026-12-09, Imena iz `CppNameMap` u CodeGen-u #1) za promenljive:* `CppNameMap` daje `new_`, a CodeGen piše ime iz mape. Imena procedura se i dalje ne menjaju.

## 2026-12-02: Greške u CodeGen-u (`ExprEmitter`, `TypeMapper`)

1. **Čvor koji parser podržava, a CodeGen još ne, ide u `DiagnosticBag`**, ne baca se izuzetak. Šifra je `F2C4002` (`DiagnosticCodes.CodeGenUnsupportedNode`), severity `Unsupported`, a `Span` je mesto čvora. Primeri: `NameOrCall`, `RangeExpr`, `ArrayConstructor` dok nisu implementirani (#16, #17).
   *Zašto:* to je ispravan Fortran, pa korisnik treba da dobije tačno mesto, a ne pad programa. Izuzetak bi prijavio samo prvu grešku.
   *Napomena:* ime je `CodeGenUnsupportedNode` da se ne meša sa `F2C3xxx`. Tamo je ono što parser ne podržava, a ovde ono što parser podržava, a CodeGen još ne.

2. **Emitovanje se nastavlja.** Emiter na mestu nepodržanog čvora vraća placeholder `/* unsupported */`, pa jedan prolaz prijavi sve nepodržane čvorove.
   *Odbačeno:* prazan string (u `a + <prazno>` izgleda kao ispravan kod); prekid preko internog `CodeGenException`-a koji hvata `CodeGenerator` (prijavljuje samo prvu grešku); povratna vrednost `(string, bool)` (provlači se kroz svaku rekurziju, a bag već nosi tu informaciju).

3. **Uspeh se proverava jednom, na kraju, u `CodeGenerator.Generate`.** Ako bag posle emitovanja ima `Error` ili `Unsupported`, `Generate` vraća `null` (povratni tip je `string?`). Isto važi i kad bag nije prazan već pre poziva, pa se CodeGen ni ne pokreće. Pozivalac (`Transpiler`, CLI) zato ne upisuje i ne prijavljuje kao uspeh ništa što je `null`. Rezultat emitera sa placeholderom nikad ne sme da se koristi bez te provere.
   *Zašto `null`:* tip tera svakog pozivaoca da obradi slučaj „ništa nije generisano“, a `TranspileResult.Cpp` je već `string?`. Sa `""` je `convert` upisivao prazan `.cpp` i vraćao izlazni kod 0.
   *Odbačeno:* `""` (ne razlikuje se od uspeha osim dodatnom proverom bag-a, koju je lako preskočiti).

4. **`ExprEmitter` je instanca** (`new ExprEmitter(diagnostics)`), a ne statička klasa, jer mu treba `DiagnosticBag`. Kad se doda konverzija tipova (odluka 11), dobiće i `SemanticModel`.

5. **Izuzetak ostaje za greške u samom alatu.** `MapBinaryOp`, `MapUnaryOp` i `TypeMapper.MapBaseType` bacaju `NotSupportedException` za vrednost enuma koju ne poznaju. Sve trenutne vrednosti su mapirane (`Pow` i `Concat` se emituju kao pozivi, pre `MapBinaryOp`-a), pa se to dešava samo kad se enum proširi, a mapper ne dopuni. Metode imaju `<exception>` u komentaru.
   *Zašto:* korisnikov ulaz ne može da stigne do te grane, jer nepodržane tipove (`real(8)`, rang veći od 2) prijavljuju ranije faze (`F2C3xxx`). Dijagnostika bi tu sakrila grešku u kodu iza placeholdera.
   *Isto važi za `SemanticModel`:* nedostajući tip za izraz je bug analizatora (`SemanticModel.Missing`).

6. **`TypeMapper` ostaje statičan i bez `DiagnosticBag`-a.**
   *Zašto:* nema grane koju korisnikov ulaz može da izazove, pa bi mu bag i `SourceSpan` služili samo za nedostižan kod.

## 2026-12-02: Deklaracije u CodeGen-u (`DeclEmitter`, `CodeGenerator`)

1. **Deklaracije se prave iz `SemanticModel`-a, a naredbe i izrazi iz AST-a.** `CodeGenerator` prolazi kroz `UnitSymbol.Variables` (ugovor #5), a `unit.Node.Body` predaje `StmtEmitter`-u. `TypeDecl`, `ParameterStmt` i `ImplicitNone` čvorove CodeGen ne obilazi.
   *Zašto:* implicitno tipizovane promenljive nemaju `Decl` čvor, pa bi deklaracija iz AST-a izostala i C++ ne bi kompajlirao. Tip, vrsta (`NamedConstant`) i inicijalizator su u `VariableSymbol`-u već razrešeni, a iz `TypeDecl`-a bi CodeGen morao sam da ih zaključuje (ugovor #6).

2. **`DeclEmitter` emituje jednu promenljivu (`VariableSymbol`) po pozivu.** Ne prima ceo `UnitSymbol` ni `Decl` čvor.
   *Zašto:* dobija samo ono što mu treba. Kontekst jedinice, ako zatreba, dostupan je preko `VariableSymbol.Owner` i `IsSaved`.
   *Odbačeno:* `Emit(UnitSymbol)` sa petljom unutar `DeclEmitter`-a (emiter bi znao i za stvari koje mu ne trebaju, npr. telo i interne procedure).

3. **Mesto deklaracija bira pozivalac (`CodeGenerator`), ne `DeclEmitter`.** Za `PROGRAM` pozivalac otvara anonimni `namespace` blok (ugovor #12), a za proceduru (#17) deklaracije idu u telo funkcije. Pozivalac i filtrira po `VariableSymbol.Kind`: `Dummy` ide u potpis funkcije, a ne u deklaracije; `FunctionResult` je lokalna promenljiva.
   *Zašto:* deklaracija (`int i = 0;`) izgleda isto na oba mesta, pa isti `DeclEmitter` služi i programu i procedurama bez izmena.

4. **Promenljive glavnog programa ostaju u anonimnom `namespace`-u na nivou fajla, a ne lokalno u `int main()`.** Ovo potvrđuje ugovor #12 i beleži razloge s obzirom na procedure koje dolaze kasnije.
   *Zašto:*
   - Interne procedure (`CONTAINS` u programu) koriste promenljive programa (host association). Kao obične funkcije iznad `main`-a vide ih samo ako su na nivou fajla.
   - Promenljive programa u Fortranu imaju implicitni `SAVE`, tj. žive koliko i program, kao globalne promenljive u C++-u. C++ ih nulira sam, kao i gfortran.
   - To što ih "vide" i eksterne procedure ne menja ponašanje: da li procedura sme da koristi ime odlučuje `SemanticAnalyzer`, a lokalna (i implicitna) promenljiva procedure u C++-u zaklanja globalnu. Anonimni `namespace` ih krije od drugih `.cpp` fajlova.

   *Odbačeno:*
   - Lokalne promenljive u `main`-u, a interne procedure kao lambde u `main`-u: lambda ne može lako da bude rekurzivna, a procedure koje pozivaju jedna drugu moraju da budu definisane pravim redom, što Fortran ne traži.
   - Lokalne promenljive u `main`-u, a host promenljive se prosleđuju kao parametri: potpis C++ funkcije više ne odgovara Fortranu, a CodeGen bi morao da računa koje host promenljive koristi svaka procedura, i preko drugih procedura.

   *Otvoreno:* promenljiva programa sa istim imenom kao eksterna procedura (`integer :: foo` i `subroutine foo`) u C++-u daje sukob imena. Rešava se preimenovanjem kad procedure dođu na red, bez promene ove strukture.

   *Zamenjeno (2026-12-04, Čitljiviji generisani kod #1):* odbačena alternativa sa prosleđivanjem host promenljivih je sada usvojena, jer je čitljivost generisanog koda postala prioritet.

5. **Program bez promenljivih ne dobija `namespace` blok.** Ako je `UnitSymbol.Variables` prazan, `CodeGenerator` ne otvara anonimni `namespace`, pa izlaz ide direktno od `using namespace f2c;` na `int main()`.
   *Zašto:* prazan `namespace { }` je ispravan C++, ali je šum u generisanom kodu (npr. `01_hello`) i u snapshot-ovima.
   *Odbačeno:* uvek otvoren blok (jednostavnije, ali ostavlja prazan blok).
   *Zastarelo (2026-12-04):* `namespace` blok više ne postoji (Čitljiviji generisani kod #1).

6. **Konverzije osnovnih tipova su jedna tabela, `Semantics/TypeConversions`.** Za par (tip promenljive, tip vrednosti) `TypeConversions.Get` vraća jedan od pet ishoda (`ConversionKind`). Tabela prati gfortran 14.2 (svaki par proveren):

   | promenljiva ↓ / vrednost → | Integer | Real | Double | Logical | Character |
   |---|---|---|---|---|---|
   | **Integer** | `Same` | `LossyCast` | `LossyCast` | `Implicit` | `Invalid` |
   | **Real** | `Cast` | `Same` | `Cast` | `Invalid` | `Invalid` |
   | **Double** | `Cast` | `Cast` | `Same` | `Invalid` | `Invalid` |
   | **Logical** | `Implicit` | `Invalid` | `Invalid` | `Same` | `Invalid` |
   | **Character** | `Invalid` | `Invalid` | `Invalid` | `Invalid` | `Same` |

   Značenje u CodeGen-u (ugovor #11): `Same` i `Implicit` pišu izraz bez izmene; `Cast` i `LossyCast` pišu `static_cast<T>(izraz)`, gde `T` daje `TypeMapper`, a cast obuhvata ceo izraz (`static_cast<float>(n * 2)`); `Invalid` je izuzetak, jer takav par mora da odbije analizator (F2C2006, ugovor #8). Tabela gleda samo `BaseType`: različita dužina stringa je `Same`, jer `FixedString` sam odseca ili dopunjava razmacima, a rang niza proverava pozivalac.
   *Zašto:* ista pravila trebaju analizatoru (da li je dodela ili inicijalizator dozvoljen) i CodeGen-u (kako se piše). Tabela na jednom mestu sprečava da se razilaze, a svaki par ima tačno jedan ishod, bez uslova koji mogu da omaše. Realni literal ostaje u svom tipu, pa `double precision :: d = 0.1` daje `static_cast<double>(0.1f)` i istu vrednost kao gfortran (`0.1` je `REAL(4)`).
   *Odbačeno:* niz `if` uslova u `DeclEmitter`-u (teško se čita i lako omaši par); tabela u `CodeGen/` (Semantics bi zavisio od CodeGen-a, a radi pre njega).
   *Otvoreno:* `SemanticAnalyzer.AssignCompatible` treba da koristi `TypeConversions.IsAllowed`, i za dodelu i za inicijalizator u deklaraciji. Sada ne proverava inicijalizator i odbija integer ↔ logical u dodeli (`ok = i`).

7. **`LossyConversion` (F2C4001, Warning) samo za `LossyCast`, tj. real/double → integer.** Prijavljuje se kad cast odseca decimale (`integer :: i = 2.7` → `2`). Konverzija double → real se ne prijavljuje.
   *Zašto:* odsecanje menja vrednost na način koji korisnik lako previdi, a izlaz je i dalje isti kao u gfortranu, pa je upozorenje dovoljno (ne blokira generisanje). Double → real gubi samo preciznost, a upozorenje na svaki `real :: x = 1.0d0` bi bilo šum.
   *Odbačeno:* upozorenje i za double → real.

8. **Integer ↔ logical je dozvoljen (`Implicit`), bez cast-a i bez upozorenja.** `logical :: ok = 2` → `bool ok = 2;`, `integer :: i = .true.` → `int i = true;`.
   *Zašto:* to nije standardni Fortran, ali ga gfortran prihvata (uz "Extension: Conversion from INTEGER(4) to LOGICAL(4)"), a cilj je isti izlaz kao gfortran. Broj ≠ 0 je `.true.`, a `.true.` je 1, i C++ konvertuje `int` ↔ `bool` isto, pa cast ništa ne dodaje.
   *Odbačeno:* `static_cast<bool>`/`static_cast<int>` (ispravno, ali višak koda u izlazu); odbijanje kao greška (gfortran ga prihvata, pa bi kod koji radi bio odbijen).

## 2026-12-03: Kontrola toka u CodeGen-u (`StmtEmitter`, #15)

Ovo su pravila koja prevod mora da poštuje, a ne izbor oblika C++ koda. Oblik bira onaj ko implementira, a testovi proveravaju ponašanje kroz E2E (`EndToEnd/Phase1SamplesTests`, `Phase1Samples.DoLoopCases`). Svaki slučaj je proveren sa gfortranom 14.2.

1. **`DO var = start, kraj[, korak]`**:
   - Broj prolaza za `INTEGER` promenljivu se računa jednom, pre prvog prolaza: `max((kraj - start + korak) / korak, 0)`. Za `REAL` ova formula ne važi (#5). Izmena promenljive iz granice u telu (`do i = 1, n` pa `n = 0`) ne menja broj prolaza.
   - Smer se zna tek u toku rada: korak može biti promenljiva (`k = -2`, `do i = 6, 1, k` ide `6 4 2`), pa prevod ne sme da bira `<=` ili `>=` po obliku literala.
   - Posle petlje promenljiva ima vrednost `start + broj_prolaza * korak`: `do i = 10, 1, -3` ostavlja `-2`, `do i = 1, 10, 4` ostavlja `13` (ne `kraj + korak`), a prazna petlja (`do i = 5, 1`, `do i = 1, 5, -1`) ostavlja `start`.
   - `EXIT` ostavlja promenljivu na vrednosti prolaza u kom je izašao. `CYCLE` preskače ostatak tela, ali petlja i dalje napreduje: prevod koji pomera promenljivu na kraju tela ne sme da dozvoli da ga `continue` preskoči.
   - Prekoračenje (`do i = 2147483646, 2147483647`) se ne testira: poslednje povećanje `i` je prekoračenje i u Fortranu, a binarni fajl iz gfortrana 14.2 (`-g`) se tu vrti beskonačno.

2. **`EXIT` je `break`, `CYCLE` je `continue`** (bez imena, deluju na najbližu petlju). **`CONTINUE` ne radi ništa** i ne sme da postane C++ `continue`, koji bi preskočio ostatak tela.

3. **Stavka `PRINT`-a koja je logički izraz ili poređenje mora da ostane jedna vrednost.** U C++-u su `&&`, `||`, `==`, `!=`, `<`, `<=`, `>`, `>=` slabiji od `<<`, pa `Print() << p && q` znači `(Print() << p) && q` i ne kompajlira se. Zato `StmtEmitter` takvu stavku stavlja u zagrade: `Print() << (p && q);`. Zagrade se ne dodaju u `ExprEmitter`-u, jer bi se tada pojavile i gde ne trebaju (`if ((x > 10))`, `((x > 3)) && ...`). Aritmetika, `.not.` i pozivi (`ipow`, `concat`) su jači od `<<`, pa im zagrade ne trebaju.

4. **Oblik koji unit testovi očekuju** (`StmtEmitterTests`): blok otvara `CppWriter.OpenBlock`, pa je `{` u novom redu; `IF / ELSE IF / ELSE` je jedan lanac `if (...)`, `else if (...)`, `else`; jednolinijski IF je isti `if` sa blokom; `DO WHILE (c)` je `while (c)`; `DO` bez kontrole (ugovor #13) je `while (true)`; prazno telo daje prazan blok. Oblik `DO` petlje unit testovi ne propisuju.

5. **`REAL` u `DO` petlji se podržava, ne odbija.** U Fortranu je izbačeno iz standarda, ali ga gfortran prihvata (uz "Deleted feature"), ima ga u legacy kodu, a `SemanticAnalyzer` ga već propušta.
   - **`REAL` granice i korak uz `INTEGER` promenljivu** se pre petlje pretvaraju u tip promenljive odsecanjem, kao vrednost u dodeli (`EmitConverted`, uz F2C4001): korak `2.7` je `2`, a `do i = 1.9, 4.9` je `do i = 1, 4`.
   - **`REAL` ili `DOUBLE PRECISION` promenljiva petlje** se prevodi preko broja prolaza, računatog u tipu promenljive, sa celobrojnim brojačem; promenljiva se samo povećava za korak (#51, oblik u „2026-12-09: `DO` petlja sa `REAL` promenljivom”). Oblik sa uslovom `x <= kraj` gomila grešku zaokruživanja: `do x = 0.0, 1.0, 0.1` u gfortranu ima 11 prolaza (`x = 1.10000014`), a takav `for` 10 (`x = 1.00000012`).
   - **Broj prolaza za `REAL`** gfortran računa kao `(unsigned long)((kraj - start) / korak) + 1`, u tipu promenljive, a praznu petlju prepoznaje poređenjem `korak > 0 ? kraj < start : kraj > start`. Formula iz #1 važi samo za `INTEGER`: za `REAL` ne poklapa se sa gfortranom (npr. `-2.0, -1.2, 0.1` ima 8 prolaza u gfortranu).
   *Odbačeno:* odbijanje u analizatoru (legacy kod ne bi mogao da se prevede); `for` sa uslovom (pogrešan broj prolaza).

Otvoreno:

- **`mod` u `04_do` i `05_do_while`**: rešeno u odeljku „2026-12-05: Intrinsici“ (opšti mehanizam, `IntrinsicCall`, u fazi 1 samo `mod`). Implementacija je u #50.
- **Imenovane petlje** su van opsega #15. `AstBuilder` uvek postavlja `ConstructName = null`, pa CodeGen ime trenutno ne može da dobije. Ako se to promeni, `EXIT ime` ka spoljnoj petlji ne sme tiho da postane `break`.

## 2026-12-03: CLI (`Fortran2Cpp.Cli`, #39)

1. **Izlazni kodovi alata:**

   | kod | značenje |
   |---|---|
   | `0` | uspeh: kod `convert` prevod je upisan, a kod `verify` su svi ulazi `Match` |
   | `1` | loša upotreba (nepoznata komanda ili opcija, argument fali), ulaz (Fortran ili C++ fajl, folder ulaza) ne postoji ili ne može da se pročita, izlazni folder ne može da se upiše, fali alat (`gfortran`, `g++`) ili runtime (`f2c/`) pored alata |
   | `2` | greška prevoda: `CanGenerate` je `false` (`Error` ili `Unsupported`, uključujući internu grešku F2C9001). Samo `convert`; `verify` ne prevodi (#9), pa ne vraća 2 |
   | `3` | `Mismatch` ili `RunFailed` |
   | `4` | `BuildFailed` |
   | `5` | `Timeout` |

   Kad `verify` ima više ulaza, alat vraća najveći kod među njima.
   *Zašto:* System.CommandLine za neispravne argumente sam vraća 1, pa je 1 rezervisan za upotrebu, a greška prevoda dobija svoj kod. Poseban kod za svaku vrstu neuspeha omogućava skripti da razlikuje "prevod ne valja" od "build ne prolazi" bez čitanja izlaza.
   *Odbačeno:* 1 za grešku prevoda (sukob sa kodom System.CommandLine-a); jedan kod za sve neuspehe verifikacije.
   *Zamenjeno (2026-12-09, `convert` sa proverom #3):* `convert` sada podrazumevano i proverava prevod, pa kod 0 znači i da su svi ulazi `Match`, a posle uspešnog prevoda može da vrati i 3, 4 ili 5. Kod 2 i dalje vraća samo `convert`.

2. **`-o <folder>` je folder generisanog projekta.** `convert` u njega upisuje `<ime uzorka>.cpp` i kopiju runtime-a (`f2c/`), a kasnije i `CMakeLists.txt` (#52). Bez `-o` samo C++ ide na stdout, a runtime se ne kopira. Dijagnostike i poruke alata uvek idu na stderr.
   *Zašto:* bez `-o` stdout ostaje čist C++, pa radi brz pregled i preusmeravanje (`convert x.f90 > x.cpp`); kad je potreban projekat koji se build-uje, zadaje se folder.
   *Odbačeno:* podrazumevani folder (`out/<ime uzorka>/`) bez `-o` (nema brzog pregleda); `-o` kao putanja do jednog `.cpp` fajla (runtime nema gde da se kopira).
   *Zamenjeno (2026-12-09, „Build generisanog projekta bez CMake-a”):* `CMakeLists.txt` se ne upisuje; u `-o` su samo `<ime uzorka>.cpp` i `f2c/`.

3. **Generisani fajl je `<ime uzorka>.cpp`.** Ime uzorka se određuje kao u Verifier-u (Verifikacija #9): ime `.f90` fajla bez ekstenzije, a za `main.f90` ime njegovog foldera (`14_zbir/main.f90` → `14_zbir.cpp`).
   *Odbačeno:* uvek `main.cpp` (svi prevodi bi imali isto ime, pa se lako pomešaju).

4. **Runtime se kopira pored izvršnog fajla alata** pri build-u CLI projekta (`f2c/` u izlaznom folderu build-a), a alat ga traži u odnosu na svoju lokaciju, ne u odnosu na trenutni folder.
   *Zašto:* alat mora da radi i kad se pokrene van korena repoa, a lokacija izvršnog fajla je poznata uvek; trenutni folder nije.
   *Odbačeno:* traženje `runtime/f2c` naviše od trenutnog foldera (radi samo unutar repoa).

5. **Fortran ulaz je putanja do `.f90` fajla ili do foldera uzorka (`main.f90` + `inputs/`),** i za `convert` i za prvi argument `verify`-a. `verify` bira ulaze (stdin) ovim redom:
   1. `--inputs <folder>`, ako je zadat: svaki `.txt` u njemu je jedan stdin. Ima prednost nad `inputs/` uzorka.
   2. Ako je ulaz folder uzorka: njegov `inputs/` (Samples #2, #6).
   3. Inače: jedno pokretanje sa praznim stdin-om.

   Prazan folder ulaza znači jedno pokretanje sa praznim stdin-om (Samples #6). `--inputs` koji ne postoji je greška upotrebe (kod 1).
   *Zašto:* folder sa `inputs/` je konvencija naših uzoraka; u praksi korisnik daje putanju do `.f90` fajla iz postojećeg koda, a ulaze (ako ih ima) zadaje sam preko `--inputs`.
   *Odbačeno:* samo `--inputs`, bez traženja `inputs/` u folderu uzorka (za svaki naš uzorak bi trebalo pisati putanju dvaput).

6. **Alati se proveravaju pre pokretanja `Verifier`-a**, preko PATH-a: `gfortran` i `g++` (i `cmake`, kad build pređe na CMake, #52). Ako neki fali, alat ispisuje koji i vraća 1, bez stack trace-a.
   *Zašto:* `CompilerRunner` danas pretvara `Win32Exception` u F2C5001/F2C5002 sa porukom sistema, što izgleda kao greška u kompajliranju, a ne kao alat koji nije instaliran.
   *Zamenjeno (2026-12-09, „Build generisanog projekta bez CMake-a”):* `cmake` se ne proverava; build ostaje direktan `g++` poziv.

7. **`verify` piše izvršne fajlove u privremeni folder i nema `-o`.** Fortran i C++ program se kompajliraju u novi folder pod sistemskim privremenim folderom (`Path.GetTempPath()`), poseban za svako pokretanje. Zadati `.cpp` ostaje gde jeste i ne kopira se. Kao runtime (`-I` za g++) se prosleđuje folder pored alata koji sadrži `f2c/` (#4), pa se kompajlira i `.cpp` pored kog nema `f2c/`. Kad su svi ulazi `Match`, privremeni folder se briše na kraju. Kad nešto ne prođe, folder ostaje, a njegova putanja se ispisuje na stderr.
   *Zašto:* `verify` proverava, a ne pravi fajlove za korisnika, pa ne treba da ostavlja ništa u radnom folderu ni pored ulaza. Izvršni fajlovi koji ostanu posle neuspeha mogu da se pokrenu i pogledaju, kao što Verifikacija #9 i predviđa.
   *Odbačeno:* `-o` za `verify` (nema šta da se upiše osim izvršnih fajlova); brisanje uvek (posle neuspeha nema šta da se pogleda); nikad brisanje (privremeni folder raste sa svakim pokretanjem).

8. **`verify --timeout <ms>`** zadaje koliko najduže sme da radi jedno pokretanje programa (i Fortran i C++, za svaki ulaz). Podrazumevano je 10 000 ms (10 s), a najmanje 1 000 ms; manja vrednost je greška upotrebe (kod 1). Kompajliranje nema timeout (`Verifier` ga primenjuje samo na pokretanje).
   *Zašto:* program sa beskonačnom petljom ili `READ`-om koji čeka ulaz bi inače zaustavio `verify` zauvek, a 10 s je dovoljno za sve uzorke (isto koriste `VerifierTests`). Donja granica sprečava timeout koji bi oborio i ispravan program samo zbog pokretanja procesa.
   *Odbačeno:* fiksan timeout bez opcije (spori, ali ispravni programi ne bi mogli da se provere).

9. **`verify <fortran> <cpp>` samo proverava, ne prevodi.** Oba argumenta su obavezna: Fortran ulaz (#5) i C++ fajl koji se proverava. C++ fajl mora da postoji i da ima ekstenziju `.cpp`, `.cc` ili `.cxx` (velika i mala slova se razlikuju); inače je to greška upotrebe (kod 1). Komanda pokreće `Verifier` nad tim parom i ispisuje izveštaj; prevod pravi samo `convert`.
   *Zašto:* proverava se prevod koji korisnik ima (iz `convert -o` ili ručno popravljen), a ne nov prevod koji bi se posle bacio. Kad dođe prevod celog codebase-a, ništa se ne prevodi dvaput. Komande imaju po jedan posao (`convert` pravi prevod, `verify` ga proverava), a `verify` može da se testira i namerno pokvarenim `.cpp`-om (kodovi 3, 4 i 5).
   *Zašto ekstenzija:* zamenjen redosled argumenata (`verify x.cpp x.f90`) ili pogrešan fajl daje jasnu poruku odmah, umesto greške kompajliranja (`BuildFailed`).
   *Odbačeno:* `verify <fortran>` koji sam prevodi u privremeni folder pa proverava (prethodna verzija ovog odeljka): proverava svoj prevod umesto korisnikovog i baca ga posle provere.
   *Otvoreno:* `convert --verify` (prevod i provera u jednom koraku) može da se doda kasnije, kao poziv istog toka provere.
   *Zamenjeno (2026-12-09, `convert` sa proverom #1):* `convert` proverava podrazumevano, a `--no-verify` preskače proveru. `verify` ostaje kakav je.

## 2026-12-04: Obim za poslednju nedelju

Dogovoreno sa mentorima posle prezentacije.

1. **Prevodi se jedan fajl, u planiranom podskupu Fortrana 90.** Taj podskup se završava (popravke u front-end-u i preostale naredbe u CodeGen-u).
2. **Ispada iz plana:**
   - više fajlova: `MODULE`, `USE`, `INCLUDE`, eksterne procedure u drugim fajlovima, generisanje `.hpp` fajlova;
   - pretprocesiranje (`IncludeResolver`, fixed-form);
   - novine iz verzija posle Fortrana 90/95 (2003 i kasnije) i stari format Fortrana 77.
3. **Prioritet posle završenog podskupa:** čitljiviji generisani kod, prvo deterministički u CodeGen-u („Čitljiviji generisani kod”), pa AI model koji predlaže imena.

*Zašto:* ne stiže se i više fajlova i čitljiv kod, a mentorima je izgled generisanog koda važniji. Manji podskup koji radi i daje čitljiv kod vredi više od šireg koji je polovičan.
*Odbačeno:* više fajlova preko AI modela (i dalje trebaju `.hpp` fajlovi i build koji radi, a model ne bi ubrzao razvoj, samo bi dodao nesigurnost u prevod).
*Posledica:* planovi za nedelju 2 u README-u i CONTRIBUTING-u (`ModuleGraph`, `IncludeResolver`, oznaka `[2]`) više ne važe.

## 2026-12-04: Čitljiviji generisani kod (CodeGen)

Posle prezentacije mentorima: generisani C++ je tačan, ali ne liči na kod koji bi čovek napisao. Najviše smetaju anonimni `namespace` sa promenljivama programa i blok `{ }` sa `_step` i `_stop` oko svake `DO` petlje. Ovo se rešava deterministički, u CodeGen-u. Pravila iz „Kontrola toka u CodeGen-u” (broj prolaza, vrednost promenljive posle petlje, `EXIT`, `CYCLE`) i dalje važe; menja se samo oblik koda.

1. **Promenljive programa su lokalne u `int main()`, bez anonimnog `namespace`-a. Interne procedure dobijaju host promenljive koje koriste kao parametre po referenci.** Zamenjuje ugovor #12 i „Deklaracije u CodeGen-u” #4 i #5.
   - Parametri za host promenljive idu posle parametara iz Fortran potpisa, istim redom kao u `UnitSymbol.Variables` programa.
   - Procedura dobija i host promenljive koje koriste procedure koje ona poziva (tranzitivno), jer im ih ona prosleđuje. Skup se računa iz `SemanticModel`-a.
   - Inicijalizacija na nulu ostaje eksplicitna (`int i = 0;`), jer C++ ne nulira lokalne promenljive sam.

   *Zašto:* tok podataka se vidi iz potpisa funkcije, a promenljive su tamo gde ih čitalac očekuje. `main` se izvršava jednom, pa lokalne promenljive daju istu semantiku kao implicitni `SAVE`. Nizovi su u `Array`-u, čiji su elementi na heap-u (`std::vector`), pa veliki niz kao lokalna promenljiva ne puni stek.
   *Odbačeno:* anonimni `namespace` (ranija odluka: ispravno, ali ne liči na C++ i krije odakle procedura dobija vrednosti); interne procedure kao lambde u `main`-u (rekurzija i međusobni pozivi traže pravi redosled definicija).

2. **`DO` petlja dobija privremene promenljive za kraj i korak samo kad su potrebne.** U ostalim slučajevima izraz ide direktno u `for`, bez bloka `{ }` oko petlje.
   - **Korak** koji je literal ili imenovana konstanta (`PARAMETER`) ima poznat znak, pa se uslov piše sa `<=` (pozitivan) ili `>=` (negativan), bez ternarnog izraza. Promenljiv korak i dalje traži proveru znaka u toku rada (Kontrola toka #1).
   - **Kraj** ide direktno u uslov ako je literal, konstanta ili izraz čije vrednosti telo ne može da promeni:
     - ne sadrži promenljivu petlje;
     - ne sadrži poziv funkcije;
     - nijedna njegova promenljiva se u telu ne menja: dodelom, `READ`-om, kao argument poziva ili kao host promenljiva procedure koja se poziva (#1).

     Ako ijedan uslov ne važi, kraj se računa jednom, u privremenu promenljivu.
   - **Privremene promenljive** imena bira CodeGen. Kad postoje, ostaje blok oko petlje.

   *Zašto:* većina petlji ima literal ili promenljivu koja se u telu ne menja, pa privremena promenljiva samo ponavlja vrednost. Broj prolaza je isti, jer se kraj ne može promeniti dok petlja radi.
   *Odbačeno:* privremene promenljive uvek (sadašnji oblik, tačan ali težak za čitanje).
   *Otvoreno:* kako da se zovu privremene promenljive i da li blok može da se ukloni i kad one postoje (npr. jedinstvenim imenom po petlji). Imena može kasnije da predloži i AI.
   *Rešeno (2026-12-09, Imena iz `CppNameMap` u CodeGen-u #3 i #4):* `i_stop`, `i_step`, `x_n`, jedinstveni u jedinici, pa bloka nema.

3. **Nizovi ostaju `f2c::Array`.** Ne prevode se u `int[]` ni `std::array`, a indeksi se ne pomeraju na 0.
   *Zašto:* `Array` pokriva donje granice različite od 1, ispis celog niza i preseke (`v(2:4)`), raspored po kolonama i nizove kao argumente. Pomeranje indeksa daje `v[i - 1]` na svakom pristupu, a pomeranje cele petlje na 0 traži analizu svih upotreba promenljive petlje i njene vrednosti posle petlje. To je skupo i rizično za kraj prakse.
   *Odbačeno:* nativni nizovi sa indeksom od 0.

4. **Intrinsike čije je ponašanje isto kao u C++-u prevode se direktno u C++, bez runtime funkcije:** `mod` za `INTEGER` je `%`, a za realne `std::fmod` (oba imaju znak deljenika, kao Fortran); `abs`, `sqrt` i slične idu u `std::` funkcije. Runtime funkcija se koristi samo kad C++ nema isto ponašanje (npr. `ipow`, jer `std::pow` računa u `double`). Rešava otvoreno pitanje o `mod`-u iz „Kontrola toka u CodeGen-u”.
   - `%` je iste jačine kao `*` i `/`, pa `x * mod(a, b)` mora da postane `x * (a % b)`, a ne `x * a % b`, što bi bilo `(x * a) % b`.

   *Zašto:* `a % b` se čita kao C++, a gfortran daje isti rezultat, pa verifikacija prolazi bez posebnog koda u runtime-u.

## 2026-12-05: Ispis dijagnostika i izveštaja

Status: **otvoreno**, dogovoren pravac, a ne implementacija. Mentori su predložili da korisnik dobije čitljiviji ispis, a ne samo spisak dijagnostika i izveštaj verifikacije, npr. tekst koji sredi AI.

1. **Prvo deterministički ispis**, bez modela:
   - isečak Fortran koda iz `SourceSpan`-a, sa `^` ispod mesta greške;
   - objašnjenje po šifri dijagnostike, iz ručno napisane tabele (npr. za `GOTO`: kako se prepiše kao `DO` sa `EXIT`);
   - sažetak na kraju (broj grešaka i upozorenja; za `verify` koliko ulaza je prošlo i gde je prva razlika);
   - boje i grupisanje (Spectre.Console je već u CLI projektu).
2. **AI objašnjenje samo uz opciju** (npr. `--explain`), u istom opcionom AI projektu kao predlozi imena. Model dobija strukturirane dijagnostike ili izveštaj i isečak koda, a vraća objašnjenje u kontekstu korisnikovog koda: zašto nešto nije podržano, kako da se Fortran prepiše u podržani skup, šta je zajedničko ulazima koji padaju.
3. **AI tekst samo dopunjuje ispis:**
   - originalne dijagnostike i izlazni kod alata se ne menjaju, jer od njih zavise skripte i CI;
   - AI tekst ide na stderr, posle originalnog ispisa, i jasno je označen;
   - kad model nije dostupan, alat radi kao bez opcije i to kaže u jednoj poruci.
4. **Testovi** proveravaju ono oko modela (šta model dobija, da se izlazni kod ne menja, rad bez modela), uz lažni `IChatClient`. Sam AI tekst se ne proverava snapshot-om, jer nije isti pri svakom pokretanju.

*Zašto:* deterministički deo daje najveći deo vrednosti i uvek je tačan. Model dodaje ono što tabela ne može (objašnjenje za konkretan kod), ali može da pogreši liniju ili uzrok, pa ne sme da zameni originalni ispis.
*Odbačeno:* AI tekst umesto originalnih dijagnostika (izmišljen uzrok ili pogrešna linija ne bi mogli da se prepoznaju, a ispis više ne bi bio stabilan za skripte).
*Otvoreno:* ime opcije za AI objašnjenje (ne sme da bude `--explain`, da se ne meša sa komandom `explain`).
*Zamenjeno (2026-12-09, „Čitljiv ispis i `explain` (#79)”):* deo 1 (deterministički ispis) je rešen tamo. Delovi 2–4 ostaju otvoreni.
## 2026-12-05: `DO` petlja bez bloka i kad postoje privremene promenljive

Dopuna odluke „Čitljiviji generisani kod” #2 (2026-12-04) i odgovor na njeno otvoreno pitanje o bloku oko petlje. Kad su privremene promenljive potrebne (telo menja kraj ili korak), blok `{ }` oko petlje se uklanja:

1. **Promenljiva petlje se postavlja pre `for`-a, a `_step` i `_stop` se deklarišu u for-init:**
   ```cpp
   i = 1;
   for (int _stop = n; i <= _stop; i++)
   ```
   Kad trebaju obe, idu u istu deklaraciju, korak pa kraj: `for (int _step = k, _stop = n; ...)`. Oblici bez privremenih promenljivih se ne menjaju.
2. **Izuzetak: kraj ili korak čita promenljivu petlje** (`do i = 1, i + 5`). Fortran ih računa sa starom vrednošću, pre nego što postavi `i = start`, pa se privremene promenljive računaju u bloku pre `for`-a, kao ranije:
   ```cpp
   {
       int _stop = i + 5;
       for (i = 1; i <= _stop; i++)
   ```
   *Zamenjeno (2026-12-09, Imena iz `CppNameMap` u CodeGen-u #4):* privremena promenljiva se i dalje računa pre `for`-a, ali bez bloka, jer joj je ime jedinstveno u jedinici (`int i_stop = i + 5;`).

*Zašto:* privremene promenljive i dalje žive samo u petlji (for-init ih ograničava kao i blok), broj prolaza i vrednost posle petlje su isti, a kod nema dodatni nivo uvlačenja. U izuzetku bi `i = 1` pre `for`-a promenio vrednost od koje se računa kraj (gfortran za `i = 3` i `do i = 1, i + 5` ima 8 prolaza, a takav prevod 6).
*Odbačeno:* blok uvek kad postoje privremene promenljive (prethodni oblik); for-init i za izuzetak (pogrešan broj prolaza).
*Otvoreno:* imena `_step` i `_stop` (i dalje, kao u #2). *Rešeno (2026-12-09, Imena iz `CppNameMap` u CodeGen-u #3):* `i_step` i `i_stop`.

## 2026-12-05: Intrinsici (`Semantics/Intrinsics`, `ExprEmitter`, #50)

1. **Analizator označava intrinsik kao `IntrinsicCall`**, a ne kao `FunctionCall` bez simbola. Ime se razrešava ovim redom: promenljiva, funkcija iz fajla (`FunctionCall`), intrinsik, nepoznato ime. Za `IntrinsicCall` nema simbola (`GetSymbol` vraća `null`), a tip rezultata je u `GetType` kao i za svaki izraz.
   *Zašto:* CodeGen ne treba da pogađa da je poziv bez simbola intrinsik. Jedna vrednost u enumu to kaže jasno.
   *Odbačeno:* `FunctionCall` bez simbola (tiha konvencija koja se lako pokvari).
   *Zamenjeno (2026-12-09, Intrinsici u CodeGen-u #5):* redosled je promenljiva, interna funkcija, intrinsik, eksterna funkcija. Ostalo važi.

2. **Mehanizam je opšti, a faza 1 podržava samo `mod`.** Spisak intrinsika je tabela u `Semantics/Intrinsics.cs` (ime, broj argumenata, pravilo za tip rezultata). Intrinsik koji je u tabeli, a faza 1 ga ne podržava (`sqrt`, `abs`, `max`...), prijavljuje se kao `F2C3001` (Unsupported), pa nikad ne stiže do CodeGen-a. Tipovi argumenata se promovišu jednom funkcijom `SemanticAnalyzer.Promote` (odluka 11 iz 2026-11-25).
   *Zašto:* runtime ih još nema, a plan ih predviđa za nedelju 3. Dodavanje novog intrinsika je jedan red u tabeli i jedan emiter, bez izmene toka.
   *Odbačeno:* ugrađen `mod` u `ExprEmitter` (svaki novi intrinsik traži izmenu analizatora i switch-a u emiteru).
   *Zamenjeno (2026-12-08, Intrinsici u CodeGen-u):* podržani su svi intrinsici iz tabele. Mehanizam (tabela u analizatoru, tabela emitera u CodeGen-u) ostaje.

3. **CodeGen ima tabelu emitera po imenu intrinsika.** `mod` je `(a % b)` za cele brojeve i `std::fmod(a, b)` za realne. Fortran `MOD` ima znak deljenika, isto kao C++ `%` i `fmod`, pa se rezultat poklapa. Argumenti se pretvaraju u promovisani tip istim mehanizmom kao pri dodeli (odluka 11, `static_cast` samo kad se tipovi razlikuju). Ime koje analizator označi kao `IntrinsicCall`, a emiter ga nema u tabeli, ide u `DiagnosticBag` kao `F2C4002`, bez izuzetka.

Otvoreno:

- Deljenje nulom (`mod(i, 0)`): gfortran prekida program, a u C++-u je ponašanje nedefinisano. Ne testira se u fazi 1.
- Mešani tipovi argumenata (`mod(5, 2.0)`, `max(1, 2.0d0)`): gfortran ih odbija, a analizator ih sada promoviše. Provera argumenata ide u nedelju 3. *Rešeno (2026-12-08, Intrinsici u CodeGen-u #1).*

## 2026-12-07: Nizovi u CodeGen-u (#16)

Dopuna odluka o runtime-u (2026-11-27, #2) i „Čitljiviji generisani kod” #3: nizovi su `Array<T, Rank>`, a ovde je oblik koji CodeGen piše.

1. **Deklaracija.** Kad su sve donje granice 1, piše se kratak oblik sa gornjim granicama; kad bar jedna nije 1, `Bounds` za sve dimenzije:
   ```cpp
   Array<int, 1> v(5);                                      // integer :: v(5)
   Array<double, 2> m(2, 3);                                // real(8) :: m(2, 3)
   Array<double, 1> a({Bounds(0, 2)});                      // real(8) :: a(0:2)
   Array<int, 2> g({Bounds(1, 2), Bounds(-1, 1)});          // integer :: g(2, -1:1)
   Array<int, 1> z({Bounds(1, 3)}, 0);                      // integer :: z(3) = 0
   Array<int, 1> k({Bounds(1, 3)}, {1, 2, 3});              // integer :: k(3) = [1, 2, 3]
   Array<FixedString, 1> names({Bounds(1, 2)}, FixedString(3));
   ```
   - Granice su izrazi iz modela (literal, `PARAMETER`, izraz) i prevode se kao svaki izraz.
   - Skalarni inicijalizator je početna vrednost svih elemenata, ide u `Bounds` obliku (kratak oblik nema mesto za nju) i konvertuje se u tip elementa kao kod skalara („Deklaracije u CodeGen-u” #6–#8).
   - Niz stringova uvek ima `Bounds` oblik, jer svaki element mora da zna svoju dužinu.
   - Niz bez inicijalizatora ne dobija početnu vrednost u kodu: `Array` brojeve nulira sam, a `LOGICAL` postavlja na `false`.
   - Konstruktor niza (`[1, 2, 3]` ili `(/ 1, 2, 3 /)`) kao inicijalizator niza ranga 1 ide u `Bounds` obliku, sa spiskom vrednosti. Svaka vrednost se konvertuje u tip elementa kao kod skalara, a `LossyCast` daje F2C4001 po vrednosti. Izuzetak od tabele konverzija: integer vrednost u `LOGICAL` nizu se piše sa `static_cast<bool>`, jer je `{2}` za `bool` u C++ listi „narrowing” i ne kompajlira se.
   - U nizu stringova svaka vrednost postaje `FixedString(dužina niza, vrednost)`, pa se dopunjava ili odseca na dužinu niza, a ne zadržava dužinu literala.
   - `Array` za to ima konstruktor sa granicama i `std::initializer_list`. Broj vrednosti koji se ne poklapa sa veličinom niza u Debug build-u prekida program, kao indeks van granica (runtime #5).
   - Ostaje F2C4002: niz kao `PARAMETER`, inicijalizator koji je niz a nije konstruktor, niz kao vrednost unutar konstruktora i konstruktor u dodeli (`v = [1, 2, 3]`, dodela celom nizu). Implied-do (`(/ (i, i = 1, 5) /)`) parser ne poznaje, pa daje F2C1001.

   *Zašto:* kratak oblik se čita kao Fortran deklaracija, a `Bounds` za sve dimenzije izbegava mešanje dva zapisa u istoj deklaraciji (`Array` takav konstruktor i nema).
   *Odbačeno:* uvek `Bounds` (duže za najčešći slučaj).

2. **Sekcije nizova (`v(2:4)`) se ne podržavaju.** Analizator ih prijavljuje kao F2C3003 (`UnsupportedArrayShape`), pa ne stižu do CodeGen-a (`samples/negative/array_section.f90`). Podrška je ostavljena za kasnije (#63).
   *Zašto:* runtime nema sekcije, a pogled na deo niza ili kopija traže svoju odluku (donja granica, prazna sekcija, negativan korak).

3. **Operacije nad celim nizom daju F2C4002:** dodela celom nizu (`v = 0`, `v = w`) i niz kao operand u izrazu (`v + 1`, `-v`, `mod(v, 2)`). Ceo niz sme da bude stavka `PRINT`-a i cilj `READ`-a, jer to radi runtime.
   *Zašto:* `v = w` bi se u C++-u prevelo i radilo drugačije: podrazumevana dodela `Array`-a kopira i granice od `w`, dok Fortran zadržava granice od `v` i kopira samo elemente. `v = 0` i `v + 1` se ne bi ni kompajlirali.
   *Odbačeno:* `v.fill(0)` za `v = 0` (poseban slučaj van obima #16).

*Otvoreno:* analizator ne proverava da li broj vrednosti u konstruktoru odgovara veličini niza. gfortran takav program ne kompajlira, a `convert` ga prevodi i greška se vidi tek pri pokretanju.

## 2026-12-08: Potprogrami i funkcije u CodeGen-u (#17)

1. **Redosled izlaza:** zaglavlje, prototipovi svih procedura (eksternih i internih, redom iz izvora), njihove definicije, pa `int main()`.
   *Zašto:* međusobni pozivi i rekurzija rade bez obzira na redosled u Fortranu.
   *Odbačeno:* sortiranje definicija po pozivima (ne rešava cikluse).

2. **Potpis.** Potprogram je `void`, a funkcija vraća tip rezultata. Dummy argument je `T&`, a za `INTENT(IN)` `const T&`; string je `FixedString&`, niz `Array<T, Rank>&`. Rezultat funkcije je lokalna promenljiva (ime funkcije ili ime iz `RESULT`), inicijalizovana na nulu, sa `return` na kraju tela, osim kad se telo već završava sa `RETURN`.
   *Odbačeno:* prosleđivanje `INTENT(IN)` skalara po vrednosti (potpis zavisi od tipa, a menja ponašanje kad se argument i host promenljiva preklapaju).

3. **Host promenljive** („Čitljiviji generisani kod” #1) računa `HostVariableAnalyzer`. Konstanta programa (`PARAMETER`) je u tom spisku kao i promenljiva, ali kao `const T&`; lokalna konstanta procedure koja od nje zavisi je zato `const`, a ne `constexpr`. Kad procedura ima svoju promenljivu istog imena, a host promenljivu samo prosleđuje dalje, taj parametar se zove `ime_host`.

4. **Argument koji nije promenljiva** (literal, izraz, `(x)`, `PARAMETER`) za parametar bez `INTENT`-a piše se kao `Temporary(vrednost)` (`runtime/f2c/args.hpp`). Za `INTENT(IN)` ide direktno, osim `(x)`, koji ostaje kopija.
   *Zašto:* C++ ne vezuje privremenu vrednost za `T&`, a pomoćna promenljiva pre naredbe ne radi u uslovu `DO WHILE` i `ELSE IF`, koji se računaju više puta ili samo ponekad.
   *Odbačeno:* privremene promenljive pre naredbe.

   - `INTENT(IN)` promenljiva prosleđena parametru bez `INTENT`-a piše se sa `const_cast`, jer gfortran prosleđuje istu promenljivu.
   - Za `INTENT(OUT)` i `INTENT(INOUT)` argument koji ne sme da se menja daje F2C4002 (gfortran to ne kompajlira, a analizator još ne proverava).
   - Tipovi argumenta i parametra se uvek slažu, jer analizator razliku odbija (F2C2006), pa CodeGen nema `static_cast` za argumente; nesaglasnost je izuzetak.
   - Potprogram koji menja dummy vezan za literal nije ispravan Fortran (gfortran se tada ruši), a prevod menja privremenu kopiju.

5. **String argumenti.** Literal i `//` se pakuju u `FixedString(dužina, vrednost)`, sa dužinom parametra ili, za `len=*`, vrednosti (u bajtovima, kao gfortran). F2C4002 daju: promenljiva čija dužina nije jednaka fiksnoj dužini parametra, vrednost kraća od parametra i parametar čija dužina nije broj ni `*`.
   *Zašto:* `FixedString&` nosi dužinu argumenta, pa bi procedura videla više ili manje znakova nego u Fortranu.
   - Dužina `character`-a može da bude svaki konstantan celobrojni izraz (`len=n`, `len=2*n`); analizator je računa, a negativna postaje 0. Dužina koja nije konstanta daje F2C3002, a konstanta koja nije ceo broj F2C2006. `len=*` na lokalnoj promenljivoj takođe daje F2C2006.

6. **`SAVE`.** Lokalna promenljiva procedure sa inicijalizatorom (`VariableSymbol.IsSaved`) je `static`. Atribut i naredba `SAVE` nisu podržani (F2C3001), sada i u internim procedurama.

7. **Deklaracija tipa funkcije** (`integer :: kvadrat` uz eksternu funkciju `kvadrat` koja se poziva) ne daje promenljivu, jer bi u C++-u zaklonila funkciju.

8. **Ostaje F2C4002:** funkcija koja vraća niz, rezultat `character` bez dužine zadate brojem, interna i eksterna procedura sa istim imenom.

9. **Dummy niz je pogled, `ArrayView<T, Rank>`** (`runtime/f2c/array.hpp`), a za `INTENT(IN)` `ArrayView<const T, Rank>`. Ide po vrednosti, ne poseduje elemente (upis menja stvarni argument), a granice dobija u telu, redom deklarisanja:
   ```cpp
   void s(ArrayView<int, 1> a, const int& n)
   {
       a.setBounds({Bounds(1, n)});
   ```
   Zamenjuje `Array<T, Rank>&` iz issue-a #17. Lokalni nizovi i host nizovi ostaju `Array` (host niz je `Array<T, Rank>&`).
   - Pogled ima svaki dummy niz, i kad se granice poklapaju sa argumentom.
   - Granice i rang argumenta ne moraju da se slažu sa parametrom (Fortran sequence association): pogled vidi elemente redom po kolonama. Dummy veći od argumenta u Debug build-u prekida program, kao indeks van granica (runtime #5).
   - `INTENT(IN)` dummy niz prosleđen parametru bez `INTENT`-a piše se `a.asMutable()`.
   - F2C4002 ostaje kad argument nije ceo niz (`(v)`) i kad se dužina elementa niza stringova razlikuje od fiksne dužine parametra.

   *Zašto:* Fortran dummy niz ima granice iz svoje deklaracije (`a(n)`, `a(0:n-1)`), a `Array&` nosi granice argumenta. Jedno pravilo za sve dummy nizove je jednostavnije od posebnog slučaja kad se granice poklapaju.
   *Odbačeno:* prevod samo kad su granice iste konstante, inače F2C4002 (`a(n)`, najčešći oblik, ne bi radio); isto, uz proveru granica u toku rada (ispravan program bi se prekidao); kopija na ulazu i izlazu (copy-in/copy-out), jer kopira ceo niz pri svakom pozivu i menja ponašanje kad se argument vidi i drugim putem (host promenljiva).

10. **`RECURSIVE`** se prihvata pre `SUBROUTINE` i `FUNCTION`, a kod funkcije pre ili posle tipa. AST ga ne pamti, jer CodeGen ne treba da ga zna: prototipovi idu pre definicija, pa funkcija sme da zove sebe i druge. Reč nije rezervisana (`procPrefix : ID`, proverava `AstBuilder`).
    - Rekurzija bez `recursive` se ne odbija (od Fortrana 2018 je ispravna).
    - `f(...)` unutar funkcije `f` bez `RESULT` daje F2C2006, kao greška u gfortranu.

    *Odbačeno:* pamćenje `recursive` u AST-u da bi se odbijala rekurzija bez njega (izmena ugovora za program koji ionako pada na verifikaciji); rezervisana reč u lekseru (promenljiva `recursive` više ne bi mogla da se parsira).

11. **String `PARAMETER`.** Analizator računa string literale i `//`. `ConstantValue` ima tačno deklarisanu dužinu (dopunjen razmacima ili odsečen), a za `len=*` dužina u `FortranType.CharLength` je dužina vrednosti u UTF-8 bajtovima, kao u gfortranu. Ugovor se ne menja.

*Otvoreno:* imena procedura koja su zauzeta u C++-u spadaju pod otvoreno pitanje iz „Imena iz runtime-a”. Sva poznata ograničenja i predlozi za nadogradnju su u [ogranicenja.md](ogranicenja.md).

## 2026-12-08: Intrinsici u CodeGen-u (#50)

Ponašanje je provereno sa gfortranom 14.2 (komanda iz Verifikacije #2).

1. **Tipovi argumenata se proveravaju kao u gfortranu.** Pogrešan tip, rang ili dimenzija daju F2C2006, a pogrešan broj argumenata i dalje F2C2005.

   | intrinsik | argumenti | rezultat |
   |---|---|---|
   | `abs` | broj | tip argumenta |
   | `mod`, `min`, `max` | svi `INTEGER` ili svi realni; `REAL` i `DOUBLE PRECISION` smeju da se mešaju | širi od tipova |
   | `sign` | brojevi istog tipa i vrste | tip argumenata |
   | `sqrt`, `exp`, `log`, `log10`, `sin`, `cos`, `tan`, `asin`, `acos`, `atan`, `atan2`, `sinh`, `cosh`, `tanh` | realni, istog tipa i vrste | tip argumenata |
   | `real`, `dble`, `int` | broj | `REAL`, `DOUBLE PRECISION`, `INTEGER` |
   | `nint`, `floor`, `ceiling` | realan | `INTEGER` |
   | `size` | niz i, po želji, ceo broj `dim`; konstantan `dim` mora biti od 1 do ranga | `INTEGER` |
   | `len` | `CHARACTER` (skalar ili niz) | `INTEGER` |
   | `sum`, `maxval`, `minval` | brojčani niz | tip elementa |

   - `mod(5, 2.0)`, `max(1, 2.0d0)`, `sign(x, d)` i `atan2(x, d)` su greška i u gfortranu, a `mod(x, d)` i `max(x, d)` prihvata (kao GNU proširenje) i računa u `DOUBLE PRECISION`.
   - `min`, `max`, `maxval` i `minval` nad stringovima su ispravan Fortran koji se ne prevodi: F2C3005 (Unsupported).
   - Elementarni intrinsik nad nizom (`sqrt(v)`) vraća niz istog ranga, pa CodeGen daje F2C4002 kao za svaku operaciju nad celim nizom („Nizovi u CodeGen-u” #3).

   *Zašto:* analizator ne sme da prihvati program koji gfortran odbija, ni da odbije onaj koji on prevodi.
   *Odbačeno:* promocija svih mešanih tipova (ranije ponašanje); stroga provera po standardu, koja bi odbila `max(x, d)`.

2. **Oblik u C++-u.** Direktno, gde C++ radi isto:

   | Fortran | C++ |
   |---|---|
   | `sqrt(x)` i ostale matematičke | `std::sqrt(x)`; `REAL` literal ima sufiks `f`, pa se bira `float` verzija |
   | `abs(a)` | `std::abs(a)` |
   | `mod(a, b)` | `(a % b)`, realni `std::fmod(a, b)` |
   | `min(a, b)`, `max(a, b, c)` | `std::min(a, b)`, `std::max({a, b, c})` |
   | `sign(x, y)`, realni | `std::copysign(std::abs(x), y)` |
   | `real`, `dble`, `int` | `static_cast`, samo kad se tip menja (ugovor #11), bez F2C4001 |
   | `nint(x)` | `static_cast<int>(std::lround(x))` |
   | `floor(x)`, `ceiling(x)` | `static_cast<int>(std::floor(x))`, `static_cast<int>(std::ceil(x))` |
   | `size(a)`, `size(a, d)` | `static_cast<int>(a.size())`, `static_cast<int>(a.size(d))` |
   | `len(s)` | `static_cast<int>(s.length())` |

   - Argumenti `mod`, `min` i `max` različite vrste dobijaju `static_cast<double>`.
   - `(a % b)` je uvek u zagradama („Čitljiviji generisani kod” #4).
   - `sign(a, b)` za `-0.0` daje negativan rezultat i u gfortranu i sa `copysign`.
   - `nint`: `lround` zaokružuje polovinu od nule, kao Fortran. *Odbačeno:* `static_cast<int>(x + 0.5f)`, pogrešno za negativne brojeve i za `0.49999997`.
   - `size` i `len` vraćaju `int`, jer C++ vraća `size_t`, a mešanje sa `int`-om menja rezultat.
   - `len` izraza koji nije promenljiva, a dužina mu je poznata, piše se kao broj (u bajtovima): gfortran za `len(f())` ne poziva `f`. `len` niza `character(len=*)` daje F2C4002, jer prazan niz nema element koji zna dužinu.
   - `size`, `sum`, `maxval` i `minval` traže ceo niz (i u zagradama); izraz (`sum(v + 1)`) daje F2C4002.
   - `NaN`, i `0.0` naspram `-0.0`, u `min` i `max` se ne oponašaju: gfortran za iste vrednosti daje različite rezultate sa `-g` i sa `-O2`.

3. **U runtime-u je samo ono što C++ nema:**
   - `intSign(a, b)` za celobrojni `sign`. *Odbačeno:* `(b < 0 ? -std::abs(a) : std::abs(a))`, koji argument piše dvaput.
   - `size(dim)` na `Array` i `ArrayView`. Dimenzija van opsega u Debug build-u prekida program, kao indeks van granica (runtime #5).
   - `sum()`, `maxval()` i `minval()` na `Array` i `ArrayView`, kao gfortran: prazan niz daje 0, najmanju (`maxval`: `-2147483648`, `-3.40282347E+38`) odnosno najveću vrednost tipa; `NaN` se preskače, osim kad su svi `NaN`; od `0.0` i `-0.0` ostaje prvi.

   *Zašto metode, a ne funkcije `sum(a)`:* korisnikova procedura `sum` ili `maxval` bi se sudarila sa runtime funkcijom, pa bi C++ mogao tiho da pozove pogrešnu. Iz istog razloga `intSign` ima veliko slovo, koje Fortran ime u AST-u nema.
   - `mod` je uklonjen iz `ops.hpp`.

4. **Generisani kod sam uključuje standardna zaglavlja koja koristi** (`<algorithm>`, `<cmath>`, `<cstdlib>`), posle `#include "f2c/runtime.hpp"`, po abecedi. `ExprEmitter` ih skuplja dok emituje (`RequiredHeaders`), a `CodeGenerator` ih upisuje na vrh kad emituje ceo fajl. Program bez takvih poziva nema nijedno.
   *Zašto:* `std::` funkcija ne sme da zavisi od toga šta runtime uključuje posredno.
   *Odbačeno:* sva zaglavlja uvek (šum u svakom fajlu); uključivanje iz `runtime.hpp` (generisani kod ne bi pokazivao od čega zavisi).

5. **Eksterna funkcija sa imenom intrinsika ne zaklanja intrinsik** (2026-12-09). Ime se razrešava ovim redom: promenljiva, interna funkcija, intrinsik, eksterna funkcija.
   - Eksterna funkcija se i dalje prevodi, samo je pozivi ne gađaju. U svom telu gađa sebe (rekurzija).
   - Na njenoj deklaraciji je upozorenje F2C2011 (`IntrinsicShadow`), kao gfortranov `-Wintrinsic-shadow`; izlazni kod se ne menja.
   - Uz `EXTERNAL` gfortran poziva korisnikovu funkciju. `EXTERNAL` nije podržan (F2C3001), pa takav program ne daje prevod. Kad se podrži, takvo ime mora da se veže za eksternu funkciju.
   - Eksterni potprogram sa imenom intrinsika (`call sqrt(x)`) se poziva kao i svaki drugi.

   *Zašto:* gfortran tako radi, a poziv korisnikove funkcije bi tiho dao drugačiji izlaz.
   *Odbačeno:* eksterna funkcija ispred intrinsika (ranije ponašanje); greška za takvo ime (gfortran program prevodi).

*Otvoreno:*

- `kind` argument (`real(x, 8)`, `int(x, 4)`) je ispravan Fortran, a daje F2C2005.
- Intrinsik u konstanti (`parameter :: n = max(2, 3)`) daje F2C2007.
- `mod(i, 0)`, i `int` ili `nint` van opsega `INTEGER`-a: nedefinisano ponašanje u C++-u.

## 2026-12-09: `DO` petlja sa `REAL` promenljivom (#51)

Nastavlja „Kontrola toka” #5. Petlja čija je promenljiva `REAL` ili `DOUBLE PRECISION` više nije F2C4002. `INTEGER` oblik se ne menja.

1. **Oblik koda** (`<double>` za `DOUBLE PRECISION`):
   ```cpp
   x = 0.0f;
   for (long _n = f2c::tripCount<float>(x, 1.0f, 0.1f); _n > 0; _n--, x += 0.1f)
   ```
   - Brojač i promenljiva se pomeraju u for-increment-u, pa ih `continue` ne preskače, a `break` ostavlja `x` na vrednosti tog prolaza. Podrazumevani korak je `x++`.
   - Start, kraj i korak idu kroz `EmitConverted`, kao kod `INTEGER` promenljive.
   - Kraj se čita tačno jednom, u `tripCount`, pre prvog prolaza, pa telo ne može da ga promeni (ni promenljive iz njega, ni poziv funkcije u njemu). `_stop` zato treba samo kad kraj čita promenljivu petlje (`x + 5.0`, `f(x)`, host promenljiva pozvane funkcije), jer mora da se izračuna pre `x = start`. `INTEGER` oblik i dalje koristi `IsStable`, jer kraj čita u svakom prolazu.
   - Korak se dodaje u svakom prolazu, pa `_step` treba kad ga telo menja ili čita `x`.
   - Ako treba `_step` ili `_stop`: blok oko petlje, u kome se računaju pre `x = start`. U blok ide jer `long _n` i `float _step` ne mogu u istu for-init deklaraciju.
     *Zamenjeno (2026-12-09, Imena iz `CppNameMap` u CodeGen-u #4):* računaju se pre `x = start`, bez bloka.
2. **`f2c::tripCount<T>(start, stop, step)`** je u `runtime/f2c/loop.hpp`: `0` za praznu petlju, inače `(long)((stop - start) / step) + 1`, računato u `T`.
3. **Ime `_n`** za brojač, kao `_step` i `_stop`.

*Zašto:* helper računa svaki argument jednom (kraj sa pozivom funkcije se ne računa dva puta), kod je kraći i bez zagrada i cast-ova, a C++ nema brojanu petlju koja se ponaša kao gfortran („Čitljiviji generisani kod” #4: runtime funkcija kad C++ nema isto ponašanje).
*Odbačeno:* formula iz issue-a `max(int((kraj - start + korak)/korak), 0)` (pogrešan broj prolaza kod realnih petlji zbog zaokruživanja, npr. `-2.0, -1.2, 0.1` i `-2.0, -0.5, 0.3`, koji u gfortranu imaju 8 i 6 prolaza); izraz upisan inline u svaku petlju (ponavlja kraj i korak, traži cast-ove); `for` sa uslovom `x <= kraj` (pogrešan broj prolaza); isti oblik i za `INTEGER` (nema potrebe, formule su iste, a postojeći oblik je čitljiviji).
*Otvoreno:* ime `_n` (kao `_step` i `_stop`). *Rešeno (2026-12-09, Imena iz `CppNameMap` u CodeGen-u #3):* `x_n`.
## 2026-12-09: AI predlozi imena (`INameSuggester`, `NameValidator`)

1. **AI samo predlaže imena promenljivih, ne piše C++.** Alat prvo odredi deterministička imena (`CppNameMap`), pa model, ako je uključen, predlaže zamene. Predlog menja samo unos u mapi i to tek kad prođe validaciju.
   *Odbačeno:* da model generiše C++ (ne može da se garantuje tačnost); petlja sa `verify` dok se ne poklopi (uvek daje `Match` jer izlaz ne zavisi od imena, a svaki krug su dve kompilacije plus model na CPU-u).

2. **Ugovor je `INameSuggester` u `Core`** (`SuggestAsync(model, unit, names, ct)` vraća `Symbol → ime`), gde je `names` aktivni `CppNameMap` koji koristi `Transpiler`. `Core` ne zavisi od `Fortran2Cpp.Ai`; samo `Cli` spaja implementaciju. `SemanticModel` se ne menja.
   *Zašto:* prompt i validacija moraju da vide imena već dodeljena u jedinici i ranijim jedinicama; nova mapa bi propustila sudare.
   *Zamenjeno (2026-12-10):* prethodni ugovor bez `CppNameMap` argumenta, koji je terao implementaciju predlagača da pravi kontekst iz odvojene mape.

3. **Šta se preimenuje:** samo lokalne promenljive i argumenti (`VariableKind.Local`, `Dummy`). Ne preimenuju se procedure, rezultati funkcija ni `PARAMETER` konstante. Za interne procedure host promenljive se ne šalju modelu, jer ih vidi kao reference.
   *Zamenjeno (2026-12-10, Imena procedura u `CppNameMap` #2):* preimenuje se i sama procedura čija je jedinica poslata modelu.

4. **Pravila validacije** (`NameValidator`, deterministički, bez modela). Predlog se odbacuje ako:
   - simbol nije u toj jedinici ili nije dozvoljene vrste (tačka 3),
   - ime ne odgovara `^[a-z_][a-z0-9_]*$` ili je duže od 40 znakova,
   - je C++ ključna reč, `main` ili runtime ime (`ipow`, `rpow`, `concat`, `compare`, `stop`; zbog `using namespace f2c;`),
   - je isto kao ime koje se već koristi u istom stablu jedinica (jedinica, host, interne procedure) ili ime procedure u fajlu,
   - se sudara sa drugim predlogom iz istog odgovora (odbija se drugi predlog po redosledu).

5. **Fallback je po imenu.** Odbijen predlog ostavlja deterministično ime, ostali prihvaćeni predlozi važe. Ako postoje odbačeni predlozi, model dobija jedan retry sa istorijom prvog odgovora; rezultati retry-ja zamenjuju samo predloge istih simbola, a validni predlozi iz prvog odgovora ostaju.
   *Zašto:* jedna neispravna stavka ne treba da poništi validna preimenovanja, dok model dobija priliku da popravi odbijene stavke.
   *Odbačeno:* odbacivanje celog prvog odgovora ili ponavljanje bez ograničenja.

6. **Odbijeni predlog nije dijagnostika.** Ne ulazi u `DiagnosticBag`, vidi se samo u opcionom ispisu na stderr. Nedostupan model, timeout ili loš JSON takođe nije greška.

7. **AI je opcija.** Bez `--ai-names` modul `Ai` se ne učitava, a izlazni kodovi i dijagnostike su isti kao uvek. `verify` nikad ne ide kroz model.

8. **Provera dostupnosti Ollama ima rok od 3 sekunde.** Provera koristi token povezan sa pozivaočevim tokenom; timeout daje isto upozorenje/fallback kao nedostupan servis.
   *Zašto:* CLI ne sme dugo da visi pre nego što korisnik može da nastavi bez AI-ja.
   *Odbačeno:* neograničen HTTP zahtev; ignorisanje korisničkog otkazivanja.

9. **Keš se indeksira SHA-256 hešom modela i tačnih prompt poruka** (uloge i tekst), ne samo imenom jedinice. Promena izvornog koda ili prompta zato pravi novi unos. U ključ ulazi i `IUnitPromptFormat.CacheKey` (retry šablon i JSON šema), jer se oni ne vide u prvim porukama. Keš čuva prvi odgovor i, ako je bilo potrebno, retry odgovor.
   *Zašto:* isti naziv jedinice može imati drugačiji izvor ili kontekst imena; zastareo odgovor ne sme da se primeni.
   *Odbačeno:* ključ samo od modela/jedinice (sudari između ulaza); keširanje samo konačnog retry odgovora (gube se validni predlozi prvog odgovora).

*Rešeno:* kod konflikta predloga prihvata se prvi po redosledu, a kasniji se odbacuje. Granica od 40 znakova ostaje validaciono pravilo.

## 2026-12-09: `convert` sa proverom (`Fortran2Cpp.Cli`)

Rešava „Otvoreno” iz CLI #9.

1. **`convert` posle prevoda podrazumevano pokreće istu proveru kao `verify`;** `--no-verify` je preskače. Tok provere (CLI #5–#8) je u `VerificationRun`, a opcije `--timeout` i `--inputs` u `VerificationOptions`, pa obe komande zovu isti kod.
   *Zašto:* prevod koji niko nije uporedio sa gfortranom ne znači da radi isto, a to je ono što alat obećava. Kad je provera podrazumevana, ne može da se zaboravi.
   *Odbačeno:* `convert --verify` kao opcija koja se uključuje (lako se zaboravi, a prevod bez provere ostaje podrazumevan); provera samo kroz `verify` (za svaki prevod dva poziva).

2. **Redosled:** prevod → priprema provere (folder ulaza, alati sa CLI #6, runtime) → upis (stdout ili `-o`) → provera. Kad prevod ne uspe, alat vraća 2 i do provere ne dolazi, pa kompajleri nisu potrebni. Kad priprema ne uspe, alat vraća 1 i ne upisuje ništa, ni na stdout ni u `-o`.
   *Zašto:* greška prevoda se prijavi i na mašini bez gfortrana, a alat ili folder ulaza koji fali ne ostavlja pola projekta.
   *Odbačeno:* provera alata pre prevoda (bez gfortrana korisnik ne bi video ni greške prevoda).

3. **Izlazni kodovi su iz CLI #1:** 0 kad je prevod upisan i svi ulazi su `Match`, 2 za grešku prevoda, a 3, 4 i 5 iz provere (najveći među ulazima). Prevod ostaje upisan i kad provera ne prođe, da može da se pogleda i popravi.

4. **Bez `-o` C++ ide na stdout, a za proveru se upisuje kao `<ime uzorka>.cpp` u privremeni folder provere** (CLI #7). Kad su svi ulazi `Match`, folder se briše. Inače ostaje, sa `.cpp`-om i izvršnim fajlovima, a putanja se ispisuje na stderr. Sa `-o` se proverava upisani `<ime uzorka>.cpp`, a runtime za g++ je `f2c/` pored alata, kao kod `verify` (CLI #7).
   *Odbačeno:* `--verify` samo uz `-o` (brz pregled na stdout bi ostao bez provere).

5. **Izveštaj provere kod `convert`-a ide na stderr;** kod `verify`-a i dalje ide na stdout.
   *Zašto:* stdout `convert`-a ostaje čist C++ (CLI #2), pa `convert x.f90 > x.cpp` radi i sa proverom.
   *Odbačeno:* izveštaj na stdout kad je zadat `-o` (isti izveštaj bi išao na različita mesta u zavisnosti od opcije).

6. **`--timeout` i `--inputs` imaju isto značenje kao kod `verify`-a** (CLI #5, #8). Uz `--no-verify` su greška upotrebe (kod 1).
   *Zašto:* opcija koja ništa ne radi ne prihvata se bez reči.

*Otvoreno:* lepši ispis izveštaja provere (predlog mentora; „Ispis dijagnostika i izveštaja”).

## 2026-12-09: AI opcije u CLI-u (`AiOptions`)

1. **`convert` dobija `--ai-names`, `--ai-model` i `--ai-endpoint`.** Podrazumevani model je `qwen2.5-coder:3b`, a adresa `http://localhost:11434` (#69). Adresa mora da bude apsolutna `http` ili `https` adresa. `verify` ove opcije nema (AI predlozi imena #7).
   *Zamenjeno (2026-12-10, Imena procedura u `CppNameMap` #5):* podrazumevani model je `qwen2.5-coder:7b`.
2. **`--ai-model` i `--ai-endpoint` bez `--ai-names` su greška upotrebe** (kod 1), iz istog razloga kao `--timeout` uz `--no-verify`.
3. **`--ai-names` povezuje Ollama implementaciju sa `Transpiler.RunAsync` kroz `INameSuggester`.** `Cli` gradi `OllamaNameSuggester` iz izabranog modela i endpointa, a `Transpiler` gradi determinističku `CppNameMap`, poziva model po jedinici, i kroz `NameValidator` primenjuje prihvatljive predloge pre `CodeGenerator`-a. Svaka stvarno prihvaćena promena ide u `TranspileResult.NameChanges` i na stderr kao `AI name: staro -> novo (unit jedinica)`. Nedostupan model, timeout i loš odgovor ostaju fallback na deterministička imena, bez reda o promenama.
   *Zašto:* `Core` ne zavisi od Ollama paketa, a jedna tabela imena sprečava sudare u generisanom C++-u.
   *Odbačeno:* model direktno generiše C++ (nije garantovana tačnost) i petlja između `verify` i modela (ulazi i izlazni kod ne zavise od imena).

*Rešeno:* timeout za model (#69), u odeljku „AI predlozi imena” (#8 i `AiOptions.Timeout`).

## 2026-12-09: Čitljiv ispis i `explain` (#79)

Rešava deo 1 odeljka „Ispis dijagnostika i izveštaja” i njegova otvorena pitanja. Zavisi od „`convert` sa proverom”.

1. **Dva oblika ispisa, `plain` i `pretty`, i opcija `--style auto|pretty|plain`** za `convert` i `verify` (podrazumevano `auto`; vrednost se čita bez obzira na velika i mala slova, nepoznata je greška upotrebe, kod 1).
   - `plain` je ispis kakav je bio pre ovog odeljka, bajt-za-bajt: `Diagnostic.ToString()` po `Ordered()`, `ConsoleReporter` za izveštaj provere, pa `Build files kept in: …`. To je ugovor za skripte, CI i agente (CLI #2).
   - `pretty` piše zaglavlje `severity[šifra]: poruka`, `--> fajl:linija:kolona`, isečak linije sa `^` (od `StartColumn` do `EndColumn`, a kad span prelazi više linija jedan `^`), `= help:` i `= more: fortran2cpp explain <šifra>`; izveštaj provere kao jedan red po ulazu (simbol i boja po rezultatu, prva razlika uvučena ispod); sažetak prevoda i provere.
   - Kanali se ne menjaju: dijagnostike i poruke alata idu na stderr, izveštaj provere kao i do sada (`verify` stdout, `convert` stderr). Nema log fajla.
   *Zašto:* čitljiv ispis treba čoveku u terminalu, a plain ostaje stabilan za mašine. Ime `--style` ne smeta komandi `explain` ni budućoj AI opciji.
   *Odbačeno:* `--pretty`/`--no-pretty` (dva oblika nisu logička vrednost, a `auto` bi ostao bez imena); log fajl (CI i agenti čitaju stderr direktno).

2. **`auto` gleda izlaz na koji ide taj deo ispisa.** `Program.cs` daje `CliApp.StartCli` stanje terminala (`TerminalInfo`: `!Console.IsOutputRedirected`, `!Console.IsErrorRedirected`, `NO_COLOR`); bez njega (testovi sa `StringWriter`) je `auto` uvek `plain`. Dijagnostike i sažetak prevoda zavise od stderr-a, izveštaj provere i njegov sažetak od izlaza izveštaja. Kad su ta dva različita (npr. `verify > izvestaj.txt`), svaki deo bira za sebe (`SplitReportWriter`). `--style pretty` na izlazu koji nije terminal piše isti ispis bez boja i bez prelamanja po širini.
   *Boje:* samo na terminalu i kad `NO_COLOR` nije postavljena ni prazna (no-color.org); sa `NO_COLOR` ispis je `pretty` bez boja. Boje daje Spectre.Console (`IAnsiConsole` nad writer-om iz poziva), pa se ne mešaju sa C++ izlazom.
   *Odbačeno:* `auto` prema samo stdout-u (`convert > x.cpp` bi ostavio ružan plain na terminalu, a stderr je tu terminal); jedan pisac za oba izlaza (mešani slučaj bi dao pretty u fajl).

3. **Naslov šifre je u `Core`, objašnjenje u `docs/diagnostics/<šifra>.md`.**
   - `[Description("…")]` iznad svake konstante u `DiagnosticCodes` je kratak engleski naslov, uz `DiagnosticCodes.All()` (refleksijom, sortirano po šifri) i `TryGetTitle`. Ovo dodaje metapodatke u `Diagnostics/` (deo ugovora) i ne menja ponašanje.
   - Fajl objašnjenja ima fiksan oblik: `# ŠIFRA: naslov` (isti kao `[Description]`), tekst, pa opcioni `## Help`. Prva rečenica tog odeljka je red `help:` u `pretty` ispisu. Fajlovi se ugrađuju u `Fortran2Cpp.Cli` kao resursi, a isti tekst se čita i na GitHub-u. Test traži fajl za svaku šifru i šifru za svaki fajl, i isti naslov na oba mesta.
   - Pisani su na engleskom (to ispisuje alat) iz mesta gde se šifra prijavljuje, a F2C1002 je rezervisana i ne prijavljuje se nigde.
   *Zašto:* naslov je deo značenja šifre, pa stoji uz nju; objašnjenje je duže i ide u dokumentaciju. Jedan spisak (kod + fajlovi) zamenjuje `docs/analiza.md`, kog nema.
   *Odbačeno:* tabela objašnjenja u kodu (nečitljiva na GitHub-u, dva mesta za izmenu); naslov samo u `.md` (`explain` bez argumenta bi zavisio od resursa).
   *Format odeljka:* issue je predviđao „How to rewrite”; uzet je `## Help`, jer prva rečenica mora da stane u jedan red, a ne uvek znači prepisivanje (npr. F2C9001).

4. **`Info` u `pretty` ispisu** (npr. F2C2003) dobija zaglavlje, `-->`, `help` i `more`, ali bez isečka koda. Ne računa se u sažetak prevoda.
   *Zašto:* implicitni tip je obaveštenje, ne greška, pa ne treba da zauzima po pet redova; `help` kaže šta da se uradi (`implicit none`).
   *Odbačeno:* sažimanje svih `Info` u jedan red uz opciju za detalje (još jedna opcija za malo koristi).

5. **`ConsoleReporter` više ne boji.** Postavljao je `Console.ForegroundColor`, tj. bojio je pravu konzolu, a ne writer kome piše (kod `convert`-a boje su mogle da završe oko C++ izlaza). Tekst je isti. Boje sada daje samo `pretty`.

6. **Sažetak.** Prevod: `Translation: 1 error, 0 unsupported, 0 warnings, no C++ generated (exit code 2: translation failed)`; ne ispisuje se kad nema grešaka, nepodržanih konstrukata ni upozorenja. Provera: `Summary: 1/2 inputs match, build files kept in <folder> (exit code 3: output differs from gfortran)`. U `pretty` režimu zadržani folder je u sažetku, a ne u posebnom redu.
   *Odbačeno:* sažetak koji ponavlja svaku dijagnostiku (ispis bi se udvostručio).

7. **`explain [šifra]`.** Bez argumenta ispisuje na stdout šifru i naslov za svaku šifru, a sa šifrom (bez obzira na velika i mala slova) ceo tekst objašnjenja (naslov bez `#`). Nepoznata šifra: poruka na stderr, kod 1. Radi bez kompajlera i bez ulaznog fajla.
   *Odbačeno:* severity u spisku (severity ne pripada šifri nego `Diagnostic`-u, pa ga spisak šifara nema odakle da uzme; issue ga je pominjao).

*Otvoreno:* AI objašnjenje (odeljak „Ispis dijagnostika i izveštaja”, delovi 2–4).

## 2026-12-09: Imena iz `CppNameMap` u CodeGen-u (#75)

Nastavak #66. `Transpiler` je već gradio `CppNameMap`, ali je CodeGen pisao Fortran imena, pa je `integer :: new` davao `int new` (ne kompajlira se).

1. **`CodeGenerator` dobija `CppNameMap` kroz konstruktor, a svi emiteri pišu ime promenljive iz mape:** deklaracije, izraze, element niza, potpis procedure, `return` rezultata, promenljivu `DO` petlje i host promenljive. Imena procedura nisu u mapi i ostaju Fortran imena. `SemanticModel` se ne menja.
   - Emiter napravljen bez mape (unit testovi emitera) gradi je iz modela (`CppNameMap.Build`), pa dobija ista imena kao `Transpiler` bez AI predloga.
   - Čvor koji nije vezan za promenljivu ostaje sa Fortran imenom. U pravom toku do toga ne dolazi, jer analizator vezuje svako ime; dešava se samo u ručno pravljenom AST-u u testu.

2. **`CppNameMap.Generated(jedinica, vlasnik, osnova)` daje ime koje CodeGen sam uvodi:** `osnova`, a ako je zauzeta `osnova2`, `osnova3`... Zauzeto je ime iz Fortrana u istom stablu jedinica, ključna reč, runtime ime, ime procedure u fajlu i ime koje je `Generated` već dao. Novo ime se upisuje kao zauzeto, pa ga ne dobija ni AI zamena (`IsTaken`). Isti vlasnik i osnova uvek vraćaju isto ime, pa dva poziva `Generate` daju isti kod. Vlasnik se poredi po referenci, kao čvor u `SemanticModel`-u (ugovor #3): dve petlje istog sadržaja su jednaki `record`-i, ali dobijaju različita imena.

3. **Imena privremenih promenljivih su `{promenljiva}_stop`, `{promenljiva}_step` i `{promenljiva}_n`** (C++ ime promenljive petlje), a alias host promenljive je `{ime}_host`. Druga petlja sa istom promenljivom dobija `i_stop2`.

4. **`DO` petlja nema blok `{ }` ni kad su privremene promenljive potrebne:**
   ```cpp
   int i_stop = i + 5;               // kraj čita promenljivu petlje
   for (i = 1; i <= i_stop; i++)

   float x_step = s;                 // REAL petlja
   x = 0.0f;
   for (long x_n = f2c::tripCount<float>(x, 1.0f, x_step); x_n > 0; x_n--, x += x_step)
   ```
   Privremene promenljive se i dalje računaju pre `i = start` (Fortran računa kraj i korak sa starom vrednošću). Oblik sa for-init (`i = 1; for (int i_stop = n; ...)`) za `INTEGER` petlju čiji kraj ne čita promenljivu petlje se ne menja.

*Zašto:* jedinstveno ime u jedinici je ono što je blok obezbeđivao (da se dve privremene promenljive istog imena ne sudare), a kod nema dodatni nivo uvlačenja. Ime sa promenljivom petlje kaže čemu pripada (`i_stop`), za razliku od `_stop`. Jedna tabela imena za sve što CodeGen piše sprečava sudar privremenog imena sa promenljivom iz Fortrana (`integer :: i_stop`) ili sa AI predlogom.
*Odbačeno:* blok oko petlje (prethodni oblik); fiksna imena `_stop`, `_step`, `_n` (sudar bez bloka); brojač po petlji (`_stop1`, `_stop2`), jer ne kaže kojoj promenljivoj pripada; vlasnik poređen sa `Equals` (dve petlje istog sadržaja bi dobile isto ime).
*Otvoreno:* imena procedura koja su C++ ključne reči ili `main` (`subroutine delete`) i dalje daju C++ koji se ne kompajlira; za to `CppNameMap` treba da mapira i procedure.
*Rešeno (2026-12-10, Imena procedura u `CppNameMap` #1).*

## 2026-12-09: Build generisanog projekta bez CMake-a (#52)

1. **Generisani projekat (`convert -o`) je `<ime uzorka>.cpp` i `f2c/`, bez `CMakeLists.txt`.** Build-uje se jednim pozivom, kao što to radi i provera (CLI #7): `g++ -std=c++20 -I <folder> <folder>/<ime uzorka>.cpp -o <program>`, gde je `<folder>` onaj u kom je `f2c/`. Alat ne traži `cmake`, ni za `convert` ni za `verify`. Primer je u README-u („Korišćenje”).
   *Zašto:* projekat je jedan `.cpp` fajl i runtime koji je samo od headera, pa CMake ne dodaje ništa što `-std=c++20` i `-I` ne pokrivaju, a traži još jedan alat na mašini. Više fajlova i moduli su van obima („Obim za poslednju nedelju” #2), a tek uz njih bi build sistem imao smisla.
   *Odbačeno:* `CMakeLists.txt` u `convert -o` i provera `cmake`-a pre `verify` (prvobitni plan #52; ispao iz plana sa mentorima).

2. **CLI E2E testovi idu nad celim `samples/free-form/`.** Spisak uzoraka se čita iz foldera (svaki `.f90` i svaki folder sa `main.f90`), a ne piše ručno, pa nov uzorak ulazi u `convert` i `verify` testove sam. Za uzorke sa `inputs/` provera mora da prijavi `Match` za svaki ulaz.
   *Odbačeno:* ručni spisak podržanih uzoraka (bio je potreban dok CodeGen nije pokrivao ceo korpus, #39).

## 2026-12-10: Komanda `cache` (`Fortran2Cpp.Cli`)

1. **`fortran2cpp cache info` i `fortran2cpp cache clear`.** `info` ispisuje folder keša AI odgovora, broj unosa i ukupnu veličinu; `clear` briše unose i ispisuje koliko je obrisano. Komanda bez podkomande je greška upotrebe (kod 1).
   *Zašto:* keš se ne briše sam („AI predlozi imena” #9), a nov unos nastaje pri svakoj izmeni izvora, prompta ili modela, pa se gomilaju unosi koje niko neće pročitati. Putanja zavisi od sistema, pa ručno brisanje traži README.
   *Odbačeno:* opcija `--clear-cache` uz `convert` (brisanje nije deo prevoda); automatsko brisanje starih unosa (treba politika starosti, a keš je mali).

2. **Folder je isti kao za `convert --ai-names`:** `AiCache.DefaultDirectory` u `Fortran2Cpp.Ai`, koji koristi i `AiOptions.CacheDirectory`. `CliApp.StartCli` prima opcioni folder, samo za testove, da test nikad ne dira pravi keš.

3. **Briše se samo `*.json` direktno u folderu keša**, ne podfolderi ni drugi fajlovi, da pogrešno podešena putanja ne obriše nešto tuđe. Prazan ili nepostojeći folder je uspeh (kod 0) uz poruku, a `info` ne pravi folder.

4. **Fajl koji ne može da se obriše** se ispisuje na stderr, ostali se brišu, a izlazni kod je 1, kao za folder koji ne može da se upiše (CLI #1). Nov izlazni kod se ne uvodi.

5. **Komanda radi bez modela i bez Ollama:** koristi samo `AiCache` (rad sa fajlovima), pa se `OllamaSharp` i klijent modela ne učitavaju.
## 2026-12-10: Imena procedura u `CppNameMap` (#77)

1. **`CppNameMap` daje C++ ime i procedurama** (`UnitSymbol` potprograma i funkcija; program je `main` i nije u mapi). CodeGen piše ime procedure iz mape u prototipu, definiciji i svakom pozivu (`CALL` i poziv funkcije), pa poziv uvek prati definiciju: oba čitaju isti simbol iz `SemanticModel`-a. Ime procedure koje je C++ ključna reč, `main` ili runtime ime dobija `_` kao promenljiva (`subroutine delete` → `delete_`), uz proveru da novo ime ne koristi nijedna procedura ni promenljiva u fajlu. Rezultat funkcije bez `RESULT` ima isto C++ ime kao funkcija i menja se zajedno sa njom. `SemanticModel` i AST se ne menjaju.
   *Zašto:* `subroutine delete` je davao C++ koji se ne kompajlira (otvoreno pitanje iz #75), a AI preimenovanje procedura (tačka 2) traži isto mesto za ime.
   *Odbačeno:* preimenovanje po tekstu imena u CodeGen-u (poziv i definicija bi mogli da se raziđu); posebna mapa za procedure (dva izvora zauzetih imena).

2. **AI predlaže i ime procedure.** Uz promenljive jedinice (`v1`, `v2`...) model dobija i samu proceduru kao `p1` (npr. `p1: faktorijel (FUNCTION)`), ako jedinica nije program. Procedura se preimenuje samo dok se obrađuje njena jedinica; interne procedure i druge procedure su u spisku zauzetih imena. Pravila validacije su ista kao za promenljive („AI predlozi imena” #4), a ime procedure je zauzeto ako ga u fajlu koristi bilo koja procedura ili promenljiva, jer je funkcija u C++-u vidljiva u celom fajlu i lokalna promenljiva istog imena bi je zaklonila. Prihvaćeno ime procedure je posle toga zauzeto za sve promenljive. Staro ime procedure ostaje zauzeto, kao kod promenljivih.
   *Zašto:* imena procedura se ne vide u izlazu programa, pa preimenovanje ne utiče na verifikaciju, a čitljivost zavisi od njih isto kao od imena promenljivih.
   *Odbačeno:* preimenovanje procedure iz jedinice koja je poziva (više jedinica bi predlagalo različita imena za isti simbol).

3. **Ispis AI promena** (`AiNameChange`) ima red i za proceduru; rezultat funkcije koji je promenio ime zajedno sa funkcijom ne dobija poseban red.

4. **Prompt traži imena za C++ kod, na engleskom.** `Prompts/system.txt` kaže da je Fortran izvor tu samo da pokaže šta ime radi, da su sva imena na engleskom (srpska se prevode: `brojac` → `counter`), da ime ne nosi vrstu ili tip (`_subroutine`, `_argument`, `_int`) i da jasno englesko ime ostaje isto. Uz pravila idu kratki primeri dobrog i lošeg imena. Validator se ne menja: ova pravila se ne proveravaju deterministički, jer „englesko” i „jasno” ne mogu da se provere bez rečnika.
   *Zašto:* bez toga je `qwen2.5-coder:3b` mešao srpski i engleski i prepisivao opis iz spiska u ime (`odbrojavanje_subroutine`, `n_argument`).
   *Odbačeno:* uklanjanje opisa (`SUBROUTINE`, `argument`) iz spiska (model gubi ulogu imena); odbijanje sufiksa u validatoru (spisak sufiksa nikad nije potpun, a `total_count` je ispravno ime).

5. **Podrazumevani model je `qwen2.5-coder:7b`** (`--ai-model`, `AiOptions`). Na četiri uzorka sa procedurama (09, 10, 15, 16) 7b je davao imena po značenju (`call_count`, `length`/`width`, `factorial`, `square`), dok je 3b kopirao primer iz prompta (`item_count` za svaki brojač) i dodavao prefikse (`calculate_factorial`). I 7b i dalje menja kratka jasna imena (`i` → `index`, `n` → `number`).
   *Zašto:* bolja imena su ceo smisao `--ai-names`, a model se poziva jednom po jedinici, pa je sporiji odgovor prihvatljiv.
   *Odbačeno:* ostati na 3b uz još pravila u promptu (mali model ne prati pojedinačna pravila); veći model (sporo na CPU-u, a 7b već daje dobra imena procedura).
   - Model je oko 4,7 GB (3b oko 1,9 GB) i sporiji je na CPU-u. Ko želi manji, zadaje `--ai-model qwen2.5-coder:3b`.

## 2026-12-11: Rok čekanja modela u CLI-u (`--ai-timeout`)

Dopunjuje „AI opcije u CLI-u” i „AI predlozi imena” (`AiOptions.Timeout`).

1. **`convert` dobija `--ai-timeout <sekunde>`**, rok čekanja odgovora modela za jednu jedinicu. Podrazumevano je 60 s, kao `AiOptions.Timeout`, a najmanje 1 s. Vrednost koja nije ceo broj ili je manja od 1 je greška upotrebe (kod 1). Kao `--ai-model` i `--ai-endpoint`, bez `--ai-names` je greška upotrebe (#2 u „AI opcije u CLI-u”). Jedinica bez odgovora u roku i dalje ostaje na determinističkim imenima i ne ulazi u keš.
   *Zašto:* na sporoj mašini 7b model za neke jedinice ne odgovori za 60 s, pa one nikad ne dobiju imena, a svako pokretanje ponovo čeka po 60 s za svaku takvu jedinicu.
   *Odbačeno:* milisekunde kao kod `--timeout` (odgovor modela traje desetine sekundi, pa bi vrednosti bile nečitljive, npr. `180000`); neograničeno čekanje (CLI bi mogao da visi bez kraja); deljenje roka sa `--timeout` (to je rok pokretanja programa pri proveri, nema veze sa modelom).

2. **Upozorenje o timeout-u navodi jedinicu i predlaže veći `--ai-timeout`:** `AI: model '…' nije odgovorio za 60s za jedinicu 'position', ostaju osnovna imena. Probaj veći --ai-timeout.` I dalje ide na stderr i nije dijagnostika („AI predlozi imena” #6).
   *Zašto:* bez imena jedinice se iz više upozorenja ne vidi koje procedure su ostale bez imena, a korisnik ne zna da rok može da se produži.
   *Odbačeno:* savet samo jednom, posle svih jedinica (`Transpiler` ne zna zašto je predlagač vratio prazan odgovor, a uvođenje toga menja `INameSuggester`, deo `Core`-a).
