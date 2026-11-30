@echo off
cd /d "%~dp0"
if "%~1"=="" (echo Drag a .bin backup file onto this .bat & pause & exit /b 2)
echo This will WRITE "%~1" to the controller.
pause
SN30Tool.exe restore "%~1"
pause
