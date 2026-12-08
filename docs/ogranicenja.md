# Poznata ograničenja potprograma i funkcija

Šta posle issue-a #17 još ne radi i odakle krenuti kad se dodaje. Ponašanje je provereno 2026-12-08 na malim programima. Obrazloženja odluka su u [odluke.md](odluke.md), „Potprogrami i funkcije u CodeGen-u”.

Putanje su relativne u odnosu na `src/Fortran2Cpp.Core/`.

## Greške u ponašanju alata

Ovi slučajevi su pogrešno ponašanje, a ne samo nedostatak podrške, pa imaju prednost.

### Fortran imena koja su zauzeta u C++-u

```fortran
integer :: new
new = 1
```

- **Sada:** alat prijavi uspeh (izlazni kod 0), a generisani C++ se ne kompajlira.
- **Nadogradnja:** preimenovanje u CodeGen-u (`new` → `new_`) ili dijagnostika F2C4xxx. Moguća rešenja su opisana u [odluke.md](odluke.md), „Imena iz runtime-a u generisanom kodu”. Važi i za imena procedura i parametara.

### String `PARAMETER`

```fortran
character(len=2), parameter :: t = 'ab'
```

- **Sada:** F2C2007 („nije konstantan izraz”), iako je program ispravan. Isto za `len=*`.
- **Uzrok:** `TryEvalConstant` (`Semantics/SemanticAnalyzer.Declarations.cs`) ne računa string literale ni `//`.
- **Nadogradnja:** dodati ta dva slučaja, a za `len=*` upisati dužinu vrednosti.

## Rekurzija (`RECURSIVE`)

```fortran
recursive function fact(n) result(r)
```

- **Sada:** sintaksna greška F2C1001.
- **CodeGen je spreman.** Prototipovi svih procedura idu pre definicija, a `HostVariableAnalyzer` računa host promenljive i kroz cikluse poziva. Direktna rekurzija (interna i eksterna, sa lokalnim nizom, dummy nizom i host promenljivom) daje isti izlaz kao `gfortran -std=f2018`; ispitano je bez reči `recursive`, jer je parser ne prima.
- **Nadogradnja:** `Grammar/Fortran.g4` (prefiks `recursive` u `subroutineDef` i `functionDef`, kod funkcije pre ili posle tipa) i `Parsing/AstBuilder.cs`, uz uzorak i E2E test.
- **Usput:** posredna rekurzija (`ping` → `pong` → `ping`) bez `recursive` se već prevodi, iako nije ispravan Fortran 90. Da bi alat odbijao rekurziju bez `recursive`, AST mora da pamti tu reč, a to je izmena ugovora.

## `CONTAINS` u potprogramu ili funkciji

- **Sada:** F2C3001. Domaćin interne procedure može da bude samo `PROGRAM` (ugovor #12).
- Gnežđenje u internoj proceduri ne dozvoljava ni Fortran. Nedostaje samo eksterna procedura kao domaćin.
- **Nadogradnja:**
  - parser i AST su spremni (`Contains` se puni);
  - analizator: ukloniti prijavu u `SemanticAnalyzer.Declarations.cs` i tražiti imena u domaćinu koji je procedura;
  - `CodeGen/HostVariableAnalyzer.cs`: sada prima samo program kao domaćina; dummy argumenti domaćina bi takođe bili host promenljive;
  - `CodeGen/CodeGenerator.cs`: `Check` za ovaj slučaj baca izuzetak, a prototipovi se skupljaju samo iz programa i eksternih procedura. Dve interne procedure istog imena u različitim domaćinima traže različita C++ imena.

## Argumenti

| Fortran | Sada | Šta treba |
|---|---|---|
| `call s(a(2))` (niz počinje od elementa) | F2C3002 | analizator da dozvoli element za dummy niz; CodeGen da napravi `ArrayView` od tog elementa |
| `call s(a(2:3))` (isečak) | F2C3002 i F2C3003 | podrška za isečke; isečak sa korakom traži kopiju ili pogled sa korakom |
| `b(:)`, `b(*)` kao dummy | F2C3003 | analizator da primi nepoznatu gornju granicu. `b(:)` traži i eksplicitan interfejs i prenos oblika argumenta |
| `call s(a=1)` (imenovani argument) | F2C1001 | gramatika, AST (ugovor) i redanje argumenata |
| `optional` | F2C3001 | AST i model (ugovor), `present()`, parametar kao pokazivač ili `std::optional` |
| procedura kao argument (`external`) | F2C3001 | model za tip procedure, CodeGen preko pokazivača na funkciju ili šablona |

Analizator ne proverava da li argument za `INTENT(OUT)` i `INTENT(INOUT)` sme da se menja. To sada hvata CodeGen (F2C4002), a prirodno mesto za proveru je analizator (F2C2xxx).

Kad je dummy niz nepodržan (`b(:)`, `b(*)`), poziv dobija i zbunjujuću prijavu „Expected an array, but got an array element”, iako je argument ceo niz.

## Povratne vrednosti i atributi

| Fortran | Sada | Šta treba |
|---|---|---|
| funkcija koja vraća niz | F2C4002 | povratni tip `Array<T, Rank>` i dodela celom nizu |
| rezultat `character` bez dužine zadate brojem | F2C4002 | dužina rezultata iz izraza, izračunata na ulazu u funkciju |
| dužina `character`-a poznata tek u toku rada (`len=m`, `m` je argument) | F2C3002 | dužina kao izraz u modelu (izmena ugovora), `FixedString` sa tom dužinom |
| atribut ili naredba `SAVE` | F2C3001 | `VariableSymbol.IsSaved` sada važi samo za lokalnu promenljivu sa inicijalizatorom; treba da uključi i `SAVE` (izmena ugovora). CodeGen već piše `static` kad je `IsSaved` |
| interna i eksterna procedura istog imena | F2C4002 | različita C++ imena |
