@echo off
rem build.bat - builds leafcore.dll (LEAF for Meitou, W1). Author: PZA. GPLv3 or later.
rem   build.bat        VS2022 x64 with the LEAF Sandbox's flags (LEAF\sandbox\build.bat: /O2 /EHsc /W3 /MT) -> out\
rem                    the default: leafcore and the sandbox compute the same bits from the same LEAF\src (the one-math-library
rem                    rule of the sandbox parity plan)
rem   build.bat v100   VS2010 x64 with the PLUGIN's flags (LEAF.vcxproj Release, v100: /O2 /Oi /GL /MD, msvcr100) -> out_v100\
rem                    the plugin's math library: the parity check against game recordings
rem LEAF\src is compiled IN PLACE by include path (read only from here); nothing is copied.
rem Output: leafcore.dll + .lib + leafcore_stamp.h (which LEAF\src it was built from).
setlocal
cd /d "%~dp0"
set LEAF=%~dp0..\..\LEAF
rem LEAF_DIR: another LEAF checkout, e.g. set LEAF_DIR=..\..\LEAF-other
if defined LEAF_DIR set LEAF=%LEAF_DIR%
if /i "%1"=="v100" goto :v100
call "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" >nul 2>nul || (echo vcvars64 not found & exit /b 1)
set FLAGS=/O2 /EHsc /W3 /MT
set OUTD=out
set TAG=VS2022 x64
set LTCG=
goto :build
:v100
call "C:\Program Files (x86)\Microsoft Visual Studio 10.0\VC\bin\amd64\vcvars64.bat" >nul 2>nul || (echo VS2010 vcvars64 not found & exit /b 1)
set FLAGS=/O2 /Oi /GL /EHsc /W3 /MD
set OUTD=out_v100
set TAG=VS2010 x64
set LTCG=/LTCG
:build
if not exist %OUTD% mkdir %OUTD%
python -I stamp.py "%LEAF%" %OUTD%\leafcore_stamp.h "%TAG% %FLAGS%" || exit /b 1
cl /nologo %FLAGS% /DLEAFCORE_BUILD /I . /I %OUTD% /I "%LEAF%\src" /I "%LEAF%\tests\stub" /Fo"%OUTD%\\" /Fe"%OUTD%\leafcore.dll" /LD leafcore.cpp "%LEAF%\src\Settings.cpp" /link %LTCG% user32.lib || exit /b 1
echo built %OUTD%\leafcore.dll
exit /b 0
