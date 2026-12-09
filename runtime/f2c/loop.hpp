#ifndef F2C_LOOP_HPP
#define F2C_LOOP_HPP

namespace f2c
{

// Broj prolaza DO petlje sa REAL ili DOUBLE PRECISION promenljivom: do x = start, stop, step.
//
// gfortran ga računa kao (stop - start) / step, u tipu promenljive, odsečeno na ceo broj, plus 1.
// Ne računa ga kao (stop - start + step) / step: ta formula (važi za INTEGER) kod realnih brojeva
// daje drugačiji rezultat zbog zaokruživanja (npr. -2.0, -1.2, 0.1 ima 8 prolaza, a ne 9 ili 7).
// Prazna petlja se prepoznaje poređenjem granica sa smerom koraka, ne brojem prolaza.
//
// Svaki argument se računa jednom, pa kraj sa pozivom funkcije ne ide dva puta u izraz.
template <typename T>
long tripCount(T start, T stop, T step)
{
    if (step > 0 ? stop < start : stop > start)
        return 0;
    return static_cast<long>((stop - start) / step) + 1;
}

} // namespace f2c

#endif
