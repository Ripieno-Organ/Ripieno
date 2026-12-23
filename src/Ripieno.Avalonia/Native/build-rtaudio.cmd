@echo off
rem Builds rtaudio.dll (x64, static CRT) from refs\RtAudio: GrandOrgue's fork of RtAudio 6.0.1,
rem branch bugfix/6.0.1-asio, commit 6e962c0 - the very ASIO host code GrandOrgue runs.
rem Needs the Visual Studio 2022+ Build Tools (C++ workload). Run from any folder.
setlocal
call "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
set SRC=%~dp0..\..\..\refs\RtAudio
set OUT=%TEMP%\rtaudio-build
if not exist "%OUT%" mkdir "%OUT%"
cd /d "%OUT%"
cl /nologo /LD /O2 /MT /EHsc /DNDEBUG /DRTAUDIO_EXPORT /D__WINDOWS_ASIO__ /D__WINDOWS_WASAPI__ ^
   /I"%SRC%" /I"%SRC%\include" ^
   "%SRC%\RtAudio.cpp" "%SRC%\rtaudio_c.cpp" "%SRC%\include\asio.cpp" "%SRC%\include\asiodrivers.cpp" ^
   "%SRC%\include\asiolist.cpp" "%SRC%\include\iasiothiscallresolver.cpp" ^
   /Fertaudio.dll /link ole32.lib user32.lib advapi32.lib winmm.lib ksuser.lib mfplat.lib mfuuid.lib wmcodecdspuuid.lib || exit /b 1
copy /y rtaudio.dll "%~dp0rtaudio.dll"
