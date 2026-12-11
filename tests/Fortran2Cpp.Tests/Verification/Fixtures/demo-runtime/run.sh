#!/usr/bin/env bash
# Compiles main.f90 (gfortran) and main.cpp (g++), runs both on the same inputs
# and compares the outputs token by token (spacing is ignored) and the exit codes.
#
#   ./run.sh                          all inputs from inputs/
#   ./run.sh inputs/01_tipican.txt    just one
set -u
cd "$(dirname "$0")"
mkdir -p build

gfortran main.f90 -o build/fortran || exit 1
g++ -std=c++20 -Wall -Wextra -I ../../../../../runtime main.cpp -o build/cpp || exit 1

inputs=("$@")
[ ${#inputs[@]} -eq 0 ] && inputs=(inputs/*.txt)

tokens() { tr -s ' \n' '\n\n' | sed '/^$/d'; }
failed=0

for input in "${inputs[@]}"; do
    echo "================ $input ================"
    fortran_out=$(./build/fortran < "$input" 2>build/fortran.err); fortran_code=$?
    cpp_out=$(./build/cpp < "$input" 2>build/cpp.err); cpp_code=$?

    echo "--- Fortran (exit code $fortran_code)"
    echo "$fortran_out"
    [ -s build/fortran.err ] && echo "stderr: $(cat build/fortran.err)"
    echo "--- C++     (exit code $cpp_code)"
    echo "$cpp_out"
    [ -s build/cpp.err ] && echo "stderr: $(cat build/cpp.err)"

    if [ "$(echo "$fortran_out" | tokens)" == "$(echo "$cpp_out" | tokens)" ] && [ "$fortran_code" == "$cpp_code" ]; then
        echo "--- SAME ✓"
    else
        echo "--- DIFFERENT ✗"
        diff <(echo "$fortran_out" | tokens) <(echo "$cpp_out" | tokens)
        failed=1
    fi
    echo
done
exit $failed
