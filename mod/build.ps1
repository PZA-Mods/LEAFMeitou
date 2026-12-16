# LEAF for Meitou: build the code mod and stage its install folder. Author: PZA. Licence: GPLv3 or later.
#
#   .\build.ps1            build leafcore (..\native\build.bat: VS2022 x64 /O2 /EHsc /W3 /MT, the LEAF Sandbox's toolset), build the mod
#                          Release, stage out\LEAFMeitou\ (LEAFMeitou.dll, leafcore.dll, meitou.json, LEAFMeitou.mod)
#   .\build.ps1 -Check     also run tools\check on the staged folder: Meitou 0.20.1's own manifest reader and rule set
#                          (CodeModManifest.Read + CodeModChecks.Check), the loader's entry rules, the Settings validation and
#                          a headless smoke test of the tick system, on a copy of the .NET 11 runtime inside the Meitou release; then the W4
#                          check (leafcore + the real patch targets + the poncho's rig and the driver glue, tools\check\LeafCheck.cs) and the
#                          replay of its .lrec through ..\tests\replay_lrec (F-f, offline half: must be bit-exact)
#   .\build.ps1 -Fuzz      also run the fuzz harness (tests\fuzz); -Check runs it too (2026-11-18)
#   -MeitouDir <dir>       an unpacked Meitou release (default: MeitouDir in mod\local.props, git-ignored)
#
# It installs nothing and never starts Meitou (see INSTALL.md). out\ is git-ignored.
param(
    [switch]$Check,
    [switch]$Fuzz,
    [string]$MeitouDir = ""
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$localProps = Join-Path $here "local.props"
if ($MeitouDir -eq "" -and (Test-Path $localProps)) { $MeitouDir = ([xml](Get-Content $localProps -Raw)).Project.PropertyGroup.MeitouDir }
if (-not $MeitouDir) { throw "Set -MeitouDir or create mod\local.props: <Project><PropertyGroup><MeitouDir>...</MeitouDir></PropertyGroup></Project>" }
$MeitouDir = [System.IO.Path]::GetFullPath($MeitouDir)
if (-not (Test-Path (Join-Path $MeitouDir "MeitouClient.dll"))) { throw "MeitouClient.dll not found in $MeitouDir" }

$sdk = (& dotnet --version).Trim()
Write-Host "dotnet SDK $sdk; Meitou at $MeitouDir"
if ([version]($sdk -replace '-.*$', '') -lt [version]"11.0.0") {
    Write-Host "SDK older than 11: building against the .NET 11 framework inside the Meitou release (LeafGameFramework)."
}

# leafcore: which build ships is decided in W4-driver-glue.md (VS2022 /MT: no runtime to install, same bits as the LEAF Sandbox).
$native = [System.IO.Path]::GetFullPath((Join-Path $here "..\native"))
& cmd /d /c (Join-Path $native "build.bat")
if ($LASTEXITCODE -ne 0) { throw "leafcore build failed ($LASTEXITCODE)" }
$leafcore = Join-Path $native "out\leafcore.dll"

& dotnet build (Join-Path $here "LEAFMeitou.csproj") -c Release -nologo "-p:MeitouDir=$MeitouDir"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }

