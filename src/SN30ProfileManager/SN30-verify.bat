@echo off
cd /d "%~dp0"
if "%~1"=="" (echo Drag a .bin backup file onto this .bat file. & pause & exit /b 2)
SN30ProfileManager.exe verify "%~1"
pause
