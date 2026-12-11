#ifndef F2C_ARRAY_HPP
#define F2C_ARRAY_HPP

// f2c::Array<T, Rank>: a Fortran array in C++.
//
// It behaves like a Fortran array:
//   - indices start at the lower bound (1 by default), not at 0;
//   - elements are laid out in memory by columns (column-major):
//     for m(2,3) the order is m(1,1), m(2,1), m(1,2), m(2,2), m(1,3), m(2,3);
//   - an element is accessed with a(i) or m(i, j), as in Fortran.
//
// Translation examples:
//   real :: a(5)                  →  f2c::Array<float, 1> a(5);
//   real :: m(2, 3)               →  f2c::Array<float, 2> m(2, 3);
//   real :: z(0:9)                →  f2c::Array<float, 1> z({f2c::Bounds(0, 9)});
//   integer :: g(0:4, -1:1)       →  f2c::Array<int, 2> g({f2c::Bounds(0, 4), f2c::Bounds(-1, 1)});
//   character(len=3) :: names(2)  →  f2c::Array<f2c::FixedString, 1> names({f2c::Bounds(1, 2)}, f2c::FixedString(3));
//   integer :: k(3) = [1, 2, 3]   →  f2c::Array<int, 1> k({f2c::Bounds(1, 3)}, {1, 2, 3});
//
// Elements live in a std::vector (heap), because dummy arrays (real :: a(n)) have a size
// known only at run time, and large arrays would overflow the stack. See docs/decisions.md.
//
// Bounds checking works only in debug builds, when NDEBUG is not defined.
// It is the equivalent of "gfortran -fcheck=bounds".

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
    // Bounds of one dimension, like the Fortran notation "lower:upper", e.g. 0:9.
    struct Bounds
    {
        long lower;
        long upper;

        Bounds(long lowerBound, long upperBound) : lower(lowerBound), upper(upperBound) {}

        // Number of elements. Fortran allows an empty array (e.g. 5:4), so the minimum is 0;
        // a negative number as a vector size would become a huge size_t.
        long length() const { return upper >= lower ? upper - lower + 1 : 0; }
    };

    namespace detail
    {
        // A wrapper around one element. It exists only because of std::vector<bool>: in C++ it is
        // special (it packs bits) and cannot return a bool&, so LOGICAL arrays would not work.
        // std::vector<Cell<bool>> is an ordinary vector, so cell.value is a real bool&.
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

        // In a release build (-DNDEBUG) the body is empty, so the check costs nothing.
        inline void checkIndex([[maybe_unused]] const Bounds& b, [[maybe_unused]] std::size_t dim,
                               [[maybe_unused]] long index)
        {
        #ifndef NDEBUG
            if (index < b.lower || index > b.upper)
            {
                // First flush what the program has already written, otherwise it is lost on abort.
                std::cout.flush();
                std::fprintf(stderr, "f2c: index %ld out of bounds [%ld:%ld] in dimension %zu\n",
                             index, b.lower, b.upper, dim + 1);
                std::abort();
            }
        #endif
        }

        // SIZE(a, dim): the extent of one dimension; dim starts at 1 and is checked like an index.
        template <std::size_t Rank>
        std::size_t extent(const std::array<Bounds, Rank>& bounds, int dimension)
        {
            checkIndex(Bounds(1, Rank), 0, dimension);
            return static_cast<std::size_t>(bounds[dimension - 1].length());
        }

        // SUM: adds in column order, in the element type. 0 for an empty array.
        template <typename T, typename Source>
        T sum(const Source& source)
        {
            T total{};
            for (std::size_t k = 0; k < source.size(); ++k)
                total += source.element(k);
            return total;
        }

        // MAXVAL and MINVAL as in gfortran: NaN is skipped (all NaN gives NaN), of equal values (0.0 and -0.0)
        // the first is kept, and an empty array gives the lowest (MAXVAL) or highest (MINVAL) value of the type.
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

        // Converts Fortran indices to the element's position in memory.
        //
        // By columns: the first dimension changes fastest. A dimension's stride is
        // how many elements are skipped when its index increases by 1:
        //   dimension 1: stride 1
        //   dimension 2: stride = extent of dimension 1
        //   dimension 3: stride = extent of dim. 1 · extent of dim. 2 ...
        //
        // Example, m(2, 3) and element m(2, 2):  (2-1)·1 + (2-1)·2 = 3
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
        static_assert(Rank >= 1, "an array must have at least one dimension");

    public:
        // Extents only, lower bounds are 1:  Array<float, 2> m(2, 3)  ↔  real :: m(2, 3)
        // explicit: without it, "Array<float, 1> a = 5;" or a call f(7) would silently create an array.
        template <std::integral... Length>
            requires(sizeof...(Length) == Rank)
        explicit Array(Length... lengths)
            : Array({Bounds(1, static_cast<long>(lengths))...})
        {
        }

        // Bounds of every dimension and, optionally, the initial value of the elements.
        // The initial value is required for arrays of strings, because every element must know
        // its length; for numbers it defaults to 0, and for LOGICAL to false.
        explicit Array(const std::array<Bounds, Rank>& bounds, const T& initial = T())
            : bounds_(bounds), elements_(detail::countElements(bounds), detail::Cell<T>{initial})
        {
        }

        // Bounds and values in column order:  integer :: k(3) = [1, 2, 3].
        // A braced list always selects this constructor, even with a single value ({7});
        // a value without braces (7) selects the one above, which writes it into every element.
        // The number of values must equal the number of elements; it is checked like the indices.
        explicit Array(const std::array<Bounds, Rank>& bounds, std::initializer_list<T> values)
            : bounds_(bounds)
        {
            checkValueCount(values.size(), detail::countElements(bounds));
            elements_.reserve(values.size());
            for (const T& value : values)
                elements_.push_back(detail::Cell<T>{value});
        }

        // Element access: a(i), m(i, j)... Takes exactly Rank integers.
        // The non-const version is for writing (a(i) = 5), and the const one for reading arrays
        // that do not change (INTENT(IN) arguments are const Array&).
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

        // Bounds; dimension starts at 1, as in Fortran (LBOUND(a, 1), UBOUND(m, 2)).
        long lowerBound(int dimension) const { return bounds_[dimension - 1].lower; }
        long upperBound(int dimension) const { return bounds_[dimension - 1].upper; }

        // Total number of elements, like SIZE(a), and the extent of one dimension, like SIZE(a, dim).
        std::size_t size() const { return elements_.size(); }
        std::size_t size(int dimension) const { return detail::extent(bounds_, dimension); }

        // SUM(a), MAXVAL(a), MINVAL(a); numbers only.
        T sum() const { return detail::sum<T>(*this); }
        T maxval() const { return detail::maxval<T>(*this); }
        T minval() const { return detail::minval<T>(*this); }

        // a = 0  (the same value in every element)
        void fill(const T& value)
        {
            for (auto& cell : elements_)
                cell.value = value;
        }

        // The k-th element in memory order (by columns), k from 0. For "print *, a" and "read *, a".
        T& element(std::size_t k) { return elements_[k].value; }
        const T& element(std::size_t k) const { return elements_[k].value; }

    private:
        // A view shares the array's elements (dummy argument).
        template <typename, int>
        friend class ArrayView;

        // gfortran does not compile an array with the wrong number of values; here it shows up only at run time.
        static void checkValueCount([[maybe_unused]] std::size_t values, [[maybe_unused]] std::size_t elements)
        {
        #ifndef NDEBUG
            if (values != elements)
            {
                std::cout.flush();
                std::fprintf(stderr, "f2c: %zu values for an array of %zu elements\n", values, elements);
                std::abort();
            }
        #endif
        }

        std::size_t position(const std::array<long, Rank>& indices) const
        {
            return detail::position(bounds_, indices);
        }

        std::array<Bounds, Rank> bounds_;          // bounds of every dimension
        std::vector<detail::Cell<T>> elements_;    // all elements, by columns
    };

    // f2c::ArrayView<T, Rank>: a dummy argument that is an array.
    //
    // A Fortran dummy array has the bounds from ITS OWN declaration, but the elements of the actual argument:
    // for v(0:4) passed to "integer :: a(5)", element a(1) is v(0). The view therefore does not own
    // the elements; it remembers where they are (writing through it changes the original) and its own bounds.
    //
    //   subroutine s(a, n)           →  void s(ArrayView<int, 1> a, const int& n)
    //       integer :: a(n)          →  {
    //                                       a.setBounds({Bounds(1, n)});
    //
    // INTENT(IN) is ArrayView<const int, 1>. The actual argument may have more elements and a different
    // rank (the view sees the first ones, in column order), but not fewer: in a debug
    // build that is reported as an out-of-bounds index.
    template <typename T, int Rank>
    class ArrayView
    {
        static_assert(Rank >= 1, "an array must have at least one dimension");

        using Element = std::remove_const_t<T>;
        using Cell = std::conditional_t<std::is_const_v<T>, const detail::Cell<Element>, detail::Cell<Element>>;

    public:
        // Not explicit: the call s(v) creates a view of the array v by itself.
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

        // From another view, when a procedure passes its dummy array on. A view of const
        // elements can be created from either, and a mutable view only from a mutable view.
        template <typename U, int Other>
            requires(std::same_as<std::remove_const_t<U>, Element> && (std::is_const_v<T> || !std::is_const_v<U>))
        ArrayView(const ArrayView<U, Other>& source)
            : cells_(source.cells_), available_(source.size()),
              bounds_(initialBounds(source.bounds_, source.size()))
        {
        }

        // Bounds from the dummy argument's declaration.
        void setBounds(const std::array<Bounds, Rank>& bounds)
        {
            checkFits(detail::countElements(bounds));
            bounds_ = bounds;
        }

        // An INTENT(IN) array passed to a parameter without INTENT: gfortran passes the same elements.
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

        // Before setBounds: the source's bounds, and for a different rank all elements in the first dimension.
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
                std::fprintf(stderr, "f2c: dummy array of %zu elements for an argument of %zu\n", elements, available_);
                std::abort();
            }
        #endif
        }

        Cell* cells_;                      // elements of the actual argument
        std::size_t available_;            // how many the argument has
        std::array<Bounds, Rank> bounds_;  // bounds from the declaration
    };
}

#endif
