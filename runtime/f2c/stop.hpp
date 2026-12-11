#ifndef F2C_STOP_HPP
#define F2C_STOP_HPP

// The STOP statement. The behavior was checked against gfortran:
//
//   stop            →  f2c::stop();            prints nothing, exit code 0
//   stop 3          →  f2c::stop(3);           "STOP 3" on stderr, exit code 3
//   stop 'message'  →  f2c::stop("message");   "STOP message" on stderr, exit code 0
//
// The Verifier compares exit codes, so this must match.

#include <cstdio>
#include <cstdlib>
#include <iostream>
#include <string>

namespace f2c
{
    // [[noreturn]]: the compiler knows the function never returns (e.g. it does not require a return after it).
    [[noreturn]] inline void stop()
    {
        std::cout.flush();
        std::exit(0);
    }

    [[noreturn]] inline void stop(int code)
    {
        std::cout.flush();
        std::fprintf(stderr, "STOP %d\n", code);
        std::exit(code);
    }

    // Also accepts a literal: stop("message") creates the std::string automatically.
    [[noreturn]] inline void stop(const std::string& message)
    {
        std::cout.flush();
        std::fprintf(stderr, "STOP %s\n", message.c_str());
        std::exit(0);
    }
}

#endif
