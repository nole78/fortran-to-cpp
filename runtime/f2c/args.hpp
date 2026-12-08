#ifndef F2C_ARGS_HPP
#define F2C_ARGS_HPP

// Argument koji nije promenljiva, a parametar potprograma je referenca koja nije const.
//
// Fortran sve argumente prosleđuje po referenci, pa je `call s(2)` ili `call s(a + b)` ispravan
// i kad parametar nema INTENT: potprogram dobija privremenu promenljivu. C++ ne može da veže
// privremenu vrednost za `T&`, pa je CodeGen pakuje u Temporary:
//
//   call s(2)        →  s(Temporary(2));
//   call s(a + b)    →  s(Temporary(a + b));
//   call s((x))      →  s(Temporary(x));        (kopija, x ostaje nepromenjen)
//
// Objekat živi do kraja naredbe (full-expression), dakle duže od poziva.

#include <utility>

namespace f2c
{
    template <typename T>
    class Temporary
    {
    public:
        // Po vrednosti: uvek kopija, i od konstante (const int postaje int).
        explicit Temporary(T value) : value_(std::move(value)) {}

        operator T&() { return value_; }

    private:
        T value_;
    };
}

#endif
