#ifndef F2C_IO_HPP
#define F2C_IO_HPP

// List-directed input and output: PRINT *, WRITE(*,*) and READ *.
//
// Translation examples:
//   print *, x, i, 'text'      →  f2c::Print() << x << i << "text";
//   write(*,*) a               →  f2c::Print() << a;          (whole array, by columns)
//   read *, n, x               →  f2c::Read() >> n >> x;
//
// One statement is one temporary object:
//   - Print() ends the line with '\n' at the end of the statement (in the destructor);
//   - Read() starts reading from a NEW line, like Fortran READ. Whatever the previous
//     READ left on its line is skipped.
//
// The output format matches gfortran:
//   INTEGER        42
//   REAL           0.333333343      1.00000000      100000000.      9.99900028E-02
//   DOUBLE         0.33333333333333331      1.0000000000000000E-002
//   LOGICAL        T  F
//   CHARACTER      the content with trailing blanks
// Spacing between items is NOT the same as in gfortran (OutputComparer ignores it),
// but the tokens (numbers and words) are the same.

#include <charconv>
#include <cmath>
#include <concepts>
#include <cstddef>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <iostream>
#include <string>

#include "array.hpp"
#include "strings.hpp"

namespace f2c
{
    namespace detail
    {
        // A real number as in gfortran: exactly `digits` significant digits
        // (9 for REAL, 17 for DOUBLE PRECISION).
        //
        // Rule (measured on gfortran 14):
        //   - if 0.1 <= |x| < 10^digits, it is printed without an exponent:
        //       1.00000000   0.500000000   123.456001   100000000.
        //   - otherwise with an exponent, 2 wide for REAL and 3 wide for DOUBLE:
        //       9.99900028E-02   1.0000000000000000E-002
        inline std::string formatReal(double value, int digits, int exponentWidth)
        {
            if (std::isnan(value))
                return "NaN";
            if (std::isinf(value))
                return value > 0 ? "Infinity" : "-Infinity";

            // The exponent after rounding to `digits` digits (9.9999999999 becomes 1.0E+01),
            // so we do not compute it with log10; we let printf do the rounding.
            char scientific[64];
            std::snprintf(scientific, sizeof scientific, "%.*e", digits - 1, value);
            char* e = std::strchr(scientific, 'e');
            const int exponent = value == 0.0 ? 0 : std::atoi(e + 1);

            if (exponent >= -1 && exponent < digits)
            {
                // Without an exponent: as many decimals as remain up to `digits` significant digits.
                const int decimals = digits - 1 - exponent;
                char fixed[64];
                std::snprintf(fixed, sizeof fixed, "%.*f", decimals, value);
                return decimals == 0 ? std::string(fixed) + '.' : fixed; // gfortran: "100000000."
            }

            // With an exponent: the mantissa from printf, and the exponent rewritten the Fortran way.
            char exponentText[16];
            std::snprintf(exponentText, sizeof exponentText, "E%c%0*d",
                          exponent < 0 ? '-' : '+', exponentWidth, std::abs(exponent));
            return std::string(scientific, e) + exponentText;
        }

        // An input error (end of input, a letter instead of a number...). gfortran then exits
        // with exit code 2, and so do we; the Verifier compares exit codes.
        [[noreturn]] inline void inputError(const std::string& message)
        {
            std::cout.flush();
            std::fprintf(stderr, "f2c: read error: %s\n", message.c_str());
            std::exit(2);
        }
    }

    // -------------------------------------------------------------------------
    // PRINT * / WRITE(*,*)
    // -------------------------------------------------------------------------

    class Print
    {
    public:
        Print() = default;
        Print(const Print&) = delete;            // a copy would print the end of line twice
        Print& operator=(const Print&) = delete;

        // End of the PRINT statement: end of line.
        ~Print() { std::cout << '\n'; }

        Print& operator<<(int value) { return number(std::to_string(value)); }
        Print& operator<<(long value) { return number(std::to_string(value)); }
        Print& operator<<(float value) { return number(detail::formatReal(value, 9, 2)); }
        Print& operator<<(double value) { return number(detail::formatReal(value, 17, 3)); }
        Print& operator<<(bool value) { return number(value ? "T" : "F"); }

        // A literal needs its own overload: without it, "text" (const char*) would be
        // converted to bool and printed as T, because that conversion beats the one to std::string.
        Print& operator<<(const char* value) { return text(value); }
        // This also covers FixedString, which converts itself to const std::string&.
        Print& operator<<(const std::string& value) { return text(value); }

        // A whole array: every element as a separate item, in memory order (by columns).
        template <typename T, int Rank>
        Print& operator<<(const Array<T, Rank>& array)
        {
            for (std::size_t k = 0; k < array.size(); ++k)
                *this << array.element(k);
            return *this;
        }

        // A dummy array: as many elements as its own declaration has.
        template <typename T, int Rank>
        Print& operator<<(const ArrayView<T, Rank>& array)
        {
            for (std::size_t k = 0; k < array.size(); ++k)
                *this << array.element(k);
            return *this;
        }

    private:
        // gfortran puts a space before every item, EXCEPT between two strings:
        //   print *, 'a', 'b', 1, 'c'   →   " ab 1 c"
        Print& number(const std::string& value)
        {
            std::cout << ' ' << value;
            previousWasText_ = false;
            return *this;
        }

        Print& text(const std::string& value)
        {
            std::cout << (previousWasText_ ? "" : " ") << value;
            previousWasText_ = true;
            return *this;
        }

        bool previousWasText_ = false;
    };

