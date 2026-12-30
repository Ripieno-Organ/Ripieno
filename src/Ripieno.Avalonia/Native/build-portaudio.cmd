@echo off
rem Builds portaudio.dll (x64, static CRT, ASIO + WASAPI) from github.com/PortAudio/portaudio, commit 7c45fed, cloned into
rem refs\PortAudio when it is not there yet. With the Steinberg ASIO SDK (GPLv3 or Steinberg licence), downloaded below.
rem Needs git and Visual Studio or its Build Tools (C++); CMake is taken from the PATH, else from the newest Visual Studio of
rem the PC, whatever its edition (vswhere). Used on the developer's PC and by the GitHub release build alike.
setlocal
set SRC=%~dp0..\..\..\refs\PortAudio
set OUT=%TEMP%\portaudio-build
set CMAKE=cmake
set VSWHERE="%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
where cmake >nul 2>nul && goto cmakefound
set CMAKE=
if not exist %VSWHERE% goto nocmake
for /f "delims=" %%c in ('call %VSWHERE% -latest -products * -find Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe') do set CMAKE="%%c"
if not defined CMAKE goto nocmake
:cmakefound
if not exist "%SRC%\CMakeLists.txt" where git >nul 2>nul || goto nogit
if not exist "%SRC%\CMakeLists.txt" (
  git clone --quiet https://github.com/PortAudio/portaudio "%SRC%" || exit /b 1
  git -C "%SRC%" checkout --quiet 7c45fed || exit /b 1
)
rem ASIO SDK 2.3.4 from Steinberg, checked by its SHA-256: PortAudio by itself takes the newest one, and it does not compile
rem with 2.3.5 of 10 Dec 2026 (long became ASIOInt32, github.com/PortAudio/portaudio/issues/1209)
set SDK=%TEMP%\ASIO-SDK_2.3.4.zip
if not exist "%SDK%" curl -fsSL -o "%SDK%" https://download.steinberg.net/sdk_downloads/ASIO-SDK_2.3.4_2025-10-15.zip || exit /b 1
certutil -hashfile "%SDK%" SHA256 | findstr /i d5ebf0c20dd2c5f43771fd0c1418f4b361bf52434ee670097cfa6b3a335e2eca >nul || (echo ASIO SDK: wrong SHA-256, delete %SDK% & exit /b 1)
rem PDBALTPATH: only the name of the .pdb inside the DLL, not the folder it was built in
%CMAKE% -S "%SRC%" -B "%OUT%" -A x64 -DPA_USE_ASIO=ON "-DASIO_SDK_ZIP_PATH=%SDK:\=/%" -DPA_USE_WASAPI=ON -DPA_USE_DS=OFF -DPA_USE_WDMKS=OFF -DPA_USE_WMME=OFF -DBUILD_SHARED_LIBS=ON -DPA_BUILD_TESTS=OFF -DPA_BUILD_EXAMPLES=OFF -DCMAKE_POLICY_DEFAULT_CMP0091=NEW -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded "-DCMAKE_SHARED_LINKER_FLAGS=/PDBALTPATH:%%_PDB%%" || exit /b 1
%CMAKE% --build "%OUT%" --config Release || exit /b 1
copy /y "%OUT%\Release\portaudio.dll" "%~dp0portaudio.dll" || exit /b 1
exit /b 0

:nocmake
echo CMake was not found. Install the Visual Studio Build Tools with "Desktop development with C++": https://visualstudio.microsoft.com/downloads/
exit /b 1

:nogit
echo git was not found: it is needed to download PortAudio. https://git-scm.com/download/win
exit /b 1
