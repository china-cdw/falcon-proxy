# 游隼 Falcon

Windows 上的 mihomo 图形客户端：一个托盘程序 + 一个本地控制服务，把「订阅、挑节点、测速、分流、局域网共享」做成点几下就能完成。不用账号，不联云，全部在本机。

> 适合已经在用 mihomo 内核、但受够了手改 YAML 和一堆网页控制台的人。

## 功能

### 代理开关与模式
- 托盘一键开 / 关 Windows 系统代理，关掉窗口代理照常运行。
- 三种模式：规则分流（国外走代理、国内直连）、全局代理、全部直连。
- TUN 模式：游戏、不认系统代理的软件也能走。
- 切换前自动备份原代理设置，关闭时还原，不会把系统代理改乱。

### 订阅
- 支持 Clash / mihomo 订阅地址，也支持直接粘贴 ss / vmess / vless / trojan / hysteria2 / anytls 分享链接。
- 按订阅自身间隔自动更新，也可以点「立即更新」。
- 直接显示订阅流量（已用 / 总量）和到期时间；有些机场只在 Clash 系 UA 下返回流量头，这里会自动补一次请求。
- 订阅更新失败不会把旧节点冲掉。

### 节点列表
- 一次列出全部节点，显示延迟、测速结果、用途、综合分。
- 自动择优：按当前网络挑最快的一组。
- 勾选几个节点 →「应用勾选并生效」，自动写进负载均衡组，某个节点断了会自动换。
- 手动节点支持重命名、复制原始分享链接、删除；添加时自动读剪贴板。
- 右键菜单直接操作，不用回网页面板。

### 连接与共享
- 概览页显示当前连接数，「全部断开」一键清空。
- 局域网共享开关：打开后手机 / 平板在同一个 Wi-Fi 下填电脑 IP:10820 就能用，界面上直接给出地址并支持复制。
- 自动过滤 TUN 假地址，不会把 198.18.x.x 这种地址显示给你。

### 稳定性
- 后台健康检查：代理不通、面板没响应时自动尝试恢复。
- 托盘「修复代理（一键全修）」：重启内核、面板、托盘，按顺序拉起来。
- 单实例运行，重复打开只提示，不会起两份。

## 为什么比常见的做法省事

1. **只做 Windows 上真正需要的那一层。** 不装浏览器外壳、不要账号、不注册服务，一个 exe + 一个 Node 脚本。
2. **面向「机场订阅」用户设计。** 几十上百个节点一次测速，勾选即生效，不用手工编辑 `proxy-groups` 和 `rules`。
3. **流量和到期直接摆在首页。** 不用月底才发现流量跑完或订阅过期。
4. **断流有兜底。** 健康检查 + 一键修，比手动重启内核快。
5. **局域网共享是一个开关。** 不用再单独开热点或改防火墙规则文件。
6. **数据全在本地。** 面板令牌本地随机生成，节点、订阅、配置都不上传；面板只监听 127.0.0.1，写接口还要带令牌。

## 架构

```
┌──────────────────────────┐
│ Falcon.exe (WinForms)    │  托盘 + 窗口 + 右键菜单
│  App.cs / Tray.cs        │
└────────────┬─────────────┘
             │ HTTP + X-Panel 令牌
┌────────────▼─────────────┐
│ server.js  127.0.0.1:10830│  订阅抓取、节点管理、配置生成
└────────────┬─────────────┘
             │ 生成 config.yaml / 热重载
┌────────────▼─────────────┐
│ mihomo 内核              │  混合端口 10820 / 控制口 10821
└──────────────────────────┘
```

## 目录结构

```
falcon-proxy/
├─ panel/
│  ├─ App.cs              主窗口与全部页面
│  ├─ Tray.cs             托盘、单实例、右键菜单
│  ├─ server.js           本地控制服务（无第三方依赖）
│  ├─ index.html          可选的网页面板
│  ├─ app.manifest        Windows 10/11 兼容声明 + DPI
│  ├─ StartPanel.vbs      拉起 server.js，崩溃自动退避重试
│  ├─ set_proxy.ps1       开关系统代理并备份 / 还原原设置
│  ├─ install_task.ps1    注册面板开机自启任务
│  ├─ install_tray.ps1    注册托盘开机自启任务
│  └─ build.ps1           编译客户端
├─ StartMihomo.vbs        拉起 mihomo 内核，崩溃自动重启
├─ healthcheck.ps1        定时健康检查
├─ install_health.ps1     注册健康检查任务
└─ fix_proxy.bat          一键把三个任务都拉起来
```

## 环境要求

- Windows 10 / 11（x64）
- Node.js 18+（`node.exe` 在 PATH 里）
- .NET Framework 4.x（系统自带，编译用 `csc.exe`）
- mihomo 内核：自行下载 `mihomo-windows-amd64.exe`

## 快速开始

1. 下载 mihomo 内核，放到 `D:\Tools\mihomo\mihomo-windows-amd64.exe`。
2. 把本仓库内容放到 `D:\Tools\mihomo\`（默认路径；也可以改，见「换目录」）。
3. 编译客户端：运行 `panel\build.ps1`，或手动执行：

   ```powershell
   cd D:\Tools\mihomo\panel
   & "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe `
     /out:Falcon.exe /win32manifest:app.manifest `
     /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
     App.cs Tray.cs
   ```

4. 注册开机自启（管理员 PowerShell）：

   ```powershell
   powershell -ExecutionPolicy Bypass -File panel\install_task.ps1
   powershell -ExecutionPolicy Bypass -File panel\install_tray.ps1
   powershell -ExecutionPolicy Bypass -File install_health.ps1
   ```

5. 启动 `panel\Falcon.exe`，在「订阅」里填机场链接，勾节点，点「应用勾选并生效」。
6. 打开系统代理（托盘或窗口右上角按钮）。

### 换目录

默认根目录写死在两处：

- `panel/server.js` 第 9 行：`const DIR = 'D:/Tools/mihomo';`
- 各 `.vbs` / `.ps1` 里的绝对路径

改完重新编译 / 重新注册任务即可。

## 端口

| 端口 | 用途 |
|---|---|
| 10820 | 混合代理（HTTP + SOCKS5），系统代理和局域网共享都用它 |
| 10821 | mihomo 控制接口（仅本机） |
| 10830 | 本地控制服务 + 网页面板（仅 127.0.0.1） |
| 10840 | 测速专用代理出口 |

写接口需要请求头 `X-Panel: <token>`，令牌首次运行时随机生成在 `panel/token.txt`。

## 隐私

- 面板只监听 `127.0.0.1`，公网访问不到。
- 订阅地址、节点、令牌只存在本机文件里，代码里没有任何上报逻辑。
- 唯一的对外请求是你自己填的订阅地址，以及测速 / 延迟测试用的公开地址。

## 授权

- **个人使用免费**：可以自由使用、修改、分发，保留版权声明即可。
- **商业使用需要授权**：包括企业内部批量使用、对外提供服务、集成进商业产品等，请先通过本仓库 Issues 联系作者取得书面许可。
- 详见 [LICENSE](LICENSE)。

## 免责声明

本项目只是 mihomo 的图形前端。请遵守你所在地区的法律法规，仅将本软件用于合法用途；使用产生的一切后果由使用者自行承担。
