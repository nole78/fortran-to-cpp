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

### Procedure i promenljive sa imenom iz C biblioteke ili runtime-a

```fortran
double precision function sqrt(a)   ! interna funkcija
    double precision, intent(in) :: a
```

- **Sada:** alat prijavi uspeh (izlazni kod 0), a ishod zavisi od imena i potpisa (provereno 2026-12-09):
  - ime iz C biblioteke (`sqrt`, `abs`...): C++ se ne kompajlira kad se potpis poklopi sa C funkcijom (`call of overloaded 'sqrt(double)' is ambiguous`), jer `<cmath>` i `<cstdlib>` deklarišu i globalne `::sqrt` i `::abs`. Promenljiva sa takvim imenom ne smeta;
  - runtime ime `ipow`: procedura ili promenljiva uz celobrojni `**` daje C++ koji se ne kompajlira;
  - runtime imena `rpow` i `concat`: **C++ se kompajlira i tiho radi pogrešno**, jer `**` odnosno `//` pozove korisnikovu proceduru umesto runtime funkcije.
- `stop` ne spada ovde: parser ga ne prima kao ime (F2C1001).
- **Nadogradnja:** preimenovanje preko tabele rezervisanih imena iz PR-a na `main`-u, kad se poveže sa `Transpiler`-om.

## `CONTAINS` u potprogramu ili funkciji

- **Sada:** F2C3001. Domaćin interne procedure može da bude samo `PROGRAM` (ugovor #12).
- Gnežđenje u internoj proceduri ne dozvoljava ni Fortran. Nedostaje samo eksterna procedura kao domaćin.
- **Nadogradnja:**
  - parser i AST su spremni (`Contains` se puni);
  - analizator: ukloniti prijavu u `SemanticAnalyzer.Declarations.cs` i tražiti imena u domaćinu koji je procedura;
  - `CodeGen/Generation/HostVariableAnalyzer.cs`: sada prima samo program kao domaćina; dummy argumenti domaćina bi takođe bili host promenljive;
  - `CodeGen/Generation/CodeGenerator.cs`: `Check` za ovaj slučaj baca izuzetak, a prototipovi se skupljaju samo iz programa i eksternih procedura. Dve interne procedure istog imena u različitim domaćinima traže različita C++ imena.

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
| intrinsik u konstanti (`parameter :: t = trim(x)`) | F2C2007 | `TryEvalConstant` da računa intrinsike; `trim` i ostale string funkcije prvo moraju da postoje |
| atribut ili naredba `SAVE` | F2C3001 | `VariableSymbol.IsSaved` sada važi samo za lokalnu promenljivu sa inicijalizatorom; treba da uključi i `SAVE` (izmena ugovora). CodeGen već piše `static` kad je `IsSaved` |
| interna i eksterna procedura istog imena | F2C4002 | različita C++ imena |
