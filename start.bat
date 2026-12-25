@echo off
setlocal
cd /d "%~dp0"
set "EXE=%~dp0src\ArrayInputHardChar.App\bin\Release\net9.0-windows\ArrayInputHardChar.exe"

if exist "%EXE%" goto :run

echo Building ArrayInputHardChar Release...
dotnet build "%~dp0ArrayInputHardChar.sln" -c Release
if errorlevel 1 goto :build_failed

:run
start "" "%EXE%"
exit /b 0

:build_failed
echo Build failed. Please verify .NET 9 SDK is installed.
pause
exit /b 1
