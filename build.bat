@echo off
setlocal
cd /d "%~dp0"
dotnet build TiaOpennessApp.csproj -c Debug
if errorlevel 1 (
    pause
    exit /b 1
)
echo.
echo Compilant TiaCatalogAdmin (CatalogAdmin\bin\Debug\net10.0-windows\TiaCatalogAdmin.exe)...
dotnet build CatalogAdmin\TiaCatalogAdmin.csproj -c Debug
if errorlevel 1 (
    pause
    exit /b 1
)
echo.
echo Compilant TiaTopologyEditor (Editor\bin\Debug\net10.0-windows\TiaTopologyEditor.exe)...
dotnet build Editor\TiaTopologyEditor.csproj -c Debug
if errorlevel 1 (
    pause
    exit /b 1
)
echo.
echo Compilant TIAO Engineering (Tiao\bin\Debug\net10.0-windows\TIAO.exe)...
dotnet build Tiao\TIAO.csproj -c Debug
if errorlevel 1 (
    pause
    exit /b 1
)
echo.
echo Actualitzant l'AllowList d'Openness per al nou binari...
call "%~dp0fix_allowlist.bat"
pause
