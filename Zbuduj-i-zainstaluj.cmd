@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install.ps1" -GamePath "%~1"
set "GK2_EXIT=%ERRORLEVEL%"
if not "%GK2_EXIT%"=="0" echo Instalacja nieudana. Sprawdz Install.log.
pause
exit /b %GK2_EXIT%
