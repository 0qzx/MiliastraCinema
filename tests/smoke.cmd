@echo off
setlocal
pushd "%~dp0.."
set "F=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
"%F%\csc.exe" /nologo /codepage:65001 /platform:x64 /r:bin\CinemaCLI.exe /r:%F%\WPF\PresentationCore.dll /r:%F%\WPF\WindowsBase.dll /r:%F%\WPF\PresentationFramework.dll /r:System.Xaml.dll /out:bin\Smoke.exe tests\Smoke.cs || exit /b 1
bin\Smoke.exe %*
set "RESULT=%errorlevel%"
if not "%RESULT%"=="0" goto done
rem CLI: encoder self-test, preview video, cuts, schema, batch, 1280 fit, danmaku switch
set "T=%TEMP%\cinema_smoke_%RANDOM%%RANDOM%"
mkdir "%T%"
bin\CinemaCLI.exe writertest "%T%\writer.mp4" || set "RESULT=4"
bin\CinemaCLI.exe preview example.json "%T%\preview.mp4" compare || set "RESULT=5"
bin\CinemaCLI.exe cuts example.json || set "RESULT=6"
echo {"input":"@demo","name":"W","mode":"cinema","fps":8,"cap":2500,"budgetMB":2,"width":1280} >"%T%\w1280.json"
bin\CinemaCLI.exe export "%T%\w1280.json" "%T%\w1280" >nul || set "RESULT=10"
if exist "%T%\w1280\Player.lua" (echo width 1280 ok) else set "RESULT=10"
rem danmaku switch: on keeps the DM blocks, off (default) strips them, non-cinema is rejected
findstr /c:"DM_BEGIN" "%T%\w1280\Player.lua" >nul && set "RESULT=11"
echo {"input":"@demo","name":"D","mode":"cinema","fps":8,"cap":200,"budgetMB":2,"danmaku":true} >"%T%\dm.json"
bin\CinemaCLI.exe export "%T%\dm.json" "%T%\dm" >nul || set "RESULT=12"
findstr /c:"DM_BEGIN" "%T%\dm\Player.lua" >nul || set "RESULT=12"
echo {"input":"@demo","name":"E","mode":"loop","danmaku":true} >"%T%\dm2.json"
bin\CinemaCLI.exe export "%T%\dm2.json" "%T%\dm2" >nul 2>&1 && set "RESULT=13"
echo danmaku switch checked
bin\CinemaCLI.exe schema >nul || set "RESULT=7"
echo [{"input":"@demo","name":"A","mode":"loop"},{"input":"@demo","name":"B","mode":"trigger","blackKey":12}] >"%T%\queue.json"
bin\CinemaCLI.exe batch "%T%\queue.json" "%T%\batch" >nul || set "RESULT=8"
if exist "%T%\batch\queue.json" (echo batch ok) else set "RESULT=8"
copy /y "%T%\preview.mp4" smoke_preview.mp4 >nul 2>&1
:done
popd
exit /b %RESULT%
