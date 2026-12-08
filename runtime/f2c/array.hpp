#ifndef F2C_ARRAY_HPP
#define F2C_ARRAY_HPP

// f2c::Array<T, Rank>: Fortran niz u C++-u.
//
// Ponaša se kao Fortran niz:
//   - indeksi kreću od donje granice (podrazumevano 1), a ne od 0;
//   - elementi su u memoriji poređani po kolonama (column-major):
//     za m(2,3) redosled je m(1,1), m(2,1), m(1,2), m(2,2), m(1,3), m(2,3);
//   - elementu se pristupa sa a(i) ili m(i, j), kao u Fortranu.
//
// Primeri prevoda:
//   real :: a(5)                  →  f2c::Array<float, 1> a(5);
//   real :: m(2, 3)               →  f2c::Array<float, 2> m(2, 3);
//   real :: z(0:9)                →  f2c::Array<float, 1> z({f2c::Bounds(0, 9)});
//   integer :: g(0:4, -1:1)       →  f2c::Array<int, 2> g({f2c::Bounds(0, 4), f2c::Bounds(-1, 1)});
//   character(len=3) :: names(2)  →  f2c::Array<f2c::FixedString, 1> names({f2c::Bounds(1, 2)}, f2c::FixedString(3));
//   integer :: k(3) = [1, 2, 3]   →  f2c::Array<int, 1> k({f2c::Bounds(1, 3)}, {1, 2, 3});
//
// Elementi su u std::vector-u (heap), jer dummy nizovi (real :: a(n)) imaju veličinu
// poznatu tek u toku rada, a veliki nizovi bi prepunili stek. Vidi docs/odluke.md.
//
// Provera granica radi samo u debug build-u, kad NDEBUG nije definisan.
// To je ekvivalent "gfortran -fcheck=bounds".

#include <array>
#include <cmath>
#include <concepts>
#include <cstddef>
#include <cstdio>
#include <cstdlib>
#include <initializer_list>
#include <iostream>
#include <limits>
#include <type_traits>
#include <utility>
#include <vector>

namespace f2c
{
    // Granice jedne dimenzije, kao Fortranski zapis "lower:upper", npr. 0:9.
    struct Bounds
    {
        long lower;
        long upper;

        Bounds(long lowerBound, long upperBound) : lower(lowerBound), upper(upperBound) {}

        // Broj elemenata. Fortran dozvoljava prazan niz (npr. 5:4), pa je najmanje 0;
        // negativan broj bi kao veličina vektora postao ogroman size_t.
        long length() const { return upper >= lower ? upper - lower + 1 : 0; }
    };

    namespace detail
    {
        // Omotač oko jednog elementa. Postoji samo zbog std::vector<bool>: on je u C++-u
        // specijalan (pakuje bitove) i ne može da vrati bool&, pa LOGICAL nizovi ne bi radili.
        // std::vector<Cell<bool>> je običan vektor, pa je cell.value pravi bool&.
        template <typename T>
        struct Cell
        {
            T value;
        };

        template <std::size_t Rank>
        std::size_t countElements(const std::array<Bounds, Rank>& bounds)
        {
            std::size_t count = 1;
            for (const Bounds& b : bounds)
                count *= static_cast<std::size_t>(b.length());
            return count;
        }

        // U release build-u (-DNDEBUG) telo je prazno, pa provera ne košta ništa.
        inline void checkIndex([[maybe_unused]] const Bounds& b, [[maybe_unused]] std::size_t dim,
                               [[maybe_unused]] long index)
        {
        #ifndef NDEBUG
            if (index < b.lower || index > b.upper)
            {
                // Prvo ispiši ono što je program već napisao, inače se izgubi pri abort-u.
                std::cout.flush();
                std::fprintf(stderr, "f2c: indeks %ld van granica [%ld:%ld] u dimenziji %zu\n",
                             index, b.lower, b.upper, dim + 1);
                std::abort();
            }
        #endif
        }

        // SIZE(a, dim): dužina jedne dimenzije; dim kreće od 1 i proverava se kao indeks.
        template <std::size_t Rank>
        std::size_t extent(const std::array<Bounds, Rank>& bounds, int dimension)
        {
            checkIndex(Bounds(1, Rank), 0, dimension);
            return static_cast<std::size_t>(bounds[dimension - 1].length());
        }

