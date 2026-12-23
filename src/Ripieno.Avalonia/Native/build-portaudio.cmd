@echo off
rem Builds portaudio.dll (x64, static CRT, ASIO + WASAPI) from github.com/PortAudio/portaudio, commit 7c45fed, cloned into
rem refs\PortAudio when it is not there yet. CMake downloads the Steinberg ASIO SDK (GPLv3 or Steinberg licence) by itself.
rem Needs git and the Visual Studio Build Tools (C++); CMake is taken from the PATH, else from the Build Tools. Used on the
rem developer's PC and by the GitHub release build alike.
setlocal
set SRC=%~dp0..\..\..\refs\PortAudio
set OUT=%TEMP%\portaudio-build
set CMAKE=cmake
where cmake >nul 2>nul || set CMAKE="C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
if not exist "%SRC%\CMakeLists.txt" (
  git clone --quiet https://github.com/PortAudio/portaudio "%SRC%" || exit /b 1
  git -C "%SRC%" checkout --quiet 7c45fed || exit /b 1
)
rem The ASIO SDK of 2025 includes its own files from its root (common/..., host/...), which PortAudio does not pass: cl.exe
rem takes it from the CL variable
set CL=/I"%OUT%\ASIOSDK" %CL%
rem PDBALTPATH: only the name of the .pdb inside the DLL, not the folder it was built in
%CMAKE% -S "%SRC%" -B "%OUT%" -A x64 -DPA_USE_ASIO=ON -DPA_USE_WASAPI=ON -DPA_USE_DS=OFF -DPA_USE_WDMKS=OFF -DPA_USE_WMME=OFF -DBUILD_SHARED_LIBS=ON -DPA_BUILD_TESTS=OFF -DPA_BUILD_EXAMPLES=OFF -DCMAKE_POLICY_DEFAULT_CMP0091=NEW -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded "-DCMAKE_SHARED_LINKER_FLAGS=/PDBALTPATH:%%_PDB%%" || exit /b 1
%CMAKE% --build "%OUT%" --config Release || exit /b 1
copy /y "%OUT%\Release\portaudio.dll" "%~dp0portaudio.dll" || exit /b 1
