// posix/Windows.h - the small part of the Win32 API that LEAF\src\Settings.cpp uses, for the Linux / macOS leafcore. Author: PZA.
// GPLv3 or later.
//
// Only build-linux.sh puts this folder on the include path (the file name matches Settings.cpp's `#include <Windows.h>` on a
// case-sensitive file system). The Windows build never sees it: there leafcore stays byte-for-byte the plugin's and the sandbox's code.
// Settings.cpp reads and writes LEAF.ini through the Win32 profile API; the functions below follow that API's rules as Settings.cpp
// relies on them:
//   - section and key names match case-insensitively, the first match wins, spaces around names and values are ignored;
//   - a value in matching quotes loses them; a missing key gives the default (Int: the default number; String: the default text);
//   - GetPrivateProfileIntA reads a leading decimal number (sign allowed), else 0; an empty value gives the default, like Windows;
//   - WritePrivateProfileStringA replaces the first matching key's value (the key text and trailing spaces stay), or adds it at the end of its section, or adds the section at the end
//     of the file; a NULL value removes the key; the file keeps its line endings (CRLF if it had any, else LF);
//   - GetPrivateProfileSectionA returns "key=value\0...\0\0" (comment lines left out), its length without the last NUL.
// Settings.cpp only ever gets a full path from leafcore (SetIniPathForTools); GetModuleFileNameA's empty name is never used for a path.
#pragma once
#if defined(_WIN32)
#error "native/posix/Windows.h is for non-Windows builds only"
#endif
#include "leaf_port.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>
#include <sys/stat.h>
#include <limits.h>
#include <string>
#include <vector>

typedef unsigned int DWORD;
typedef unsigned int UINT;
typedef int BOOL;
typedef long LONG;
typedef void* HMODULE;
typedef const char* LPCSTR;
typedef char* LPSTR;
#ifndef TRUE
#define TRUE 1
#define FALSE 0
#endif
#ifndef MAX_PATH
#define MAX_PATH 260
#endif
#define INVALID_FILE_ATTRIBUTES ((DWORD)-1)
#define FILE_ATTRIBUTE_NORMAL 0x80u
#define FILE_ATTRIBUTE_DIRECTORY 0x10u
#define GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT 0x2u
#define GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS 0x4u
#ifndef __declspec
#define __declspec(x)
#endif

