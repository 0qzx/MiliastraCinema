@echo off
setlocal
cd /d "%~dp0"
if not exist bin mkdir bin
if not exist obj mkdir obj
set "VCV=%ProgramFiles%\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
where cl >nul 2>&1 || if exist "%VCV%" call "%VCV%"
where cl >nul 2>&1 || (echo [native] Visual Studio C++ tools not found.& exit /b 1)
pushd obj
cl /nologo /utf-8 /std:c++17 /O2 /MT /fp:fast /EHsc /LD ..\src\reader.cpp ..\src\shapes.cpp ..\src\writer.cpp mfplat.lib mf.lib mfuuid.lib mfreadwrite.lib ole32.lib /link /out:..\bin\CinemaCore.dll
if errorlevel 1 exit /b 1
popd