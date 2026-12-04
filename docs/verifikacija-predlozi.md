# Verifikacija prevoda: mogući pristupi i predlog

Status: **predlog**, ne odluka. Kad se nešto od ovoga usvoji, ide u [odluke.md](odluke.md).

## Polazna tačka

Sadašnja verifikacija (README, „Verifikacija i testiranje”) je diferencijalno testiranje celog programa. Fortran i C++ se pokreću na istim ulazima i porede se stdout, izlazni kod i `STOP` poruka.

Ograničenja:

- Dokazuje samo da se programi ne razlikuju **za isprobane ulaze**, a ne da su ekvivalentni.
- Ulaze neko mora da smisli i održava. Što je projekat veći, to je manja verovatnoća da pokriju sve grane.
- Poredi se ispis na konzoli, pa razlika koja se ne ispiše (npr. pogrešna međuvrednost koja se kasnije poništi) prolazi neprimećeno.
- Realni brojevi se porede kao tekst, a ispis zaokružuje, pa je tolerancija gruba.

Pitanje je kako dobiti jaču garanciju, a da se ne piše još testova ručno.

## Razmotreni pristupi

### 1. Poređenje asemblera ili GCC međukoda (GIMPLE)

Ideja: gfortran i g++ dele isti GCC backend, pa bi isti program trebalo da da sličan asembler.

**Ocena: ne isplati se.**

- Fortran i C++ generišu različit kod i kad rade isto: Fortran prosleđuje argumente po referenci, nizovi imaju deskriptore i column-major raspored, a `PRINT` postaje poziv `_gfortran_st_write`. Na C++ strani su `f2c::` pozivi i drugačiji raspored u memoriji.
- Logika važi samo u jednom smeru. Isti asembler dokazuje ekvivalenciju, ali se skoro nikad ne dobije. Različit asembler ne znači ništa.
- GIMPLE dump (`-fdump-tree-optimized`) smanjuje šum, ali ne rešava problem.

### 2. Poređenje stabala (Fortran AST naspram Clang AST-a)

Ideja: generisani C++ se parsira Clangom i struktura se poredi sa `SemanticModel`-om: broj petlji, promenljive, tipovi.

**Ocena: koristan sanity check, ali ne verifikuje semantiku.**

- Poređenje mora da koristi ista pravila mapiranja Fortran → C++ kao CodeGen. Ako je pravilo pogrešno (npr. semantika `DO` petlje sa negativnim korakom), greška je i u CodeGen-u i u proveri, pa se ne vidi.
- Može da uhvati grube greške (izgubljena naredba, pogrešan tip promenljive), ali to već hvataju snapshot testovi.

### 3. Diferencijalno testiranje na nivou funkcija, sa automatski generisanim harness-om

Ideja: umesto celog programa porede se pojedinačne funkcije i potprogrami, na mnogo ulaza koje generiše mašina.

- Translator iz `SemanticModel`-a zna potpis svake funkcije (tipovi, `intent`, dimenzije nizova), pa **sam pravi harness**. Niko ga ne piše ručno.
- Fortran funkcija se izloži preko `bind(C)` (ISO_C_BINDING), a C++ verzija se linkuje u isti binarni fajl.
- Harness poziva obe sa istim argumentima i poredi povratnu vrednost i `intent(out)`/`intent(inout)` argumente **u binarnom obliku**, ne preko ispisa.
- Ulazi:
  - nasumični, sa fiksnim seed-om (property-based);
  - granične vrednosti po tipu: 0, -1, `huge`, `tiny`, NaN, ±Inf, prazan niz, donja granica različita od 1;
  - coverage-guided fuzzing: libFuzzer (`-fsanitize=fuzzer`) sam traži ulaze koji otvaraju nove grane, pa nađe i slučajeve kojih se čovek ne bi setio.

**Ocena: najveći dobitak za uloženi trud.** Rešava i problem smišljanja ulaza i problem grubog poređenja preko ispisa. Zavisi od podrške za potprograme i funkcije (TODO u planu).

### 4. Sanitizeri kao dodatni oracle

- C++ strana: `-fsanitize=address,undefined`.
- Fortran strana: `-fcheck=all`.

Hvataju greške koje se u izlazu ne vide: izlaz van granica niza koji slučajno ne promeni rezultat, signed overflow (UB u C++, a u Fortranu ne mora da bude), neinicijalizovano čitanje.

**Ocena: skoro besplatno**, jer su to samo dodatne opcije pri kompajliranju u postojećoj verifikaciji.