namespace leafposix {

struct IniFile
{
    std::vector<std::string> lines;   // without line endings
    bool crlf = false;
    bool finalNewline = true;
};

inline std::string Trim(const std::string& s)
{
    size_t a = 0, b = s.size();
    while (a < b && (s[a] == ' ' || s[a] == '\t' || s[a] == '\r' || s[a] == '\n')) ++a;
    while (b > a && (s[b - 1] == ' ' || s[b - 1] == '\t' || s[b - 1] == '\r' || s[b - 1] == '\n')) --b;
    return s.substr(a, b - a);
}

inline bool SameName(const std::string& a, const char* b) { return b && leafport_stricmp(a.c_str(), b) == 0; }

inline bool Load(const char* path, IniFile& f)
{
    f = IniFile();
    if (!path || !path[0]) return false;
    FILE* fp = fopen(path, "rb");
    if (!fp) return false;
    std::string all;
    char buf[4096];
    size_t n;
    while ((n = fread(buf, 1, sizeof(buf), fp)) > 0) all.append(buf, n);
    fclose(fp);
    if (all.size() >= 3 && (unsigned char)all[0] == 0xEF && (unsigned char)all[1] == 0xBB && (unsigned char)all[2] == 0xBF) all.erase(0, 3);
    f.crlf = all.find("\r\n") != std::string::npos;
    f.finalNewline = all.empty() || all[all.size() - 1] == '\n';
    size_t start = 0;
    while (start < all.size())
    {
        size_t nl = all.find('\n', start);
        std::string line = all.substr(start, nl == std::string::npos ? std::string::npos : nl - start);
        if (!line.empty() && line[line.size() - 1] == '\r') line.erase(line.size() - 1);
        f.lines.push_back(line);
        if (nl == std::string::npos) break;
        start = nl + 1;
    }
    return true;
}

inline bool Save(const char* path, const IniFile& f)
{
    std::string out;
    const char* eol = f.crlf ? "\r\n" : "\n";
    for (size_t i = 0; i < f.lines.size(); ++i)
    {
        out += f.lines[i];
        if (i + 1 < f.lines.size() || f.finalNewline) out += eol;
    }
    const std::string tmp = std::string(path) + ".tmp";
    FILE* fp = fopen(tmp.c_str(), "wb");
    if (!fp) return false;
    const bool ok = fwrite(out.data(), 1, out.size(), fp) == out.size();
    if (fclose(fp) != 0 || !ok) { remove(tmp.c_str()); return false; }
    return rename(tmp.c_str(), path) == 0;
}

// a section header: "[name]" (spaces around the name ignored); returns false for other lines
inline bool Header(const std::string& line, std::string& name)
{
    const std::string t = Trim(line);
    if (t.size() < 2 || t[0] != '[') return false;
    const size_t close = t.find(']');
    if (close == std::string::npos) return false;
    name = Trim(t.substr(1, close - 1));
    return true;
}

// a key line: "key=value"; comments (';', '#') and lines without '=' are not keys
inline bool KeyLine(const std::string& line, std::string& key, std::string& value)
{
    const std::string t = Trim(line);
    if (t.empty() || t[0] == ';' || t[0] == '#' || t[0] == '[') return false;
    const size_t eq = t.find('=');
    if (eq == std::string::npos) return false;
    key = Trim(t.substr(0, eq));
    value = Trim(t.substr(eq + 1));
    return !key.empty();
}

inline bool Find(const IniFile& f, const char* section, const char* key, std::string& value)
{
    bool in = false;
    std::string name, k, v;
    for (size_t i = 0; i < f.lines.size(); ++i)
    {
        if (Header(f.lines[i], name)) { in = SameName(name, section); continue; }
        if (in && KeyLine(f.lines[i], k, v) && SameName(k, key)) { value = v; return true; }
    }
    return false;
}

inline std::string Unquote(const std::string& v)
{
    if (v.size() >= 2 && (v[0] == '"' || v[0] == '\'') && v[v.size() - 1] == v[0]) return v.substr(1, v.size() - 2);
    return v;
}

inline DWORD CopyOut(const std::string& s, char* out, DWORD size)
{
    if (!out || !size) return 0;
    const DWORD n = (DWORD)(s.size() < (size_t)size - 1 ? s.size() : (size_t)size - 1);
    memcpy(out, s.data(), n);
    out[n] = 0;
    return n;
}

} // namespace leafposix

inline DWORD GetPrivateProfileStringA(LPCSTR section, LPCSTR key, LPCSTR def, LPSTR out, DWORD size, LPCSTR file)
{
    leafposix::IniFile f;
    std::string v;
    if (section && key && leafposix::Load(file, f) && leafposix::Find(f, section, key, v)) return leafposix::CopyOut(leafposix::Unquote(v), out, size);
    std::string d(def ? def : "");
    while (!d.empty() && d[d.size() - 1] == ' ') d.erase(d.size() - 1);   // Windows drops the default's trailing spaces
    return leafposix::CopyOut(d, out, size);
}

inline UINT GetPrivateProfileIntA(LPCSTR section, LPCSTR key, int def, LPCSTR file)
{
    leafposix::IniFile f;
    std::string v;
    if (!section || !key || !leafposix::Load(file, f) || !leafposix::Find(f, section, key, v)) return (UINT)def;
    if (v.empty()) return (UINT)def;   // "Key=" gives the default, like Windows (tests/ini_parity)
    v = leafposix::Unquote(v);
    const char* p = v.c_str();
    while (*p == ' ' || *p == '\t') ++p;
    bool neg = false;
    if (*p == '-' || *p == '+') { neg = *p == '-'; ++p; }
    long long r = 0;
    while (*p >= '0' && *p <= '9') { r = r * 10 + (*p - '0'); if (r > 0xFFFFFFFFLL) r = 0xFFFFFFFFLL; ++p; }
    return neg ? (UINT)(-(long long)r) : (UINT)r;
}