$bin = Get-ChildItem (Join-Path $here "bin\Release") -Directory | Sort-Object LastWriteTime -Descending | Select-Object -First 1
$stage = Join-Path $here "out\LEAFMeitou"
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item (Join-Path $bin.FullName "LEAFMeitou.dll") $stage -Force
Copy-Item (Join-Path $here "meitou.json") $stage -Force
Copy-Item $leafcore $stage -Force
# 2026-12-13: the Linux leafcore (libleafcore.so), built on Linux by ..\native\build-linux.sh from the same LEAF commit (LEAF_DIR);
# Windows cannot build it, so it is staged when it is there and its stamp is checked by release_meitou.py (a release refuses without it)
$leafcoreSo = Join-Path $native "out\libleafcore.so"
$stagedSo = Join-Path $stage "libleafcore.so"
if (Test-Path $leafcoreSo) { Copy-Item $leafcoreSo $stage -Force }
else { if (Test-Path $stagedSo) { Remove-Item $stagedSo -Force }; Write-Warning "native\out\libleafcore.so not built (native/build-linux.sh on Linux): this folder is Windows-only" }
# the whitelist (2026-11-21): LEAF's built-in leaf.json, ONE copy in LEAF\dist, ranked below every mod's own (ClothDecide.cs LeafJsonRules)
# 2026-12-01: from LEAF_DIR when set (the LEAF checkout native\build.bat compiles leafcore from), so a release built from another
# checkout ships its own leaf.json, not whatever the main LEAF checkout holds
$leafRoot = if ($env:LEAF_DIR) { $env:LEAF_DIR } else { Join-Path $here "..\..\LEAF" }
$builtIn = Join-Path $leafRoot "dist\leaf.json"
if (Test-Path $builtIn) { Copy-Item $builtIn $stage -Force } else { Write-Warning "LEAF\dist\leaf.json not found: no built-in auto-cloth list" }
# WP-I: the LEAF window's languages (the plugin's lang files, unchanged, + lang\meitou.<code>.txt)
$langStage = Join-Path $stage "lang"
New-Item -ItemType Directory -Force $langStage | Out-Null
Copy-Item (Join-Path $here "..\lang\*.txt") $langStage -Force

# The data mod Meitou lists the folder by (mods\<Name>\<Name>.mod): an FCS mod file with no records, author PZA.
# Layout as Kenshi writes an empty mod: int32 16, int32 version, then author, description, dependencies, references as
# int32-length strings, then int32 0 and an int32 record count of 0.
function Write-FcsString([System.IO.BinaryWriter]$w, [string]$s) {
    $b = [System.Text.Encoding]::ASCII.GetBytes($s); $w.Write([int]$b.Length); $w.Write($b)
}
$modFile = Join-Path $stage "LEAFMeitou.mod"
$fs = [System.IO.File]::Create($modFile)
$w = New-Object System.IO.BinaryWriter($fs)
try {
    $w.Write([int]16); $w.Write([int]1)
    Write-FcsString $w "PZA"
    Write-FcsString $w "LEAF for Meitou (code mod pza.leaf): cloth, cape and bead physics for MeitouClient. Holds no records. Source: GPLv3."
    Write-FcsString $w ""; Write-FcsString $w ""
    $w.Write([int]0); $w.Write([int]0)
} finally { $w.Close() }

Write-Host "staged $stage :"
Get-ChildItem $stage | ForEach-Object { Write-Host ("  {0,-16} {1,8} bytes" -f $_.Name, $_.Length) }