    // -------------------------------------------------------------------------
    // READ *
    // -------------------------------------------------------------------------
    //
    // List-directed read rules (checked on gfortran):
    //   - values are separated by blanks and/or a single comma: "1 2", "1,2", "1 , 2";
    //   - if a line does not have enough values, the next line is read;
    //   - every READ starts on a new line (the rest of the previous one is skipped);
    //   - two commas in a row ("1,,3") mean "skip": the variable stays unchanged;
    //   - '/' ends the READ: the remaining variables stay unchanged;
    //   - real numbers may have a 'd' exponent: 2.5d1;
    //   - LOGICAL: T, F, .true., .false. (only the first letter after the dot matters);
    //   - string: 'in quotes' (may contain blanks) or a single word without quotes.

    class Read
    {
    public:
        Read() = default;
        Read(const Read&) = delete;
        Read& operator=(const Read&) = delete;

        // INTEGER, REAL and DOUBLE PRECISION. bool is also "integral" in C++, so it is
        // excluded and has its own overload below.
        template <typename Number>
            requires((std::integral<Number> || std::floating_point<Number>) && !std::same_as<Number, bool>)
        Read& operator>>(Number& target)
        {
            std::string value;
            if (!nextValue(value))
                return *this;

            // Fortran allows 2.5d1 and a leading '+'; std::from_chars understands neither.
            std::string normalized = value;
            for (char& c : normalized)
                if (c == 'd' || c == 'D')
                    c = 'e';
            const char* begin = normalized.data();
            const char* end = begin + normalized.size();
            if (begin != end && *begin == '+')
                ++begin;

            const auto [stop, error] = std::from_chars(begin, end, target);
            if (normalized.empty() || error != std::errc() || stop != end)
                badValue(value, std::integral<Number> ? "INTEGER" : "REAL");
            return *this;
        }

        Read& operator>>(bool& target)
        {
            std::string value;
            if (!nextValue(value))
                return *this;

            // ".true." → 't', "T" → 't'
            const std::size_t first = value.starts_with('.') ? 1 : 0;
            const char letter = first < value.size() ? value[first] : '\0';
            if (letter == 't' || letter == 'T')
                target = true;
            else if (letter == 'f' || letter == 'F')
                target = false;
            else
                badValue(value, "LOGICAL");
            return *this;
        }

        // Assigning to a FixedString pads or truncates to the variable's length by itself.
        Read& operator>>(FixedString& target)
        {
            std::string value;
            if (nextValue(value))
                target = value;
            return *this;
        }

        // read *, a: reads all elements in memory order (by columns).
        template <typename T, int Rank>
        Read& operator>>(Array<T, Rank>& array)
        {
            for (std::size_t k = 0; k < array.size(); ++k)
                *this >> array.element(k);
            return *this;
        }

        // The same for a dummy array; by value, because the view only points to the elements.
        template <typename T, int Rank>
        Read& operator>>(ArrayView<T, Rank> array)
        {
            for (std::size_t k = 0; k < array.size(); ++k)
                *this >> array.element(k);
            return *this;
        }

    private:
        static bool isBlank(char c) { return c == ' ' || c == '\t' || c == '\r'; }
        bool atEndOfLine() const { return position_ >= line_.size(); }
        char current() const { return line_[position_]; }

        // Find the next value and return its text.
        // Returns false if the variable should stay unchanged ("1,,3" or after '/').
        bool nextValue(std::string& value)
        {
            ++itemNumber_;
            if (terminated_)
                return false;

            // Skip blanks; when the line ends, take the next one.
            while (true)
            {
                while (lineLoaded_ && !atEndOfLine() && isBlank(current()))
                    ++position_;
                if (lineLoaded_ && !atEndOfLine())
                    break;
                if (!std::getline(std::cin, line_))
                    detail::inputError("end of input before item " + std::to_string(itemNumber_));
                lineLoaded_ = true;
                position_ = 0;
            }

            if (current() == ',') // a comma right where a value should be: the variable does not change
            {
                ++position_;
                return false;
            }
            if (current() == '/')
            {
                terminated_ = true;
                return false;
            }

            value = (current() == '\'' || current() == '"') ? quotedString() : plainToken();

            // After the value: skip blanks and at most one comma (separator).
            while (!atEndOfLine() && isBlank(current()))
                ++position_;
            if (!atEndOfLine() && current() == ',')
                ++position_;
            return true;
        }

        // 'it''s'  →  it's   (a doubled quote is a single quote)
        std::string quotedString()
        {
            const char quote = line_[position_++];
            std::string value;
            while (!atEndOfLine())
            {
                const char c = line_[position_++];
                if (c != quote)
                    value += c;
                else if (!atEndOfLine() && current() == quote)
                    value += line_[position_++];
                else
                    break; // closing quote
            }
            return value;
        }

        // Everything up to a blank, a comma, '/' or the end of the line.
        std::string plainToken()
        {
            const std::size_t start = position_;
            while (!atEndOfLine() && !isBlank(current()) && current() != ',' && current() != '/')
                ++position_;
            return line_.substr(start, position_ - start);
        }

        [[noreturn]] void badValue(const std::string& value, const char* expectedType)
        {
            detail::inputError("'" + value + "' is not a valid " + expectedType +
                               " (item " + std::to_string(itemNumber_) + ")");
        }

        std::string line_;          // the current input line
        std::size_t position_ = 0;  // how far into the line we are
        bool lineLoaded_ = false;   // whether this READ has already taken a line
        bool terminated_ = false;   // we hit a '/'
        int itemNumber_ = 0;        // item number, for error messages
    };
}

#endif
