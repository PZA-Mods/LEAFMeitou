#!/usr/bin/env bash
# build-linux.sh - builds libleafcore.so on Linux (POSIX counterpart to build.bat). Author: PZA. GPLv3 or later.
# First version contributed by pizzy00 (PZA-Mods/LEAFMeitou#1).
#
# Compiles leafcore.cpp in place against LEAF/src, like build.bat: leaf_port.h maps the MSVC CRT names, leaf_fs.h gives the rig
# cache a POSIX file system, and Settings.cpp (LEAF.ini) is built against posix/Windows.h, a POSIX copy of the Win32 profile API
# (LEAFCORE_POSIX_INI), so leaf_settings_from_ini / leaf_cape_params_from_ini work as on Windows.
# libstdc++ and libgcc are linked in statically: the .so needs only glibc (build on an old distro for the widest reach).
#
#   LEAF_DIR=/path/to/LEAF   the LEAF checkout (default ../../LEAF); use the SAME commit as the Windows leafcore.dll
#   CXX=g++                  the compiler
set -euo pipefail
cd "$(dirname "$0")"

LEAF="${LEAF_DIR:-../../LEAF}"
CXX="${CXX:-g++}"
OUTD="out"
FLAGS="-O2 -fPIC -std=c++17 -fvisibility=hidden"
# a checkout on a Windows drive belongs to another user: let stamp.py's git read it (this process only)
export GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=safe.directory GIT_CONFIG_VALUE_0='*'

mkdir -p "$OUTD"
python3 -I stamp.py "$LEAF" "$OUTD/leafcore_stamp.h" "$CXX $FLAGS"
"$CXX" $FLAGS -DLEAFCORE_BUILD -DLEAFCORE_POSIX_INI \
  -I posix -I . -I "$OUTD" -I "$LEAF/src" -I "$LEAF/tests/stub" \
  leafcore.cpp "$LEAF/src/Settings.cpp" \
  -shared -static-libstdc++ -static-libgcc -Wl,-z,defs -Wl,--as-needed -lm -lpthread -o "$OUTD/libleafcore.so"

echo "built $OUTD/libleafcore.so"
