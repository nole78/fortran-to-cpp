// A DELIBERATELY BROKEN copy of Fixtures/demo-runtime/main.cpp, for VerifierTests.
// The bug: the loop in scale() skips the last element (k <= 3 instead of k <= 4).
// A hand-written translation of main.f90, the way CodeGen would generate it.
// Every block has the Fortran original in a comment.
#include "f2c/runtime.hpp"

using namespace f2c;

// subroutine scale(x, factor)
//   real, intent(inout) :: x(0:4)     → a reference, because the subroutine modifies the array
//   integer, intent(in) :: factor     → a const reference
void scale(Array<float, 1>& x, const int& factor)
{
    int k = 0;
    for (k = 0; k <= 3; ++k) {
        x(k) = x(k) * static_cast<float>(factor);
    }
}

// double precision function mean(x)
//   real, intent(in) :: x(0:4)
double mean(const Array<float, 1>& x)
{
    double result = 0;  // the result variable (in Fortran it has the same name as the function)
    int k = 0;
    result = 0.0;
    for (k = 0; k <= 4; ++k) {
        result = result + static_cast<double>(x(k));
    }
    result = result / 5;
    return result;
}

int main()
{
    int n = 0, i = 0, j = 0;
    Array<float, 1> v({Bounds(0, 4)});  // real :: v(0:4)
    Array<float, 2> m(2, 3);                 // real :: m(2, 3)
    double avg = 0;
    bool ok = false;
    FixedString name(5);                     // character(len=5) :: name

    // read *, n  /  if (n <= 0) ... stop 1
    Read() >> n;
    if (n <= 0) {
        Print() << "n mora biti pozitivan";
        stop(1);
    }
    Read() >> v;
    Read() >> name;

    // m(i, j) = 10 * i + j
    for (j = 1; j <= 3; ++j) {
        for (i = 1; i <= 2; ++i) {
            m(i, j) = static_cast<float>(10 * i + j);
        }
    }
    Print() << "m:" << m;

    // call scale(v, n)  /  avg = mean(v)
    scale(v, n);
    Print() << "v * n:" << v;
    avg = mean(v);
    Print() << "prosek:" << avg;

    // 1.0 is REAL (float), 1.0d0 is DOUBLE PRECISION (double)
    Print() << "real, double:" << 1.0f / 3.0f << 1.0 / 3.0;

    // 2**10, 2**(-1), 1.5**2, 2.0**0.5
    Print() << "stepeni:" << ipow(2, 10) << ipow(2, -1)
                 << ipow(1.5f, 2) << rpow(2.0f, 0.5f);

    // ok = name == 'Ana'  (trailing blanks do not count)
    ok = name == "Ana";
    Print() << "ime: [" << name << "] isto kao Ana: " << ok;
    name = "Aleksandra";
    Print() << "odseceno: [" << name << "]";
    Print() << "spojeno: " << concat("Fort", "ran");
}