inline DWORD GetPrivateProfileSectionA(LPCSTR section, LPSTR out, DWORD size, LPCSTR file)
{
    if (!out || size < 2) return 0;
    out[0] = out[1] = 0;
    leafposix::IniFile f;
    if (!section || !leafposix::Load(file, f)) return 0;
    bool in = false;
    std::string name, k, v;
    DWORD used = 0;
    for (size_t i = 0; i < f.lines.size(); ++i)
    {
        if (leafposix::Header(f.lines[i], name)) { in = leafposix::SameName(name, section); continue; }
        if (!in || !leafposix::KeyLine(f.lines[i], k, v)) continue;
        const std::string kv = k + "=" + v;
        if ((size_t)used + kv.size() + 2 > size) break;   // room for this entry, its NUL and the list's final NUL
        memcpy(out + used, kv.c_str(), kv.size() + 1);
        used += (DWORD)kv.size() + 1;
    }
    out[used] = 0;
    return used;
}

inline BOOL WritePrivateProfileStringA(LPCSTR section, LPCSTR key, LPCSTR value, LPCSTR file)
{
    if (!section || !file || !file[0]) return FALSE;
    leafposix::IniFile f;
    leafposix::Load(file, f);   // a missing file starts empty
    std::string name, k, v;
    int secStart = -1, secEnd = (int)f.lines.size();
    for (size_t i = 0; i < f.lines.size(); ++i)
    {
        if (leafposix::Header(f.lines[i], name))
        {
            if (secStart >= 0) { secEnd = (int)i; break; }
            if (leafposix::SameName(name, section)) secStart = (int)i;
        }
    }
    if (!key)
    {   // NULL key: remove the whole section
        if (secStart < 0) return TRUE;
        f.lines.erase(f.lines.begin() + secStart, f.lines.begin() + secEnd);
        return leafposix::Save(file, f) ? TRUE : FALSE;
    }
    if (secStart >= 0)
    {
        for (int i = secStart + 1; i < secEnd; ++i)
        {
            if (!leafposix::KeyLine(f.lines[i], k, v) || !leafposix::SameName(k, key)) continue;
            if (value)
            {   // like Windows: the line keeps its own key text up to '=' and its trailing spaces; only the value changes
                const std::string& old = f.lines[i];
                const size_t eq = old.find('=');
                size_t tail = old.size();
                while (tail > eq + 1 && (old[tail - 1] == ' ' || old[tail - 1] == '\t')) --tail;
                f.lines[i] = old.substr(0, eq + 1) + value + old.substr(tail);
            }
            else f.lines.erase(f.lines.begin() + i);
            return leafposix::Save(file, f) ? TRUE : FALSE;
        }
        if (!value) return TRUE;
        int at = secEnd;   // after the section's last non-blank line
        while (at - 1 > secStart && leafposix::Trim(f.lines[at - 1]).empty()) --at;
        f.lines.insert(f.lines.begin() + at, std::string(key) + "=" + value);
        return leafposix::Save(file, f) ? TRUE : FALSE;
    }
    if (!value) return TRUE;
    if (!f.lines.empty() && f.lines.back().empty() && !f.finalNewline) f.lines.pop_back();
    f.lines.push_back(std::string("[") + section + "]");
    f.lines.push_back(std::string(key) + "=" + value);
    f.finalNewline = true;
    return leafposix::Save(file, f) ? TRUE : FALSE;
}

inline DWORD GetFileAttributesA(LPCSTR path)
{
    struct stat st;
    if (!path || stat(path, &st) != 0) return INVALID_FILE_ATTRIBUTES;
    return S_ISDIR(st.st_mode) ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;
}

// the full path of a file that exists (leafcore checks GetFileAttributesA right after); a missing file keeps the path as given
inline DWORD GetFullPathNameA(LPCSTR path, DWORD size, LPSTR out, LPSTR* filePart)
{
    if (filePart) *filePart = 0;
    if (!path || !out || !size) return 0;
    char buf[PATH_MAX];
    const char* full = realpath(path, buf) ? buf : path;
    const size_t n = strlen(full);
    if (n + 1 > size) return (DWORD)(n + 1);
    memcpy(out, full, n + 1);
    return (DWORD)n;
}

inline BOOL GetModuleHandleExA(DWORD, LPCSTR, HMODULE* out) { if (out) *out = 0; return TRUE; }
inline DWORD GetModuleFileNameA(HMODULE, LPSTR out, DWORD size) { if (out && size) out[0] = 0; return 0; }
