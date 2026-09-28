@echo off
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File "%~dp0Export-VMapMobile.ps1" %*
if errorlevel 1 pause
