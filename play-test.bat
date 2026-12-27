@echo off
setlocal
pushd "%~dp0" || exit /b 1
if not exist ".godot\mono\temp\bin\Debug\GameTycoon.dll" (echo Missing test build & pause & exit /b 1)
set "APPDATA=%CD%\.godot\play-test-profile"
set "LOCALAPPDATA=%APPDATA%"
set "USERPROFILE=%APPDATA%"
if not exist "%APPDATA%" mkdir "%APPDATA%"
set "GDT_QA_NO_STEAM=1"
Godot_v4.7-stable_mono_win64.exe --path "%CD%" %*
set "result=%errorlevel%"
popd
exit /b %result%
