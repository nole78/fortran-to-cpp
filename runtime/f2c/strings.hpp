#ifndef F2C_STRINGS_HPP
#define F2C_STRINGS_HPP

// Fixed-length Fortran strings: f2c::FixedString.
//
// CHARACTER(len=5) :: s ALWAYS has exactly 5 characters:
//   s = 'ab'         →  "ab   "  (padded with blanks)
//   s = 'abcdefg'    →  "abcde"  (the excess is truncated)
//   'ab' == 'ab   '  is true     (the shorter string is padded with blanks when comparing)
//
// Translation examples:
//   character(len=5) :: s     →  f2c::FixedString s(5);
//   character :: c            →  f2c::FixedString c(1);
//   s = 'ab'                  →  s = "ab";
//   s == t, s < t, s /= 'x'   →  s == t, s < t, s != "x"   (the operators work directly)
//   s // t                    →  f2c::concat(s, t)
//
// The length is kept at run time (not as a template parameter), because a dummy argument
// character(len=*) takes its length from the actual argument: character(len=*) :: s → FixedString& s.

#include <algorithm>
#include <compare>
#include <cstddef>
#include <string>

namespace f2c
{
    // Fortran comparison: the shorter string is padded with blanks to the length of the longer one,
    // then they are compared character by character. Returns <0, 0 or >0, like std::strcmp.
    inline int compare(const std::string& left, const std::string& right)
    {
        const std::size_t length = std::max(left.size(), right.size());
        for (std::size_t i = 0; i < length; ++i)
        {
            const unsigned char a = i < left.size() ? static_cast<unsigned char>(left[i]) : ' ';
            const unsigned char b = i < right.size() ? static_cast<unsigned char>(right[i]) : ' ';
            if (a != b)
                return a < b ? -1 : 1;
        }
        return 0;
    }

    // s // t: the result has length len(s) + len(t), including the trailing blanks of s.
    inline std::string concat(const std::string& left, const std::string& right)
    {
        return left + right;
    }

    class FixedString
    {
    public:
        // character(len=n) :: s  →  n razmaka
        explicit FixedString(std::size_t length) : text_(length, ' ') {}

        // character(len=n) :: s = 'abc'
        FixedString(std::size_t length, const std::string& initial) : text_(length, ' ')
        {
            assign(initial);
        }

        FixedString(const FixedString&) = default;

        // Assignment does NOT change the length of the left-hand string. The default assignment would
        // (it would also copy the length of the right-hand one), so it is written by hand.
        FixedString& operator=(const FixedString& other)
        {
            assign(other.text_);
            return *this;
        }

        // Also accepts a literal: s = "ab" creates the std::string automatically.
        FixedString& operator=(const std::string& value)
        {
            assign(value);
            return *this;
        }

        std::size_t length() const { return text_.size(); }

        // The content with all trailing blanks, as Fortran prints it.
        const std::string& str() const { return text_; }

        // A FixedString can be passed anywhere a const std::string& is expected
        // (compare, concat, Print...).
        operator const std::string&() const { return text_; }

        // Comparison by the Fortran rule. From == and <=>, C++20 derives !=, <, <=, >, >=
        // and the reversed order ("ab" == s) by itself, so we do not write all 12 operators.
        friend bool operator==(const FixedString& a, const FixedString& b) { return compare(a.text_, b.text_) == 0; }
        friend bool operator==(const FixedString& a, const std::string& b) { return compare(a.text_, b) == 0; }
        friend std::strong_ordering operator<=>(const FixedString& a, const FixedString& b) { return compare(a.text_, b.text_) <=> 0; }
        friend std::strong_ordering operator<=>(const FixedString& a, const std::string& b) { return compare(a.text_, b) <=> 0; }

    private:
        // Write a value into the existing length: pad with blanks or truncate the excess.
        void assign(const std::string& value)
        {
            const std::size_t length = text_.size();
            text_ = value.substr(0, length);
            text_.resize(length, ' ');
        }

        std::string text_;
    };
}

#endif
