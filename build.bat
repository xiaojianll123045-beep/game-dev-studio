@echo off
chcp 65001 >nul
setlocal

set VER=%~1
if "%VER%"=="" for /f "tokens=2 delims== " %%a in ('findstr /b "config/version" "%~dp0project.godot"') do set VER=%%a
if "%VER%"=="" set VER=0.1
set VER=%VER:"=%
set ENG=C:\Users\xijil\AppData\Local\Microsoft\WinGet\Packages\GodotEngine.GodotEngine.Mono_Microsoft.Winget.Source_8wekyb3d8bbwe\Godot_v4.7-stable_mono_win64\Godot_v4.7-stable_mono_win64.exe

echo === Building GameTycoon v%VER% ===
echo.

echo [0/3] Writing version to export_presets.cfg
powershell -ExecutionPolicy Bypass -File "%~dp0set_version.ps1" -ver "%VER%" -cfg "%~dp0export_presets.cfg"
if errorlevel 1 goto fail

echo [1/3] Clean and compile C# (Release)
if exist "%~dp0.godot\mono\temp" rmdir /S /Q "%~dp0.godot\mono\temp"
dotnet build "%~dp0GameTycoon.csproj" --configuration Release
if errorlevel 1 goto fail

echo [2/3] Copying steam_api64.dll to build output
copy /Y "%~dp0SteamLibs\steam_api64.dll" "%~dp0build\steam_api64.dll" >nul

echo [3/3] Exporting
call :run_export
if errorlevel 1 goto fail

echo.
echo === Done === build\GameTycoon.exe v%VER%
exit /b 0

:fail
echo === Build FAILED ===
exit /b 1

:run_export
set ENG_PATH=%ENG%
if not exist "%ENG_PATH%" (
    echo Godot engine not found: %ENG_PATH%
    exit /b 1
)
"%ENG_PATH%" --headless --path "%~dp0." --export-release "Windows Desktop"
exit /b %ERRORLEVEL%