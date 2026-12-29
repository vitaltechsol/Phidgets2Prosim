@echo off
rem Builds a release from master: see make-release.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0make-release.ps1" %*
set result=%errorlevel%
pause
exit /b %result%
