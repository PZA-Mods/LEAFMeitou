#!/usr/bin/env bash
# build-linux.sh - builds libleafcore.so on Linux (POSIX counterpart to build.bat). GPLv3 or later.
# Compiles leafcore.cpp in place against LEAF/src using leaf_port.h + leaf_fs.h (PosixFs).
# Override LEAF checkout path with LEAF_DIR=/path/to/LEAF (default: ../../LEAF).
set -euo pipefail
cd "$(dirname "$0")"

LEAF="${LEAF_DIR:-../../LEAF}"
CXX="${CXX:-g++}"
OUTD="out"
FLAGS="-O2 -fPIC -shared -std=c++17"

mkdir -p "$OUTD"
python3 -I stamp.py "$LEAF" "$OUTD/leafcore_stamp.h" "$CXX $FLAGS"
"$CXX" $FLAGS -DLEAFCORE_BUILD \
  -I . -I "$OUTD" -I "$LEAF/src" -I "$LEAF/tests/stub" \
  leafcore.cpp -Wl,-z,defs -lm -o "$OUTD/libleafcore.so"

echo "built $OUTD/libleafcore.so"
