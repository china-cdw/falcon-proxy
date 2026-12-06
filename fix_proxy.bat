@echo off
chcp 65001 >nul
echo 正在启动代理相关服务，请稍等...
schtasks /run /tn "DSH-MihomoProxy" >nul 2>&1
schtasks /run /tn "DSH-MihomoPanel" >nul 2>&1
schtasks /run /tn "DSH-MihomoTray" >nul 2>&1
timeout /t 6 >nul
powershell -NoProfile -Command "try { $r=(Invoke-WebRequest -Uri 'http://127.0.0.1:10830/api/status' -UseBasicParsing -TimeoutSec 6); '面板状态: ' + $r.StatusCode } catch { '面板没起来，把 D:/Tools/mihomo/logs/daemon.log 发给管理员' }"
echo.
echo 提示：显示 200 就说明代理和面板都在跑了。
pause
