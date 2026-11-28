@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0release.ps1" %*
set "RELEASE_EXIT=%ERRORLEVEL%"
pause
exit /b %RELEASE_EXIT%
