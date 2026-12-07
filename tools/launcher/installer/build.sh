#!/bin/sh
# Builds ryzon-setup.exe (64-bit, no runtime DLLs) with MinGW-w64:  tools/launcher/installer/build.sh [setup-url]
# The default setup URL is compiled in (https://setup1.ryzon.wtf/); pass another to bake it, e.g. build.sh https://setup1.example.com/
set -e
cd "$(dirname "$0")"
URL="${1:-https://setup1.ryzon.wtf/}"
python3 -I make-logo.py ../../../server/src/Rbx.Api/Site/brand
x86_64-w64-mingw32-windres -O coff setup.rc -o setup.res.o
x86_64-w64-mingw32-g++ -std=c++17 -O2 -Wall -Wno-missing-field-initializers -municode -mwindows -static -static-libgcc -static-libstdc++ \
  -DRYZON_SETUP_URL="L\"$URL\"" ryzon-setup.cpp setup.res.o -o ryzon-setup.exe \
  -lwinhttp -ladvapi32 -lshell32 -lshlwapi -lole32 -luuid -lwintrust -lgdi32 -luser32 -lcrypt32
x86_64-w64-mingw32-strip ryzon-setup.exe
rm -f setup.res.o
ls -l ryzon-setup.exe
