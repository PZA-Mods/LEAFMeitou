// leaf_port.h - portability shim for building LEAF\src's engine-free headers outside MSVC (LEAF for Meitou, W1). Author: PZA.
// GPLv3 or later.
//
// leafcore.cpp includes this BEFORE any LEAF header. On MSVC it does nothing: the Windows build must stay byte-for-byte the
// sandbox's code path (bit parity). Elsewhere (clang / gcc, Linux / macOS: untested, written for W8 / later per-OS builds) it maps
// the MSVC CRT names the headers use (_stricmp, _strnicmp, _snprintf_s + _TRUNCATE, fopen_s, strcpy_s, strncpy_s) to C99 / POSIX.
// The windows.h users in the headers are already behind #ifdef _WIN32 in LEAF\src: AutoClothBones.h's timer (NowMs returns 0
// without it: only the ms counters change, never the physics) and RigCache.h's WinFs (leaf_fs.h supplies a POSIX one).
#pragma once
#if !defined(_MSC_VER)
#include <ctype.h>
#include <stdio.h>
#include <string.h>
#include <stdarg.h>
#include <errno.h>

#ifndef __cdecl
#define __cdecl
#endif
#ifndef _TRUNCATE
#define _TRUNCATE ((size_t)-1)
#endif
static inline int leafport_stricmp(const char* a, const char* b)
{
    for (; *a && *b; ++a, ++b)
    {
        int d = tolower((unsigned char)*a) - tolower((unsigned char)*b);
        if (d) return d;
    }
    return tolower((unsigned char)*a) - tolower((unsigned char)*b);
}
static inline int leafport_strnicmp(const char* a, const char* b, size_t n)
{
    for (; n && *a && *b; --n, ++a, ++b)
    {
        int d = tolower((unsigned char)*a) - tolower((unsigned char)*b);
        if (d) return d;
    }
    return n ? tolower((unsigned char)*a) - tolower((unsigned char)*b) : 0;
}
static inline int leafport_snprintf_s(char* buf, size_t size, size_t /*count*/, const char* fmt, ...)
{
    va_list ap; va_start(ap, fmt); const int r = vsnprintf(buf, size, fmt, ap); va_end(ap);
    return (r < 0 || (size_t)r >= size) ? -1 : r;
}
static inline int leafport_fopen_s(FILE** f, const char* name, const char* mode) { *f = fopen(name, mode); return *f ? 0 : (errno ? errno : 1); }
static inline int leafport_strcpy_s(char* dst, size_t n, const char* src) { if (!dst || !n) return 1; strncpy(dst, src ? src : "", n - 1); dst[n - 1] = 0; return 0; }
static inline int leafport_strcat_s(char* dst, size_t n, const char* src) { size_t l = dst && n ? strnlen(dst, n) : n; return !dst || l >= n ? 1 : leafport_strcpy_s(dst + l, n - l, src); }
static inline int leafport_strncpy_s(char* dst, size_t n, const char* src, size_t /*count*/) { return leafport_strcpy_s(dst, n, src); }
#ifdef __cplusplus
template <size_t N> static inline int leafport_strcpy_s(char (&dst)[N], const char* src) { return leafport_strcpy_s(dst, N, src); }   // MSVC's array form (Settings.h, Settings.cpp)
#endif
#define _stricmp leafport_stricmp
#define _strnicmp leafport_strnicmp
#define _snprintf_s leafport_snprintf_s
#define fopen_s leafport_fopen_s
#define strcpy_s leafport_strcpy_s
#define strncpy_s leafport_strncpy_s
#define strcat_s leafport_strcat_s
#endif