        // SUM: sabira redom po kolonama, u tipu elementa. Za prazan niz je 0.
        template <typename T, typename Source>
        T sum(const Source& source)
        {
            T total{};
            for (std::size_t k = 0; k < source.size(); ++k)
                total += source.element(k);
            return total;
        }

        // MAXVAL i MINVAL kao gfortran: NaN se preskače (sve NaN daje NaN), od jednakih (0.0 i -0.0)
        // ostaje prvi, a prazan niz daje najmanju (MAXVAL) odnosno najveću (MINVAL) vrednost tipa.
        template <typename T, typename Source, typename Better>
        T extreme(const Source& source, T ifEmpty, Better better)
        {
            T result = ifEmpty;
            bool found = false;
            for (std::size_t k = 0; k < source.size(); ++k)
            {
                const T value = source.element(k);
                if constexpr (std::is_floating_point_v<T>)
                {
                    if (std::isnan(value))
                        continue;
                }
                if (!found || better(value, result))
                {
                    result = value;
                    found = true;
                }
            }
            if constexpr (std::is_floating_point_v<T>)
            {
                if (!found && source.size() > 0)
                    return std::numeric_limits<T>::quiet_NaN();
            }
            return result;
        }

        template <typename T, typename Source>
        T maxval(const Source& source)
        {
            return extreme<T>(source, std::numeric_limits<T>::lowest(), [](T a, T b) { return a > b; });
        }

        template <typename T, typename Source>
        T minval(const Source& source)
        {
            return extreme<T>(source, std::numeric_limits<T>::max(), [](T a, T b) { return a < b; });
        }

        // Pretvara Fortran indekse u redni broj elementa u memoriji.
        //
        // Po kolonama: prva dimenzija se menja najbrže. Korak (stride) dimenzije je
        // koliko elemenata se preskoči kad se njen indeks poveća za 1:
        //   dimenzija 1: korak 1
        //   dimenzija 2: korak = dužina dimenzije 1
        //   dimenzija 3: korak = dužina dim. 1 · dužina dim. 2 ...
        //
        // Primer, m(2, 3) i element m(2, 2):  (2-1)·1 + (2-1)·2 = 3
        template <std::size_t Rank>
        std::size_t position(const std::array<Bounds, Rank>& bounds, const std::array<long, Rank>& indices)
        {
            std::size_t pos = 0;
            std::size_t stride = 1;
            for (std::size_t dim = 0; dim < Rank; ++dim)
            {
                checkIndex(bounds[dim], dim, indices[dim]);
                pos += static_cast<std::size_t>(indices[dim] - bounds[dim].lower) * stride;
                stride *= static_cast<std::size_t>(bounds[dim].length());
            }
            return pos;
        }
    }

    template <typename T, int Rank>
    class ArrayView;

    template <typename T, int Rank>
    class Array
    {
        static_assert(Rank >= 1, "niz mora imati bar jednu dimenziju");

    public:
        // Samo dužine, donje granice su 1:  Array<float, 2> m(2, 3)  ↔  real :: m(2, 3)
        // explicit: bez njega bi "Array<float, 1> a = 5;" ili poziv f(7) tiho napravili niz.
        template <std::integral... Length>
            requires(sizeof...(Length) == Rank)
        explicit Array(Length... lengths)
            : Array({Bounds(1, static_cast<long>(lengths))...})
        {
        }

        // Granice svake dimenzije i, po želji, početna vrednost elemenata.
        // Početna vrednost je obavezna za nizove stringova, jer svaki element mora da zna
        // svoju dužinu; za brojeve je podrazumevano 0, a za LOGICAL false.
        explicit Array(const std::array<Bounds, Rank>& bounds, const T& initial = T())
            : bounds_(bounds), elements_(detail::countElements(bounds), detail::Cell<T>{initial})
        {
        }

