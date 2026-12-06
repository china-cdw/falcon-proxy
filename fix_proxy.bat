@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo 正在修复代理，请稍等...
tasklist /fi "imagename eq mihomo-windows-amd64.exe" | findstr /i "mihomo-windows-amd64" >nul
if errorlevel 1 start "" wscript.exe "%~dp0StartMihomo.vbs"
curl.exe -s -o NUL -w "%%{http_code}" --max-time 3 http://127.0.0.1:10830/api/status 2>nul | findstr "200" >nul
if errorlevel 1 start "" wscript.exe "%~dp0panel\StartPanel.vbs"
timeout /t 6 >nul
curl.exe -s -o NUL -w "%%{http_code}" --max-time 6 http://127.0.0.1:10830/api/status > "%TEMP%\falcon_fix.txt" 2>nul
set /p CODE=<"%TEMP%\falcon_fix.txt"
del "%TEMP%\falcon_fix.txt" >nul 2>&1
echo.
echo 面板返回码：%CODE%（200 就说明后台已经在跑了）
echo 如果还是不行，把下面的日志发给作者：%~dp0logs\daemon.log
echo.
pause
