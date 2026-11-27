@echo off
setlocal
cd /d "%~dp0.."

echo Building Release...
dotnet build MyControllerCompanion.sln -c Release
if errorlevel 1 (
  echo.
  echo [x] Build FAILED. See the messages above.
  if "%~1"=="" pause
  exit /b 1
)

echo.
echo [OK] Build finished. Output:
echo    src\MyControllerCompanion.Tray\bin\Release\net10.0-windows\MyControllerCompanion.exe
echo    src\MyControllerCompanion.Sidecar\bin\Release\net10.0-windows\MyControllerCompanion.Sidecar.exe
if "%~1"=="" pause
exit /b 0