@echo off
setlocal
cd /d "%~dp0"
set "EXE=%~dp0src\ArrayInputHardChar.App\bin\Release\net9.0-windows\ArrayInputHardChar.exe"

if not exist "%EXE%" (
    echo 首次啟動，正在建置行列30字根快查程式...
    dotnet build "%~dp0ArrayInputHardChar.sln" -c Release
    if errorlevel 1 (
        echo 建置失敗，請確認已安裝 .NET 9 SDK。
        pause
        exit /b 1
    )
)

start "" "%EXE%"
exit /b 0
