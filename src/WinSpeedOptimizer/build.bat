@echo off
chcp 65001 >nul
setlocal

set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"

echo Dang bien dich WinSpeedOptimizer.exe (Windows GUI) ...
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 /r:System.ServiceProcess.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /win32manifest:"%~dp0app.manifest" /out:"%~dp0WinSpeedOptimizer.exe" "%~dp0Program.cs"
if %ERRORLEVEL% neq 0 exit /b %ERRORLEVEL%

echo [OK] Da tao thanh cong: %~dp0WinSpeedOptimizer.exe
endlocal
