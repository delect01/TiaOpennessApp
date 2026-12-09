@echo off
setlocal EnableExtensions
cd /d "%~dp0"

rem ------------------------------------------------------------------
rem  Distributable package of TIAO Engineering (ROADMAP R4) in dist\
rem    dist\TIAO_<date>\         folder ready to run
rem       TIAO.exe (+ .NET 10, self-contained)
rem       engine\TiaOpennessApp.exe (+ DLLs, appsettings.json)   TIA Portal Openness V21, .NET 4.8
rem       fix_allowlist.bat  README.md  CLI.md
rem    dist\TIAO_<date>.zip      same folder, zipped
rem    dist\TIAO_<date>.msi      installer (Program Files\TIAO Engineering)
rem ------------------------------------------------------------------

for /f %%d in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd_HHmm"') do set "STAMP=%%d"
set "PKGNAME=TIAO_%STAMP%"
set "DIST=%~dp0dist"
set "PKG=%DIST%\%PKGNAME%"
set "ENGINE_OUT=%~dp0bin\Release\net48"

echo [1/6] Compilant el motor (Release)...
dotnet build TiaOpennessApp.csproj -c Release -nologo -v q
if errorlevel 1 goto :fail

echo [2/6] Publicant TIAO Engineering (autocontingut, win-x64) a "%PKG%"...
if exist "%PKG%" rmdir /s /q "%PKG%"
dotnet publish Tiao\TIAO.csproj -c Release -r win-x64 --self-contained true ^
    -p:SatelliteResourceLanguages=en -p:DebugType=none -o "%PKG%" -nologo -v q
if errorlevel 1 goto :fail

echo [3/6] Copiant el motor a "%PKG%\engine"...
robocopy "%ENGINE_OUT%" "%PKG%\engine" /E /NFL /NDL /NJH /NJS /NP /XF *.pdb tia_topology.db >nul
if errorlevel 8 goto :fail
rem appsettings without user paths: the installed engine uses Documents\TIAO
copy /y "installer\appsettings.installed.json" "%PKG%\engine\appsettings.json" >nul
if exist "catalog\*" robocopy "catalog" "%PKG%\engine\catalog" /E /NFL /NDL /NJH /NJS /NP >nul

echo [4/6] Documentacio i script d'AllowList...
for %%f in (README.md CLI.md) do if exist "%%f" copy /y "%%f" "%PKG%\" >nul
> "%PKG%\fix_allowlist.bat" (
    echo @echo off
    echo setlocal
    echo set "EXE=%%~dp0engine\TiaOpennessApp.exe"
    echo "%%EXE%%" --check-allowlist ^>nul 2^>^&1
    echo if not errorlevel 1 ^(
    echo     echo AllowList ja es valida per al motor.
    echo     exit /b 0
    echo ^)
    echo echo Calen permisos d'administrador per escriure a HKLM. Demanant elevacio...
    echo powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%%EXE%%' -ArgumentList '--fix-allowlist' -Verb RunAs -Wait"
    echo "%%EXE%%" --check-allowlist
    echo exit /b %%errorlevel%%
)

echo [5/6] Comprimint ZIP...
if exist "%PKG%.zip" del /q "%PKG%.zip"
powershell -NoProfile -Command "Compress-Archive -Path '%PKG%' -DestinationPath '%PKG%.zip' -Force"
if errorlevel 1 goto :fail

echo [6/6] Generant l'instal.lador MSI...
rem MSI version 1.<year>.<day of year*100+hour>: grows with every package, so it upgrades the previous one
for /f %%v in ('powershell -NoProfile -Command "$d=Get-Date; '1.{0}.{1}' -f ($d.Year-2000), ($d.DayOfYear*100+$d.Hour)"') do set "MSIVER=%%v"
set "MSI=%DIST%\%PKGNAME%.msi"
where wix >nul 2>&1
if errorlevel 1 (
    echo ERROR: no es troba 'wix'. Instal.la'l amb: dotnet tool install -g wix --version 6.0.2
    echo        i les extensions: wix extension add -g WixToolset.UI.wixext/6.0.2 WixToolset.Util.wixext/6.0.2
    goto :fail
)
wix build "installer\TiaOpennessApp.wxs" -arch x64 ^
    -ext WixToolset.UI.wixext -ext WixToolset.Util.wixext ^
    -d "SourceDir=%PKG%" -d "Version=%MSIVER%" -culture ca-ES -culture en-US ^
    -o "%MSI%"
if errorlevel 1 goto :fail
if exist "%DIST%\%PKGNAME%.wixpdb" del /q "%DIST%\%PKGNAME%.wixpdb"

echo.
echo Paquet generat (versio %MSIVER%):
echo   Instal.lador: %MSI%
echo   Carpeta:      %PKG%
echo   ZIP:          %PKG%.zip
echo.
echo Instal.lacio per defecte a "C:\Program Files\TIAO Engineering" (substitueix TiaOpennessApp).
echo Silenciosa: msiexec /i "%MSI%" INSTALLFOLDER="D:\Altra\Carpeta" /qn
echo Dades d'usuari: %%USERPROFILE%%\Documents\TIAO   Configuracio: %%APPDATA%%\TIAO\settings.json
echo.
echo Requisits a la maquina desti: TIA Portal V21 instal.lat (Openness), usuari al grup
echo "Siemens TIA Openness" i .NET Framework 4.8. TIAO porta el seu .NET 10.
endlocal
exit /b 0

:fail
echo ERROR: el paquet no s'ha pogut generar (vegeu el missatge de sobre).
pause
exit /b 1