if ($Check) {
    # One runtime folder per release holding EVERY DLL of that release (copied once, refreshed when the release folder changes): a new
    # dependency in a nightly (Silk.NET in 0.22.2) can no longer break the check. Nothing in the release is changed.
    $rt = Join-Path $here ("out\checkrt\" + (Split-Path $MeitouDir -Leaf))
    $stamp = Join-Path $rt "meitou-dir.txt"
    if (-not (Test-Path $stamp) -or (Get-Content $stamp -Raw).Trim() -ne $MeitouDir) {
        New-Item -ItemType Directory -Force $rt | Out-Null
        foreach ($p in "*.dll", "*.so") { Copy-Item (Join-Path $MeitouDir $p) $rt -Force -ErrorAction SilentlyContinue }
        Set-Content -Path $stamp -Value $MeitouDir -Encoding ascii
    }
    $stagedDll = Join-Path $stage "LEAFMeitou.dll"
    & dotnet build (Join-Path $here "tools\check\check.csproj") -c Release -nologo "-p:MeitouDir=$MeitouDir" "-p:LeafModDll=$stagedDll" -o (Join-Path $here "out\checkbin")
    if ($LASTEXITCODE -ne 0) { throw "check tool build failed ($LASTEXITCODE)" }
    Copy-Item (Join-Path $here "out\checkbin\check.dll") $rt -Force
    Copy-Item $stagedDll $rt -Force
    Copy-Item (Join-Path $stage "leafcore.dll") $rt -Force
    # The W4 check runs the mod in a scratch "Kenshi" (out\checkkenshi\mods\LEAFMeitou, with a COPY of LEAF.ini): its caches and recordings go
    # there, never into the real mod folder. The real Kenshi files (poncho, skeletons) are only read.
    $kenshi = "C:\Program Files (x86)\Steam\steamapps\common\Kenshi"
    $ck = Join-Path $here "out\checkkenshi"
    $ckMod = Join-Path $ck "mods\LEAFMeitou"
    New-Item -ItemType Directory -Force $ckMod, (Join-Path $ck "mods\LEAF") | Out-Null
    if (Test-Path (Join-Path $stage "leaf.json")) { Copy-Item (Join-Path $stage "leaf.json") $ckMod -Force }   # the built-in list, as installed
    $ini = Join-Path $kenshi "mods\LEAF\LEAF.ini"
    if (Test-Path $ini) { Copy-Item $ini (Join-Path $ck "mods\LEAF\LEAF.ini") -Force }
    $checkOut = Join-Path $here "out\check"
    $cfg = '{ "runtimeOptions": { "tfm": "net11.0", "includedFrameworks": [ { "name": "Microsoft.NETCore.App", "version": "11.0.0" } ] } }'
    Set-Content -Path (Join-Path $rt "check.runtimeconfig.json") -Value $cfg -Encoding ascii
    Push-Location $rt
    try { & dotnet exec --runtimeconfig check.runtimeconfig.json check.dll $stage $kenshi $ckMod $checkOut } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) { throw "check FAILED ($LASTEXITCODE)" }

    # F-f, offline half: the check's recording replays bit for bit through tests\replay_lrec with the SAME leafcore build.
    $rp = Join-Path $here "out\replay"
    New-Item -ItemType Directory -Force $rp | Out-Null
    $src = [System.IO.Path]::GetFullPath((Join-Path $here "..\tests\replay_lrec\replay_lrec.c"))
    $vcvars = "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
    $cl = "call `"$vcvars`" >nul && cl /nologo /O2 /W3 /MT /D_CRT_SECURE_NO_WARNINGS /I `"$native`" /Fo`"$rp\\`" /Fe`"$rp\replay_lrec.exe`" `"$src`" `"$native\out\leafcore.lib`""
    & cmd /d /c $cl
    if ($LASTEXITCODE -ne 0) { throw "replay_lrec build failed ($LASTEXITCODE)" }
    Copy-Item $leafcore $rp -Force
    & (Join-Path $rp "replay_lrec.exe") (Join-Path $checkOut "w4_check_cases.txt") $kenshi $rp
    if ($LASTEXITCODE -ne 0) { throw "F-f (offline): the check's .lrec did NOT replay bit-exactly ($LASTEXITCODE)" }
    Write-Host "F-f (offline): the check's .lrec replays bit-exactly through the shipped leafcore build"
    Write-Host "RESULT: PASS (all checks)"
}

# 2026-11-18: the fuzz harness (tests\fuzz, PZA's Meitou UI fuzz kit) on the same Meitou release: -Fuzz runs it, and so does every -Check
# (a release also needs the mutation check, PZAMeitouUi\fuzz\mutate.py). It never starts the game.
if ($Fuzz -or $Check) {
    $fuzzRunner = Join-Path $here "..\..\PZAMeitouUi\fuzz\run_fuzz.ps1"
    & powershell -NoProfile -ExecutionPolicy Bypass -File $fuzzRunner -Repo (Join-Path $here "..") -MeitouDir $MeitouDir
    if ($LASTEXITCODE -ne 0) { throw "fuzz FAILED ($LASTEXITCODE): report in tests\out\fuzz\fuzz-report.txt" }
}