        // Granice i vrednosti redom po kolonama:  integer :: k(3) = [1, 2, 3].
        // Spisak u vitičastim zagradama uvek bira ovaj konstruktor, i sa jednom vrednošću ({7});
        // vrednost bez zagrada (7) bira gornji, koji je upisuje u sve elemente.
        // Broj vrednosti mora da bude jednak broju elemenata; proverava se kao i indeksi.
        explicit Array(const std::array<Bounds, Rank>& bounds, std::initializer_list<T> values)
            : bounds_(bounds)
        {
            checkValueCount(values.size(), detail::countElements(bounds));
            elements_.reserve(values.size());
            for (const T& value : values)
                elements_.push_back(detail::Cell<T>{value});
        }

        // Pristup elementu: a(i), m(i, j)... Prima tačno Rank celih brojeva.
        // Verzija bez const je za upis (a(i) = 5), a const za čitanje iz nizova
        // koji se ne menjaju (INTENT(IN) argumenti su const Array&).
        template <std::integral... Index>
            requires(sizeof...(Index) == Rank)
        T& operator()(Index... indices)
        {
            return elements_[position({static_cast<long>(indices)...})].value;
        }

        template <std::integral... Index>
            requires(sizeof...(Index) == Rank)
        const T& operator()(Index... indices) const
        {
            return elements_[position({static_cast<long>(indices)...})].value;
        }

        // Granice; dimension kreće od 1, kao u Fortranu (LBOUND(a, 1), UBOUND(m, 2)).
        long lowerBound(int dimension) const { return bounds_[dimension - 1].lower; }
        long upperBound(int dimension) const { return bounds_[dimension - 1].upper; }

        // Ukupan broj elemenata, kao SIZE(a), i dužina jedne dimenzije, kao SIZE(a, dim).
        std::size_t size() const { return elements_.size(); }
        std::size_t size(int dimension) const { return detail::extent(bounds_, dimension); }

        // SUM(a), MAXVAL(a), MINVAL(a); samo za brojeve.
        T sum() const { return detail::sum<T>(*this); }
        T maxval() const { return detail::maxval<T>(*this); }
        T minval() const { return detail::minval<T>(*this); }

        // a = 0  (ista vrednost u sve elemente)
        void fill(const T& value)
        {
            for (auto& cell : elements_)
                cell.value = value;
        }

        // k-ti element redom iz memorije (po kolonama), k od 0. Za "print *, a" i "read *, a".
        T& element(std::size_t k) { return elements_[k].value; }
        const T& element(std::size_t k) const { return elements_[k].value; }

    private:
        // Pogled deli elemente niza (dummy argument).
        template <typename, int>
        friend class ArrayView;

        // gfortran niz sa pogrešnim brojem vrednosti ne kompajlira; ovde se to vidi tek pri pokretanju.
        static void checkValueCount([[maybe_unused]] std::size_t values, [[maybe_unused]] std::size_t elements)
        {
        #ifndef NDEBUG
            if (values != elements)
            {
                std::cout.flush();
                std::fprintf(stderr, "f2c: %zu vrednosti za niz od %zu elemenata\n", values, elements);
                std::abort();
            }
        #endif
        }

        std::size_t position(const std::array<long, Rank>& indices) const
        {
            return detail::position(bounds_, indices);
        }

        std::array<Bounds, Rank> bounds_;          // granice svake dimenzije
        std::vector<detail::Cell<T>> elements_;    // svi elementi, po kolonama
    };

    // f2c::ArrayView<T, Rank>: dummy argument koji je niz.
    //
    // Fortran dummy niz ima granice iz SVOJE deklaracije, a elemente stvarnog argumenta:
    // za v(0:4) prosleđen u "integer :: a(5)" element a(1) je v(0). Pogled zato ne poseduje
    // elemente, nego pamti gde su (upis kroz njega menja original) i svoje granice.
    //
    //   subroutine s(a, n)           →  void s(ArrayView<int, 1> a, const int& n)
    //       integer :: a(n)          →  {
    //                                       a.setBounds({Bounds(1, n)});
    //
    // INTENT(IN) je ArrayView<const int, 1>. Stvarni argument sme da ima više elemenata i drugi
    // rang (pogled vidi prvih toliko, redom po kolonama), ali ne i manje: to se u debug
    // build-u prijavljuje kao indeks van granica.
    template <typename T, int Rank>
    class ArrayView
    {
        static_assert(Rank >= 1, "niz mora imati bar jednu dimenziju");

