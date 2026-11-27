@echo off
setlocal EnableExtensions
cd /d "%~dp0.."

for /f "usebackq delims=" %%v in (`pwsh -NoProfile -Command "(Select-String -Path 'Directory.Build.props' -Pattern '<Version>(.+?)</Version>').Matches[0].Groups[1].Value"`) do set "VER=%%v"
if "%VER%"=="" set "VER=0.0.0"

call scripts\build.cmd nopause
if errorlevel 1 (
  if "%~1"=="" pause
  exit /b 1
)

set "SRC=src\MyControllerCompanion.Tray\bin\Release\net10.0-windows"
set "SRCSC=src\MyControllerCompanion.Sidecar\bin\Release\net10.0-windows"
set "STAGE=dist\stage"
set "ZIP=dist\MyControllerCompanion-%VER%-win-x64.zip"

if not exist "%SRC%\MyControllerCompanion.exe" (
  echo [x] Missing build output: %SRC%
  if "%~1"=="" pause
  exit /b 1
)
if not exist "%SRCSC%\MyControllerCompanion.Sidecar.exe" (
  echo [x] Missing build output: %SRCSC%
  if "%~1"=="" pause
  exit /b 1
)

if exist "%STAGE%" rd /s /q "%STAGE%"
mkdir "%STAGE%" >nul 2>&1

rem Copy only what the app needs to run; config and log files are created on first run.
robocopy "%SRC%" "%STAGE%" *.exe *.dll *.json /XF profiles.json settings.json *.log >nul
if errorlevel 8 (
  echo [x] robocopy failed with %errorlevel%
  if "%~1"=="" pause
  exit /b 1
)

rem Sidecar goes into the zip as a subfolder: it is meant to be dropped into a game directory.
robocopy "%SRCSC%" "%STAGE%\sidecar" *.exe *.dll *.json /XF *.ini *.log >nul
if errorlevel 8 (
  echo [x] robocopy sidecar failed with %errorlevel%
  if "%~1"=="" pause
  exit /b 1
)

if exist "%ZIP%" del /f /q "%ZIP%"
pwsh -NoProfile -Command "Compress-Archive -Path '%STAGE%\*' -DestinationPath '%ZIP%' -Force"
if errorlevel 1 (
  echo [x] Packaging failed
  if "%~1"=="" pause
  exit /b 1
)

rd /s /q "%STAGE%"
echo.
echo [OK] Packaged: %ZIP%
if "%~1"=="" pause
exit /b 0