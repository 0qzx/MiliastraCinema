@echo off
setlocal
cd /d "%~dp0"
if /I "%1"=="ui" goto ui
call native.cmd
if errorlevel 1 (
 if exist bin\CinemaCore.dll (echo [build] C++ compiler not found. Using existing bin\CinemaCore.dll) else exit /b 1
)
:ui
if not exist bin mkdir bin
set "F=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "OPT=/nologo /utf8output /codepage:65001 /optimize+ /platform:x64 /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:%F%\WPF\PresentationCore.dll /r:%F%\WPF\WindowsBase.dll /r:%F%\WPF\PresentationFramework.dll /r:System.Xaml.dll /resource:src\player.lua.in,player /resource:src\music.lua.in,music /resource:src\image.lua.in,image /resource:src\Main.xaml,window /win32icon:assets\app.ico"
"%F%\csc.exe" %OPT% /target:winexe /out:bin\Cinema.exe src\*.cs || exit /b 1
"%F%\csc.exe" %OPT% /target:exe /out:bin\CinemaCLI.exe src\*.cs || exit /b 1
powershell.exe -NoProfile -Command "Copy-Item -LiteralPath docs\MANUAL.md -Destination (Join-Path bin ([string]([char]0x4f7f)+[char]0x7528+[char]0x8bf4+[char]0x660e+'.txt'))"
copy /y example.json bin\ >nul
copy /y AI_TOOL.md bin\ >nul
copy /y BENCHMARK.md bin\ >nul
if exist audio_library.json copy /y audio_library.json bin\ >nul