        using Element = std::remove_const_t<T>;
        using Cell = std::conditional_t<std::is_const_v<T>, const detail::Cell<Element>, detail::Cell<Element>>;

    public:
        // Bez explicit: poziv s(v) sam pravi pogled na niz v.
        template <int Other>
            requires(!std::is_const_v<T>)
        ArrayView(Array<Element, Other>& source)
            : cells_(source.elements_.data()), available_(source.size()),
              bounds_(initialBounds(source.bounds_, source.size()))
        {
        }

        template <int Other>
            requires std::is_const_v<T>
        ArrayView(const Array<Element, Other>& source)
            : cells_(source.elements_.data()), available_(source.size()),
              bounds_(initialBounds(source.bounds_, source.size()))
        {
        }

        // Od drugog pogleda, kad procedura prosleđuje svoj dummy niz dalje. Pogled na const
        // elemente može da nastane od oba, a pogled koji menja samo od pogleda koji menja.
        template <typename U, int Other>
            requires(std::same_as<std::remove_const_t<U>, Element> && (std::is_const_v<T> || !std::is_const_v<U>))
        ArrayView(const ArrayView<U, Other>& source)
            : cells_(source.cells_), available_(source.size()),
              bounds_(initialBounds(source.bounds_, source.size()))
        {
        }

        // Granice iz deklaracije dummy argumenta.
        void setBounds(const std::array<Bounds, Rank>& bounds)
        {
            checkFits(detail::countElements(bounds));
            bounds_ = bounds;
        }

        // INTENT(IN) niz prosleđen parametru bez INTENT-a: gfortran prosleđuje iste elemente.
        ArrayView<Element, Rank> asMutable() const
        {
            return ArrayView<Element, Rank>(const_cast<detail::Cell<Element>*>(cells_), size(), bounds_);
        }

        template <std::integral... Index>
            requires(sizeof...(Index) == Rank)
        T& operator()(Index... indices) const
        {
            return cells_[detail::position(bounds_, {static_cast<long>(indices)...})].value;
        }

        long lowerBound(int dimension) const { return bounds_[dimension - 1].lower; }
        long upperBound(int dimension) const { return bounds_[dimension - 1].upper; }
        std::size_t size() const { return detail::countElements(bounds_); }
        std::size_t size(int dimension) const { return detail::extent(bounds_, dimension); }
        Element sum() const { return detail::sum<Element>(*this); }
        Element maxval() const { return detail::maxval<Element>(*this); }
        Element minval() const { return detail::minval<Element>(*this); }
        T& element(std::size_t k) const { return cells_[k].value; }

    private:
        template <typename, int>
        friend class ArrayView;

        ArrayView(Cell* cells, std::size_t available, const std::array<Bounds, Rank>& bounds)
            : cells_(cells), available_(available), bounds_(bounds)
        {
        }

        // Pre setBounds: granice izvora, a za drugi rang svi elementi u prvoj dimenziji.
        template <std::size_t Other>
        static std::array<Bounds, Rank> initialBounds(const std::array<Bounds, Other>& source, std::size_t count)
        {
            return [&]<std::size_t... Dim>(std::index_sequence<Dim...>)
            {
                if constexpr (Other == Rank)
                    return std::array<Bounds, Rank>{source[Dim]...};
                else
                    return std::array<Bounds, Rank>{Bounds(1, Dim == 0 ? static_cast<long>(count) : 1)...};
            }(std::make_index_sequence<Rank>());
        }

        void checkFits([[maybe_unused]] std::size_t elements) const
        {
        #ifndef NDEBUG
            if (elements > available_)
            {
                std::cout.flush();
                std::fprintf(stderr, "f2c: dummy niz od %zu elemenata za argument od %zu\n", elements, available_);
                std::abort();
            }
        #endif
        }

        Cell* cells_;                      // elementi stvarnog argumenta
        std::size_t available_;            // koliko ih argument ima
        std::array<Bounds, Rank> bounds_;  // granice iz deklaracije
    };
}

#endif
