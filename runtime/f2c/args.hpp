#ifndef F2C_ARGS_HPP
#define F2C_ARGS_HPP

// An argument that is not a variable, while the subroutine parameter is a non-const reference.
//
// Fortran passes every argument by reference, so `call s(2)` or `call s(a + b)` is valid
// even when the parameter has no INTENT: the subroutine gets a temporary variable. C++ cannot bind
// a temporary to `T&`, so CodeGen wraps it in Temporary:
//
//   call s(2)        →  s(Temporary(2));
//   call s(a + b)    →  s(Temporary(a + b));
//   call s((x))      →  s(Temporary(x));        (a copy, x stays unchanged)
//
// The object lives until the end of the statement (full-expression), i.e. longer than the call.

#include <utility>

namespace f2c
{
    template <typename T>
    class Temporary
    {
    public:
        // By value: always a copy, even of a constant (const int becomes int).
        explicit Temporary(T value) : value_(std::move(value)) {}

        operator T&() { return value_; }

    private:
        T value_;
    };
}

#endif
