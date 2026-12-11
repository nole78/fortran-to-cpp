---
name: fortran2cpp
description: Translate Fortran 90 (.f90) source to C++ and verify that the C++ program behaves like the gfortran build. Use when the user wants to convert, port or translate Fortran code to C++, or to check an existing Fortran-to-C++ translation.
---

# fortran2cpp

Use the `fortran2cpp` CLI instead of translating Fortran by hand. It produces C++20 that matches gfortran's output and exit code, and reports what it cannot translate exactly.

## Setup

Check that the tool is installed with `fortran2cpp --version`. If the command is missing, tell the user to install it (needs the .NET 10 SDK) and stop; do not translate by hand instead:

1. Download the `.nupkg` from https://github.com/nole78/fortran-to-cpp/releases/latest
2. `dotnet tool install --global Fortran2Cpp.Cli --add-source <folder-with-the-nupkg>`
3. Make sure `~/.dotnet/tools` is on `PATH`.

Verification also needs `gfortran` and `g++`. Without them, use `--no-verify`.

## Commands

- `fortran2cpp convert <file.f90> -o <out-dir>`: translate into a C++ project (`<name>.cpp` plus the header-only `f2c/` runtime), then compile both versions and compare their output.
- `fortran2cpp convert <file.f90> --no-verify`: translate only; without `-o` the C++ code goes to stdout.
- `fortran2cpp convert <file.f90> -o <out-dir> -i <inputs-dir>`: each `*.txt` in `<inputs-dir>` is one stdin run used for the comparison. Use it when the program reads input.
- `fortran2cpp verify <file.f90> <file.cpp>`: compare an existing translation with the Fortran original.
- `fortran2cpp explain <code>`: explain a diagnostic code such as `F2C3003`; without a code it lists all codes.
- `fortran2cpp convert <file.f90> -o <out-dir> --ai-names`: also ask a local model (Ollama, default `qwen2.5-coder:7b`) for readable variable and procedure names. Only when the user asks for it; without Ollama the tool warns and keeps the deterministic names.
- `--ai-timeout <seconds>` (with `--ai-names`): how long to wait for the model per unit, default 60. If the tool warns that the model did not answer for a unit, rerun with a larger value (e.g. `--ai-timeout 180`); answered units come from the cache.
- `fortran2cpp cache info` / `fortran2cpp cache clear`: show or delete the cached model responses used by `--ai-names`. Clear only when the user asks.
- `fortran2cpp <command> --help`: all options.

When the output is not a terminal, the tool prints one line per diagnostic, which is the form to read.

## Rules

- Scope is one file in a Fortran 90 subset: no `MODULE`/`USE`, `INCLUDE`, preprocessing or Fortran 2003+ features.
- When the tool reports a diagnostic, run `fortran2cpp explain <code>` and tell the user which construct is unsupported and on which line. Do not silently patch the generated C++ or rewrite the Fortran to get around it; suggest a rewrite only if the user asks.
- A non-zero exit code means the translation failed or the outputs differ. Report it as a failure, never as a success.
- Do not hand-edit the generated C++ and then present it as verified. If you change it, run `fortran2cpp verify` again.
