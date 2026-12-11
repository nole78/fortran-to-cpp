#ifndef F2C_OPS_HPP
#define F2C_OPS_HPP

// Operations C++ lacks or does differently: the ** operator and integer SIGN.
//
//   i ** n   (both INTEGER)             →  f2c::ipow(i, n)    int result
//   x ** n   (x REAL/DOUBLE, n INTEGER) →  f2c::ipow(x, n)    float/double result
//   x ** y   (both real)                →  f2c::rpow(x, y)
//
// CodeGen first reduces mixed types (e.g. REAL ** DOUBLE) to a common type, as Fortran does.
//
// The behavior was checked against gfortran:
//   2 ** (-1) = 0,  (-1) ** (-3) = -1,  0 ** (-1) = 0,  2 ** 31 = -2147483648 (overflow)
//   2.0 ** (-2) = 0.25,  0.0 ** (-1) = Infinity

#include <cmath>
#include <concepts>

namespace f2c
{
    // SIGN(a, b) for INTEGER: |a| with the sign of b, and b = 0 counts as positive. For reals there is std::copysign.
    // Computed in unsigned, so SIGN(-2147483648, 1) is not undefined behavior.
    inline int intSign(int value, int sign)
    {
        const unsigned magnitude = value < 0 ? 0u - static_cast<unsigned>(value) : static_cast<unsigned>(value);
        return static_cast<int>(sign < 0 ? 0u - magnitude : magnitude);
    }

    // INTEGER ** INTEGER
    inline int ipow(int base, int exponent)
    {
        if (exponent < 0)
        {
            // Integer 1 / base^n: that is 0, except for base = 1 and base = -1.
            if (base == 1)
                return 1;
            if (base == -1)
                return exponent % 2 == 0 ? 1 : -1;
            return 0;
        }

        // Squaring and multiplying: for n = 13 (binary 1101) it takes 4 steps instead of 13 multiplications.
        // Computed in unsigned, because signed int overflow is undefined behavior in C++,
        // while gfortran "wraps around" (2 ** 31 = -2147483648). Unsigned gives the same result.
        unsigned result = 1;
        unsigned factor = static_cast<unsigned>(base);
        for (unsigned remaining = static_cast<unsigned>(exponent); remaining > 0; remaining >>= 1)
        {
            if (remaining & 1u)
                result *= factor;
            factor *= factor;
        }
        return static_cast<int>(result);
    }

    // REAL ** INTEGER and DOUBLE PRECISION ** INTEGER (Real is float or double).
    template <std::floating_point Real>
    Real ipow(Real base, int exponent)
    {
        // A positive exponent as unsigned, so that -2147483648 also works without overflow.
        const unsigned magnitude = exponent < 0 ? 0u - static_cast<unsigned>(exponent)
                                                : static_cast<unsigned>(exponent);
        Real result = 1;
        Real factor = base;
        for (unsigned remaining = magnitude; remaining > 0; remaining >>= 1)
        {
            if (remaining & 1u)
                result *= factor;
            factor *= factor;
        }
        // x ** (-n) = 1 / x^n; for x = 0 that is Infinity, the same as gfortran.
        return exponent < 0 ? Real(1) / result : result;
    }

    // REAL ** REAL and DOUBLE ** DOUBLE. For a real exponent there is no way to do it by multiplying
    // (x ** 2.5 is exp(2.5 · ln x)), so std::pow is the only sensible option here.
    template <std::floating_point Real>
    Real rpow(Real base, Real exponent)
    {
        return std::pow(base, exponent);
    }
}

#endif
