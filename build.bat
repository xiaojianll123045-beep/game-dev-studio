@echo off
chcp 65001 >nul
setlocal
set ENG=C:\Users\xijil\AppData\Local\Microsoft\WinGet\Packages\GodotEngine.GodotEngine.Mono_Microsoft.Winget.Source_8wekyb3d8bbwe\Godot_v4.7-stable_mono_win64\Godot_v4.7-stable_mono_win64_console.exe
if not exist "%ENG%" exit /b 1
if not exist "%~dp0build" mkdir "%~dp0build"
if exist "%~dp0build\GameTycoon.pck" (echo Unexpected legacy PCK in build & exit /b 1)
if exist "%~dp0build\steam_appid.txt" (echo AppID belongs in data & exit /b 1)
set "LOOSE=%~dp0.godot\build-loose-%RANDOM%-%RANDOM%"
if exist "%LOOSE%" exit /b 1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0package-loose.ps1" -SourceRoot "%~dp0." -ContentRoot "%LOOSE%\content" -Scratch "%LOOSE%" -GodotPath "%ENG%"
if errorlevel 1 goto fail
echo Staged in "%LOOSE%\content"
if /i "%~1"=="--stage-only" exit /b 0
robocopy "%LOOSE%\content" "%~dp0build" /E /XJ /R:1 /W:1 /NFL /NDL /NJH /NJS /NP /L
if errorlevel 8 goto fail
robocopy "%LOOSE%\content" "%~dp0build" /E /XJ /R:1 /W:1 /NFL /NDL /NJH /NJS /NP
if errorlevel 8 goto fail
copy /B /Y "%~dp0MUSIC-NOTICES.txt" "%~dp0build\MUSIC-NOTICES.txt" >nul
if errorlevel 1 goto fail

echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0release.ps1" -StageContent "%~dp0build"
if errorlevel 1 goto fail
for %%p in (supporter_wardrobe supporter_launch_night) do if exist "%~dp0build\DLC\%%p\" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0release.ps1" -StageContent "%~dp0build" -SupporterPack %%p
    if errorlevel 1 goto fail
)
echo === Done === build\GameTycoon.exe
exit /b 0

:fail
echo === Build FAILED ===
exit /b 1
