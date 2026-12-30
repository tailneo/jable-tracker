@echo off
chcp 65001 >nul
setlocal

set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Missing .NET Framework 4.x compiler: %CSC%
    exit /b 1
)

set "VER=%~1"
if "%VER%"=="" set "VER=1.6.0"
if /i "%VER:~0,1%"=="v" set "VER=%VER:~1%"

set "OUT_EXE=%~dp0JableTracker-v%VER%.exe"

echo Building J助手 Windows v%VER% ...
"%CSC%" /nologo /target:winexe /optimize+ /utf8output /warn:4 ^
  /win32icon:"%~dp0src\app.ico" ^
  /out:"%OUT_EXE%" ^
  /r:System.dll ^
  /r:System.Core.dll ^
  /r:System.Drawing.dll ^
  /r:System.Windows.Forms.dll ^
  /r:System.Web.Extensions.dll ^
  "%~dp0src\*.cs"

if %errorlevel% neq 0 (
    echo Build failed!
    exit /b 1
)

echo Build succeeded: %OUT_EXE%
endlocal
