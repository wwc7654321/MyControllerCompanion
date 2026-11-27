@echo off
setlocal
rem 构建 Release 产物。需要 .NET 10 SDK。
pushd "%~dp0.."
dotnet build MyControllerCompanion.sln -c Release
if errorlevel 1 (
  echo.
  echo [x] 构建失败
  popd
  exit /b 1
)
echo.
echo [OK] 产物：
echo      src\MyControllerCompanion.Tray\bin\Release\net10.0-windows\MyControllerCompanion.exe
echo      src\MyControllerCompanion.Sidecar\bin\Release\net10.0-windows\MyControllerCompanion.Sidecar.exe
popd