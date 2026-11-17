// leaf_fs.h - the rig cache's file system for leafcore (LEAF for Meitou, W1). Author: PZA. GPLv3 or later.
//
// RigCache.h already reaches the disk only through the rigcache::Fs interface: MemFs (tests) and WinFs (the plugin, Win32).
// leafcore uses MemFs when the caller gives no cache folder, WinFs on Windows when it does (the plugin's exact code), and
// PosixFs below elsewhere (untested until a non-Windows build exists). RigCache builds paths with '\\': PosixFs maps them to '/'.
#pragma once
#include "RigCache.h"

#if !defined(_WIN32)
#include <stdio.h>
#include <sys/stat.h>
#include <dirent.h>
#include <unistd.h>

namespace leafcore {

struct PosixFs : leaf::rigcache::Fs
{
    static std::string P(const std::string& p) { std::string s(p); for (size_t i = 0; i < s.size(); ++i) if (s[i] == '\\') s[i] = '/'; return s; }
    bool Exists(const std::string& p) { struct stat st; return stat(P(p).c_str(), &st) == 0 && S_ISREG(st.st_mode); }
    bool Read(const std::string& p, std::vector<unsigned char>& o) { return leaf::rigcache::ReadWholeFile(P(p), o); }
    bool Write(const std::string& p, const void* d, size_t n)
    {   // .tmp + rename, like WinFs: a half-written file never looks like a cache hit
        const std::string q = P(p), tmp = q + ".tmp";
        FILE* f = fopen(tmp.c_str(), "wb"); if (!f) return false;
        const bool ok = fwrite(d, 1, n, f) == n; if (fclose(f) != 0 || !ok) { remove(tmp.c_str()); return false; }
        return rename(tmp.c_str(), q.c_str()) == 0;
    }
    bool Remove(const std::string& p) { return remove(P(p).c_str()) == 0; }
    bool MakeDirs(const std::string& dir)
    {
        const std::string d = P(dir);
        for (size_t i = 1; i <= d.size(); ++i) if (i == d.size() || d[i] == '/') mkdir(d.substr(0, i).c_str(), 0755);
        struct stat st; return stat(d.c_str(), &st) == 0 && S_ISDIR(st.st_mode);
    }
    void List(const std::string& dir, std::vector<leaf::rigcache::Entry>& out)
    {
        out.clear(); const std::string d = P(dir);
        DIR* h = opendir(d.c_str()); if (!h) return;
        while (struct dirent* e = readdir(h))
        {
            if (e->d_name[0] == '.') continue;
            struct stat st; const std::string f = d + "/" + e->d_name;
            if (stat(f.c_str(), &st) != 0 || !S_ISREG(st.st_mode)) continue;
            leaf::rigcache::Entry en; en.name = e->d_name; en.size = (unsigned long long)st.st_size; en.time = (unsigned long long)st.st_mtime; out.push_back(en);
        }
        closedir(h);
    }
};
typedef PosixFs DiskFs;

}
#else
namespace leafcore { typedef leaf::rigcache::WinFs DiskFs; }
#endif
