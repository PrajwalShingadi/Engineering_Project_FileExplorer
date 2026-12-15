@echo off
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo The .NET 10 SDK is not installed. Install it from Microsoft, then run this again.
  pause
  exit /b 1
)
echo Running tests...
dotnet run --project tests\Tests\Tests.csproj -c Release > build-log.txt 2>&1
if errorlevel 1 goto failed
echo Building the app...
dotnet publish src\App\App.csproj -c Release -o publish >> build-log.txt 2>&1
if errorlevel 1 goto failed
echo.
echo Done. Start publish\ProjectFileTracker.exe to install or update the app.
pause
exit /b 0
:failed
type build-log.txt
echo.
echo Something failed. Send the file build-log.txt to Claude.
pause
exit /b 1
