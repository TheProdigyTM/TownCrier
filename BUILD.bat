@echo off
setlocal
rem Town Crier - SPT 5.0 (client + server). Builds both halves and one release zip.
rem Nothing is copied into any game folder.
rem If your SPT install is not at D:\SPT 5.0, run:  BUILD.bat "C:\path\to\your\SPT"
cd /d "%~dp0"
set SPTARG=
if not "%~1"=="" set SPTARG=-p:SptDir="%~1"

echo Building the Town Crier CLIENT ...
dotnet build Client\Client.csproj -c Release %SPTARG%
if errorlevel 1 goto :fail

echo Building the Town Crier SERVER and the zip ...
dotnet build Server\Server.csproj -c Release %SPTARG%
if errorlevel 1 goto :fail

echo.
echo Done. Zip: %~dp0Server\bin\TownCrier.zip
echo Nothing was copied into any game folder.
pause
exit /b 0

:fail
echo.
echo BUILD FAILED. Check the red error lines above.
pause
exit /b 1
