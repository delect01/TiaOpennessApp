@echo off
rem Starts TIAO Engineering (built by build.bat). TIA functions use bin\Debug\net48\TiaOpennessApp.exe.
setlocal
set "EXE=%~dp0Tiao\bin\Debug\net10.0-windows\TIAO.exe"
if not exist "%EXE%" (
    echo No existeix "%EXE%". Compila primer amb build.bat.
    pause
    exit /b 1
)
start "" "%EXE%"
