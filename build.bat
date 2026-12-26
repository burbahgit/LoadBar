@echo off
rem "build.bat /ci" only builds: it does not wait for a key or start the program.
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "CI_BUILD="
if /i "%~1"=="/ci" set "CI_BUILD=1"
if not exist "%CSC%" (
  echo The .NET Framework 4 compiler was not found at:
  echo   %CSC%
  if not defined CI_BUILD pause
  exit /b 1
)
rem Close a running copy, otherwise LoadBar.exe cannot be replaced.
taskkill /im LoadBar.exe /f >nul 2>&1 && ping -n 2 127.0.0.1 >nul
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /win32manifest:src\app.manifest /out:LoadBar.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll src\*.cs
if errorlevel 1 (
  echo.
  echo Build failed. The lines above say why.
  if not defined CI_BUILD pause
  exit /b 1
)
echo Built LoadBar.exe
if not defined CI_BUILD start "" "%~dp0LoadBar.exe"
