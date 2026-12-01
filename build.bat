@echo off
rem Builds WslDashboard.exe.
rem   build.bat              one small file -> publish\WslDashboard.exe  (needs the .NET 10 Desktop Runtime to run)
rem   build.bat standalone   one large file -> dist\WslDashboard.exe     (runs without .NET installed)
rem   build.bat run          regular build, then start the app
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
    echo The .NET SDK was not found. Install the .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0
    exit /b 1
)

rem A running copy keeps the exe locked, so it is closed first.
tasklist /fi "imagename eq WslDashboard.exe" 2>nul | find /i "WslDashboard.exe" >nul
if not errorlevel 1 (
    echo Closing the running WSL Dashboard...
    taskkill /im WslDashboard.exe /f >nul 2>nul
    ping -n 2 127.0.0.1 >nul
)

if /i "%~1"=="standalone" goto standalone

echo Building publish\WslDashboard.exe ...
if exist publish rmdir /s /q publish
dotnet publish src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish --nologo -v q
if errorlevel 1 goto failed
echo.
echo Done: %~dp0publish\WslDashboard.exe
if /i "%~1"=="run" start "" "%~dp0publish\WslDashboard.exe"
exit /b 0

:standalone
echo Building dist\WslDashboard.exe (single file, about 140 MB) ...
dotnet publish src -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist --nologo -v q
if errorlevel 1 goto failed
echo.
echo Done: %~dp0dist\WslDashboard.exe
exit /b 0

:failed
echo.
echo BUILD FAILED - see the messages above.
exit /b 1
