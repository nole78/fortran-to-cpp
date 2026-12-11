#ifndef F2C_LOOP_HPP
#define F2C_LOOP_HPP

namespace f2c
{

// Trip count of a DO loop with a REAL or DOUBLE PRECISION variable: do x = start, stop, step.
//
// gfortran computes it as (stop - start) / step, in the variable's type, truncated to an integer, plus 1.
// It does not compute it as (stop - start + step) / step: that formula (valid for INTEGER) gives a
// different result for reals because of rounding (e.g. -2.0, -1.2, 0.1 has 8 iterations, not 9 or 7).
// An empty loop is detected by comparing the bounds with the direction of the step, not by the trip count.
//
// Every argument is evaluated once, so an end with a function call does not end up in the expression twice.
template <typename T>
long tripCount(T start, T stop, T step)
{
    if (step > 0 ? stop < start : stop > start)
        return 0;
    return static_cast<long>((stop - start) / step) + 1;
}

} // namespace f2c

#endif
