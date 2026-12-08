@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo 正在一键修复：先保证你能上网，再修代理...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0healthcheck.ps1" -Fix
echo.
type "%~dp0logs\fix.log" 2>nul | more +1
echo.
echo 如果还是上不了网，双击桌面「游隼 Falcon」后再点托盘右键「一键恢复上网（关代理直连）」。
pause