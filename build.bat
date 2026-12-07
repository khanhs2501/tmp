@echo off
chcp 65001 >nul
setlocal

set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%CSC%" (
    echo [LOI] Khong tim thay trinh bien dich C# ^(csc.exe^) cua .NET Framework 4.
    pause
    exit /b 1
)

echo Dang bien dich TempCleaner.exe ...
"%CSC%" /nologo /target:exe /optimize+ /platform:anycpu /codepage:65001 /win32manifest:"%~dp0app.manifest" /out:"%~dp0TempCleaner.exe" "%~dp0Program.cs"

if %ERRORLEVEL% neq 0 (
    echo [LOI] Bien dich that bai!
    pause
    exit /b %ERRORLEVEL%
)

echo Dang dong bo ban build vao web\downloads ...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$root = '%~dp0'.TrimEnd('\'); " ^
  "$dl = Join-Path $root 'web\downloads'; " ^
  "New-Item -ItemType Directory -Path $dl -Force | Out-Null; " ^
  "Copy-Item (Join-Path $root 'TempCleaner.exe') (Join-Path $dl 'TempCleaner.exe') -Force; " ^
  "$zip = Join-Path $dl 'TempCleaner.zip'; " ^
  "if (Test-Path $zip) { Remove-Item $zip -Force }; " ^
  "Compress-Archive -Path (Join-Path $root 'TempCleaner.exe'), (Join-Path $root 'README.md') -DestinationPath $zip -Force; " ^
  "$hash = (Get-FileHash (Join-Path $dl 'TempCleaner.exe') -Algorithm SHA256).Hash; " ^
  "$exeKb = '{0:0.0} KB' -f ((Get-Item (Join-Path $dl 'TempCleaner.exe')).Length / 1024); " ^
  "$zipKb = '{0:0.0} KB' -f ((Get-Item $zip).Length / 1024); " ^
  "$json = [ordered]@{ version = '2.0.0'; exeSize = $exeKb; zipSize = $zipKb; exeSha256 = $hash; updatedAt = (Get-Date -Format 'yyyy-MM-dd') } | ConvertTo-Json; " ^
  "[System.IO.File]::WriteAllText((Join-Path $dl 'version.json'), $json, (New-Object System.Text.UTF8Encoding($false)))"

echo [OK] Da tao thanh cong TempCleaner.exe va cap nhat goi tai web\downloads!
endlocal
