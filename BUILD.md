# Building LEAF on Meitou

By PZA. GNU GPL version 3 or later (`LICENSE`).

This repository holds the source of **0.6.24**. The Workshop download is 0.6.25, and carries the full source it was built from in its `source`
folder, with the shared code included. To build exactly what is on the Workshop, use that.

## What you need

- the .NET SDK 10 or newer. With an SDK older than 11, the script builds against the .NET 11 framework that comes with Meitou
- an unpacked Meitou release for Windows, 0.33.0 or newer
- Visual Studio 2022 Community in its usual folder, with the C++ x64 tools, for `leafcore.dll`
- Python on your PATH
- two folders beside this one:
  - `LEAF`: LEAF's C++ sources, for the physics core. Set `LEAF_DIR` to its full path if yours is somewhere else
  - `PZAMeitouUi`: the window code, which is compiled in

Both are in the Workshop download's source zip, in the versions that fit. Newer or older ones may not build.

## Build

In PowerShell, from this folder:

```
.\mod\build.ps1 -MeitouDir <the unpacked Meitou folder>
```

It builds `leafcore.dll` and the mod, and puts the finished mod folder in `mod\out\`. It installs nothing and never starts Meitou.

`-Check` and `-Fuzz` need test tools that are not part of this repository.