### 5. Simboličko izvršavanje / bounded model checking

Ideja: isti harness kao u pristupu 3, ali umesto nasumičnih ulaza alat **dokazuje** `f_fortran(x) == f_cpp(x)` za sve ulaze, do neke granice (dužina petlje, veličina niza).

- KLEE radi nad LLVM IR-om. Za Fortran stranu treba `flang` (LLVM Fortran), jer gfortran ne daje LLVM IR.
- CBMC radi nad C/C++, ali ne nad Fortranom.
- Dobro radi za male numeričke funkcije, a za veće broj putanja eksplodira.

**Ocena: ozbiljan, ali skup eksperiment.** Ima smisla na nekoliko izabranih funkcija, ne kao opšte rešenje.

### 6. Mutaciono testiranje same verifikacije

Ideja: meri se koliko verifikacija vredi. U generisani C++ se namerno ubacuju greške (`<` u `<=`, `+1` u `-1`, zamenjena dva argumenta, izbrisana naredba), pa se gleda da li ih verifikacija uhvati.

- Rezultat je broj, npr. „verifikacija hvata 87% ubačenih grešaka”.
- Neuhvaćeni mutanti pokazuju gde fale ulazi ili provere.
- Mutanti idu u fixture-e u `tests/`, ne u `samples/`.

**Ocena: odgovara na pitanje „koliko mogu da verujem verifikaciji”** i daje konkretan broj za izveštaj.

### 7. Lociranje prve razlike (trace)

Ideja: kad verifikacija nađe razliku, prijavi **gde** su se programi razišli, a ne samo da jesu.

- Translator emituje mapu linija Fortran → C++ (ili `#line` direktive u generisanom kodu).
- gdb skripta zaustavlja oba programa na odgovarajućim linijama, poredi lokalne promenljive i prijavi prvu tačku divergencije.

**Ocena: alat za dijagnozu, ne za verifikaciju.** Korisno kad projekti porastu.

## Tolerancija za realne brojeve

Kad se porede vrednosti, a ne ispis:

- **ULP razdaljina** (broj reprezentabilnih vrednosti između dva broja) je bolja mera od fiksnog epsilona, jer ne zavisi od veličine broja. Kombinuje se sa apsolutnim pragom oko nule, gde ULP gubi smisao.
- NaN se posebno tretira: NaN na obe strane je poklapanje.
- Deo razlika ne dolazi od prevoda nego od kompajlera: FMA kontrakcija, redosled sabiranja. Za verifikaciju se obe strane kompajliraju sa `-O0 -ffp-contract=off`, pa razlika postaje signal greške u prevodu, a ne šum.
- Korisniku se prijavljuju nivoi:
  - tačno poklapanje;
  - u toleranciji, uz najveću ULP razliku i mesto gde je nastala;
  - van tolerancije.

## Predlog za Fortran2Cpp

Redosled po odnosu koristi i troška:

| # | Šta | Kad | Trošak |
|---|-----|-----|--------|
| 1 | Sanitizeri (`-fsanitize=address,undefined`, `-fcheck=all`) u postojećoj verifikaciji | odmah | mali |
| 2 | Poređenje realnih brojeva sa tolerancijom (već planirano), uz `-O0 -ffp-contract=off` | odmah | mali |
| 3 | Mutaciono testiranje verifikacije, nekoliko ručno napravljenih mutanata kao fixture-i | posle 1 i 2 | srednji |
| 4 | Auto-generisan harness po funkciji + nasumični ulazi i granične vrednosti, sa poređenjem u binarnom obliku i ULP tolerancijom | kad budu podržani potprogrami i funkcije | srednji |
| 5 | libFuzzer nad harness-om iz koraka 4 | posle 4 | mali, kad 4 postoji |
| 6 | Simboličko izvršavanje (KLEE + flang) na nekoliko funkcija | ako ostane vremena | veliki |

Ne preporučuje se: poređenje asemblera/GIMPLE-a i poređenje Clang AST-a kao metod verifikacije.

Zašto ovim redom:

- Koraci 1 i 2 jačaju postojeći tok bez nove infrastrukture.
- Korak 3 meri koliko je verifikacija dobra pre i posle sledećih koraka, pa se napredak vidi kao broj.
- Koraci 4 i 5 uklanjaju ručno smišljanje ulaza, što je glavni problem sadašnjeg pristupa kod većih projekata.
- Korak 6 je jedini koji daje dokaz, a ne samo uzorak, ali je skup i ograničen na male funkcije.
