@echo off
setlocal
echo Building IOFlint (Release | AnyCPU)...
dotnet build "%~dp0src\IOFlint.sln" -c Release --no-incremental
if errorlevel 1 (
    echo.
    echo Build failed. Make sure the .NET SDK is installed and on PATH.
    pause
    exit /b 1
)
if not exist "%~dp0Release" mkdir "%~dp0Release"
copy /Y "%~dp0src\bin\Release\net48\IOFlint.exe" "%~dp0Release\IOFlint.exe" >nul
echo.
echo Build succeeded! Output copied to Release\IOFlint.exe
pause
