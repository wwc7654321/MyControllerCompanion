@echo off
setlocal EnableExtensions
rem 打包成可分发 zip：先构建，再把托盘产物（不含配置/日志）压到 dist\。
pushd "%~dp0.."

for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "$m=Select-String -Path 'Directory.Build.props' -Pattern '<Version>(.+?)</Version>'; $m.Matches[0].Groups[1].Value"`) do set "VER=%%v"
if "%VER%"=="" set "VER=0.0.0"

call scripts\build.cmd
if errorlevel 1 (popd & exit /b 1)

set "SRC=src\MyControllerCompanion.Tray\bin\Release\net10.0-windows"
set "STAGE=dist\stage"
set "ZIP=dist\MyControllerCompanion-%VER%-win-x64.zip"

if not exist "%SRC%\MyControllerCompanion.exe" (
  echo [x] 找不到编译产物：%SRC%
  popd
  exit /b 1
)

if exist "%STAGE%" rd /s /q "%STAGE%"
mkdir "%STAGE%" >nul 2>&1

rem 只带运行必需的文件；配置和日志留给用户首次运行时生成
robocopy "%SRC%" "%STAGE%" *.exe *.dll *.json /XF profiles.json settings.json *.log >nul
if errorlevel 8 (
  echo [x] 复制失败，robocopy 返回 %errorlevel%
  popd
  exit /b 1
)

if exist "%ZIP%" del /f /q "%ZIP%"
powershell -NoProfile -Command "Compress-Archive -Path '%STAGE%\*' -DestinationPath '%ZIP%' -Force"
if errorlevel 1 (
  echo [x] 打包失败
  popd
  exit /b 1
)

rd /s /q "%STAGE%"
echo.
echo [OK] 已打包：%ZIP%
popd