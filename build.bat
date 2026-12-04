@echo off
chcp 65001 >nul
setlocal

set VER=%~1
if "%VER%"=="" for /f "tokens=2 delims== " %%a in ('findstr /b "config/version" "%~dp0project.godot"') do set VER=%%a
if "%VER%"=="" set VER=0.3.0
set VER=%VER:"=%
set ENG=C:\Users\xijil\AppData\Local\Microsoft\WinGet\Packages\GodotEngine.GodotEngine.Mono_Microsoft.Winget.Source_8wekyb3d8bbwe\Godot_v4.7-stable_mono_win64\Godot_v4.7-stable_mono_win64.exe

echo === Building GameTycoon v%VER% ===
echo.

echo [0/4] Writing version to export_presets.cfg
powershell -ExecutionPolicy Bypass -File "%~dp0set_version.ps1" -ver "%VER%" -cfg "%~dp0export_presets.cfg"
if errorlevel 1 goto fail

echo [1/4] Clean and compile C# (Release)
if exist "%~dp0.godot\mono\temp" rmdir /S /Q "%~dp0.godot\mono\temp"
dotnet build "%~dp0GameTycoon.csproj" --configuration Release
if errorlevel 1 goto fail

echo [2/4] Copying steam_api64.dll to build output
copy /Y "%~dp0SteamLibs\steam_api64.dll" "%~dp0build\steam_api64.dll" >nul

echo [3/4] Exporting
call :run_export
if errorlevel 1 goto fail

echo [4/4] Copying music credits beside GameTycoon.exe
copy /B /Y "%~dp0MUSIC-NOTICES.txt" "%~dp0build\MUSIC-NOTICES.txt" >nul
if errorlevel 1 goto fail

echo.
if not exist "%~dp0build\mod_docs" mkdir "%~dp0build\mod_docs"
for %%F in (game-console.ps1 GAME_CONSOLE.md) do (
    copy /Y "%~dp0mod_docs\%%F" "%~dp0build\mod_docs\%%F" >nul
    if errorlevel 1 goto fail
)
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
