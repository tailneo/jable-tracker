@echo off
chcp 65001 >nul
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo 未找到 .NET Framework 4.x 编译器: %CSC%
    pause
    exit /b 1
)
"%CSC%" /nologo /target:winexe /optimize+ /utf8output ^
  /win32icon:"%~dp0src\app.ico" ^
  /out:"%~dp0JableTop20新片助手.exe" ^
  /r:System.dll ^
  /r:System.Core.dll ^
  /r:System.Drawing.dll ^
  /r:System.Windows.Forms.dll ^
  /r:System.Web.Extensions.dll ^
  "%~dp0src\JableTop20Tracker.cs"
if %errorlevel% neq 0 (
    echo 编译失败！
    pause
    exit /b 1
)
echo 编译成功: %~dp0JableTop20新片助手.exe
