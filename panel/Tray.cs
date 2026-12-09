using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Management;
using System.IO;
using System.Text;
using System.Threading;
using System.Linq;
using System.Windows.Forms;

class DarkTable : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground { get { return P.Card; } }
    public override Color ImageMarginGradientBegin { get { return P.Card; } }
    public override Color ImageMarginGradientMiddle { get { return P.Card; } }
    public override Color ImageMarginGradientEnd { get { return P.Card; } }
    public override Color MenuBorder { get { return P.Line; } }
    public override Color MenuItemBorder { get { return P.Card2; } }
    public override Color MenuItemSelected { get { return P.Card2; } }
    public override Color MenuItemSelectedGradientBegin { get { return P.Card2; } }
    public override Color MenuItemSelectedGradientEnd { get { return P.Card2; } }
    public override Color SeparatorDark { get { return P.Line; } }
    public override Color SeparatorLight { get { return P.Line; } }
}

// 托盘右键菜单用浅色主题：白底黑字，任何 Windows 主题下都清楚
class LightTable : ProfessionalColorTable
{
    static readonly Color Paper = Color.FromArgb(255, 252, 252, 253);
    static readonly Color Hover = Color.FromArgb(255, 232, 238, 246);
    static readonly Color Border = Color.FromArgb(255, 208, 214, 222);
    public override Color ToolStripDropDownBackground { get { return Paper; } }
    public override Color ImageMarginGradientBegin { get { return Paper; } }
    public override Color ImageMarginGradientMiddle { get { return Paper; } }
    public override Color ImageMarginGradientEnd { get { return Paper; } }
    public override Color MenuBorder { get { return Border; } }
    public override Color MenuItemBorder { get { return Hover; } }
    public override Color MenuItemSelected { get { return Hover; } }
    public override Color MenuItemSelectedGradientBegin { get { return Hover; } }
    public override Color MenuItemSelectedGradientEnd { get { return Hover; } }
    public override Color SeparatorDark { get { return Border; } }
    public override Color SeparatorLight { get { return Border; } }
}

// Explorer 重启（或任务栏重新创建）后会广播 TaskbarCreated，托盘图标必须重新添加，
// 否则进程还活着但右下角图标消失，用户以为程序没开。
class TrayHook : NativeWindow
{
    TrayCtx owner;
    public TrayHook(TrayCtx o)
    {
        owner = o;
        CreateParams cp = new CreateParams();
        cp.Caption = "FalconTrayHook";
        cp.X = -32000;
        cp.Y = -32000;
        cp.Width = 1;
        cp.Height = 1;
        cp.Style = unchecked((int)0x80000000);
        CreateHandle(cp);
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == TrayCtx.WmTaskbarCreated) { owner.ReAddIcon(); }
        base.WndProc(ref m);
    }
}

class TrayCtx : ApplicationContext
{
    // 一律用绝对路径：裸名 "powershell.exe" 会先在程序所在目录找，
    // 而安装目录在用户可写的 LOCALAPPDATA 下，等于给「同名文件顶替」留了口子。
    static readonly string PS_EXE = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    static readonly string CMD_EXE = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    MainForm form;
    NotifyIcon ni;
    TrayHook hook;
    ContextMenuStrip menu;
    System.Windows.Forms.Timer timer;
    Ov data = new Ov();
    bool polling;
    bool working;
    string lastError = "";

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
    static extern int RegisterWindowMessage(string lpString);
    public static readonly int WmTaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    public TrayCtx(MainForm f)
    {
        form = f;
        f.Tray = this;
        IntPtr h = f.Handle;

        // 用户明确要求：托盘菜单浅色底 + 黑字
        try { File.Delete(Path.Combine(FDir.Root, "fully-quit.flag")); } catch (Exception) { }
        ToolStripManager.Renderer = new ToolStripProfessionalRenderer(new LightTable());
        menu = new ContextMenuStrip();
        menu.Font = P.F(P.Body);
        menu.BackColor = Paper;
        menu.ForeColor = MenuText;
        menu.Renderer = new ToolStripProfessionalRenderer(new LightTable());
        menu.RenderMode = ToolStripRenderMode.Professional;
        // 不注册 Opening：菜单内容在 MouseUp 里已经重建过，Opening 再重建一次
        // 会把刚显示出来的菜单项 Dispose 掉（偶发空白项、点不中、菜单尺寸抖动）。
        // 数据靠 10 秒一次的 Refresh() 刷新，够新。

        ni = new NotifyIcon();
        ni.Icon = Ico.Tray;
        ni.Text = "游隼 Falcon";
        ni.MouseUp += delegate (object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) { return; }
            try
            {
                BuildMenu();
                menu.Show(Cursor.Position);
            }
            catch (Exception) { }
        };
        ni.Visible = true;
        ni.DoubleClick += delegate { form.Flash(); };
        hook = new TrayHook(this);

        timer = new System.Windows.Forms.Timer();
        timer.Interval = 10000;
        timer.Tick += delegate { Refresh(); };
        timer.Start();
        EnsureBackend();
        Refresh();
    }

    public void DebugShowMenu()
    {
        BuildMenu();
        menu.Show(Cursor.Position);
    }

    ToolStripMenuItem Item(string text, Action act)
    {
        ToolStripMenuItem it = new ToolStripMenuItem(text);
        it.ForeColor = MenuText;
        if (act != null) { it.Click += delegate { act(); }; }
        return it;
    }

    void BuildMenu()
    {
        for (int i = menu.Items.Count - 1; i >= 0; i--) { ToolStripItem oi = menu.Items[i]; if (oi != null) { oi.Dispose(); } }
        menu.Items.Clear();
        ToolStripMenuItem head = Item("系统代理：" + (data.ProxyOn ? "已开启" : "已关闭") + "    模式：" + ModeName(data.Mode), null);
        // Enabled=false 的项在深色菜单里会被系统画成灰字，几乎不可读；
        // 保持 Enabled=true 但不给点击动作，靠自定义渲染器显示正常色
        head.Font = P.FB(P.Body);
        head.ForeColor = MenuText;
        menu.Items.Add(head);
        if (data.Busy)
        {
            ToolStripMenuItem bs = Item("后台正在测速…", null);
            bs.Font = P.F(P.Tiny);
            bs.ForeColor = MenuWarn;
            menu.Items.Add(bs);
        }
        if (lastError != "")
        {
            ToolStripMenuItem er = Item("后台异常：" + lastError, null);
            er.Enabled = false;
            er.ForeColor = MenuErr;
            menu.Items.Add(er);
        }
        menu.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem p = Item(data.ProxyOn ? "关闭系统代理（全部直连）" : "开启系统代理", delegate { ToggleProxy(!data.ProxyOn); });
        p.Checked = data.ProxyOn;
        menu.Items.Add(p);

        ToolStripMenuItem modes = Item("代理模式", null);
        modes.DropDownItems.Add(ModeItem("规则分流（国外代理、国内直连）", "rule"));
        modes.DropDownItems.Add(ModeItem("全局代理（全部走代理）", "global"));
        modes.DropDownItems.Add(ModeItem("直连不代理（最快）", "direct"));
        menu.Items.Add(modes);

        menu.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem main = Item("主出口：" + (data.MainNow == "" ? "-" : data.MainNow), null);
        if (data.Pool.Count == 0) { ToolStripMenuItem empty = Item("（池里还没有节点）", null); empty.Enabled = false; main.DropDownItems.Add(empty); }
        int pi = 0;
        foreach (string n in data.Pool)
        {
            if (++pi > 12) { break; }
            string nm = n;
            ToolStripMenuItem mi = Item(NodeText(nm), delegate { SetGroupNode("主出口", nm); });
            mi.Checked = nm == data.MainNow;
            mi.CheckOnClick = false;
            main.DropDownItems.Add(mi);
        }
        if (data.Pool.Count > 12) { main.DropDownItems.Add(Item("还有 " + (data.Pool.Count - 12) + " 个…（在主界面选）", delegate { form.Flash(); })); }
        menu.Items.Add(main);

        ToolStripMenuItem live = Item("直播 / 视频出口：" + (data.LiveNow == "" ? "-" : data.LiveNow), null);
        int li = 0;
        foreach (string n in data.LiveAll)
        {
            if (++li > 12) { break; }
            string nm = n;
            ToolStripMenuItem mi = Item(NodeText(nm), delegate { SetGroupNode("流媒体", nm); });
            mi.Checked = nm == data.LiveNow;
            live.DropDownItems.Add(mi);
        }
        if (data.LiveAll.Count > 12) { live.DropDownItems.Add(Item("还有 " + (data.LiveAll.Count - 12) + " 个…（在主界面选）", delegate { form.Flash(); })); }
        menu.Items.Add(live);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("自动择优（约 1-3 分钟）", AutoPick));
        menu.Items.Add(Item("测延迟（当前池）", TestAll));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("打开主界面", delegate { form.Flash(); }));
        menu.Items.Add(Item("打开网页面板", delegate { OpenUrl("http://127.0.0.1:10830/"); }));
        // metacubexd 高级面板：内核自带，可看实时连接、规则和日志；首次打开要填面板密钥（panel\secret.txt）
        menu.Items.Add(Item("高级面板（连接 / 规则 / 日志）", delegate { OpenUrl("http://127.0.0.1:10821/ui/"); }));
        menu.Items.Add(Item("查看日志", delegate { OpenUrl(Path.Combine(FDir.Panel, "server.log")); }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("重启后台（修好卡住/没网）", RestartPanel));
        menu.Items.Add(Item("修复代理（一键全修）", delegate { RunHealth("-Fix", "修复代理"); }));
        menu.Items.Add(Item("一键恢复上网（关代理直连）", delegate { RunHealth("-Rescue", "恢复上网"); }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("退出界面（代理继续运行）", Quit));
        menu.Items.Add(Item("完全退出（关闭代理并结束所有进程）", QuitAll));
    }

    ToolStripMenuItem ModeItem(string text, string mode)
    {
        ToolStripMenuItem it = Item(text, delegate { SetMode(mode); });
        it.Checked = data.Mode == mode;
        return it;
    }

    static string ModeName(string m)
    {
        if (m == "global") { return "全局代理"; }
        if (m == "direct") { return "直连不代理"; }
        return "规则分流";
    }

    public void Refresh()
    {
        if (polling) { return; }
        polling = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                string s = Api.Get("/api/overview");
                Ov o = Ov.Parse(s);
                try
                {
                    form.BeginInvoke((MethodInvoker)delegate
                    {
                        data = o;
                        lastError = "";
                        OnData();
                    });
                }
                catch (Exception) { }
            }
            catch (Exception ex)
            {
                // 鉴权失败（403）说明面板还活着，只是令牌对不上；
                // 这种情况下重启面板没有意义，反而会陷入"重启→还是 403"的死循环。
                bool authFail = ex.Message != null && ex.Message.IndexOf("missing token") >= 0;
                try
                {
                    form.BeginInvoke((MethodInvoker)delegate
                    {
                        lastError = authFail ? "令牌不一致，请重启客户端" : ex.Message;
                        ni.Icon = Ico.Bad;
                        ni.Text = Clip("游隼 Falcon\n" + (authFail ? "令牌不一致" : "后台没响应"), 63);
                    });
                }
                catch (Exception) { }
                // 鉴权失败不重启面板：它没坏，重启也没用，只会反复重启
                if (!authFail) { EnsureBackend(); }
            }
            finally { polling = false; }
        });
    }

    void OnData()
    {
        // 忙碌（测速/择优中）用黄色图标，让用户不悬停也能看出后台正在干活
        ni.Icon = data.Busy ? Ico.Warn : (data.ProxyOn ? Ico.Tray : Ico.Off);
        string t = "游隼 Falcon\n代理 " + (data.ProxyOn ? "开" : "关") + " · " + ModeName(data.Mode) + "\n主出口 " + (data.MainNow == "" ? "-" : data.MainNow) + (data.Busy ? "\n测试中…" : "");
        ni.Text = Clip(t, 63);
        if (form.Visible) { form.Apply(data); }
    }

    static string Clip(string s, int n)
    {
        if (s == null) { return ""; }
        return s.Length <= n ? s : s.Substring(0, n);
    }

    void Run(string label, Func<string> work, Action<string> done)
    {
        if (working) { Balloon("正在忙", "上一个操作还没结束"); return; }
        working = true;
        Balloon(label, "已经开始，完成会再提醒你");
        ThreadPool.QueueUserWorkItem(delegate
        {
            string r = "";
            string err = "";
            try { r = work(); }
            catch (Exception ex) { err = ex.Message; }
            finally { working = false; }
            try
            {
                form.BeginInvoke((MethodInvoker)delegate
                {
                    if (err != "") { Balloon(label + "失败", err); }
                    else { try { done(r); } catch (Exception e2) { Balloon(label + "出错", e2.Message); } }
                    Refresh();
                });
            }
            catch (Exception) { }
        });
    }

    void ToggleProxy(bool on)
    {
        Run(on ? "开启系统代理" : "关闭系统代理", delegate
        {
            return Api.Post("/api/proxy", "{\"on\":" + (on ? "true" : "false") + "}", 40000);
        }, delegate(string r)
        {
            if (r.IndexOf("\"ok\":true") < 0) { Balloon("切换失败", Err(r)); }
            else { Balloon(on ? "系统代理已开启" : "系统代理已关闭", on ? "浏览器和软件重新走代理" : "现在全部直连，包括国外网站"); }
        });
    }

    void SetMode(string m)
    {
        Run("切换模式", delegate { return Api.Post("/api/mode", "{\"mode\":\"" + m + "\"}", 90000); },
            delegate(string r)
            {
                if (r.IndexOf("\"ok\":true") < 0) { Balloon("切换失败", Err(r)); }
                else { Balloon("模式已切换", ModeName(m)); }
            });
    }

    void SetGroupNode(string group, string name)
    {
        string body = "{\"group\":" + J.Q(group) + ",\"name\":" + J.Q(name) + "}";
        Run("切换出口", delegate { return Api.Post("/api/select", body, 90000); },
            delegate(string r)
            {
                if (r.IndexOf("\"ok\":true") < 0) { Balloon("切换失败", Err(r)); }
                else { Balloon("出口已切换", group + " → " + name); }
            });
    }

    void AutoPick()
    {
        Run("自动择优", delegate { return Api.Post("/api/autopick", "{\"count\":6}", 600000); },
            delegate(string r)
            {
                if (r.IndexOf("\"ok\":true") < 0) { Balloon("自动择优失败", Err(r)); return; }
                Dictionary<string, object> d = J.Obj(r);
                StringBuilder sb = new StringBuilder();
                foreach (object x in J.L(d, "picked")) { if (sb.Length > 0) { sb.Append("、"); } sb.Append(Convert.ToString(x)); }
                Balloon("自动择优完成", sb.Length == 0 ? "已应用" : "已选：" + sb.ToString());
            });
    }

    void TestAll()
    {
        Run("测延迟", delegate { return Api.Post("/api/testall", "{}", 180000); },
            delegate(string r)
            {
                if (r.IndexOf("\"ok\":true") < 0) { Balloon("测延迟失败", Err(r)); }
                else { Balloon("测延迟完成", "打开主界面可以看结果"); }
            });
    }

    static string Err(string r)
    {
        try
        {
            Dictionary<string, object> d = J.Obj(r);
            string e = J.S(d, "error");
            if (e == "busy") { return "后台正在跑别的任务，等它结束再试"; }
            if (e != "") { return e; }
        }
        catch (Exception) { }
        return r != null && r.Length > 120 ? r.Substring(0, 120) : r;
    }

    void Balloon(string title, string text)
    {
        try { ni.ShowBalloonTip(3500, title, text, ToolTipIcon.Info); }
        catch (Exception) { }
    }

    // 一键修复 / 一键恢复：调 healthcheck.ps1，跑完把最后一行结果用气泡告诉用户
    void RunHealth(string arg, string title)
    {
        string ps = Path.Combine(FDir.Root, "healthcheck.ps1");
        if (!File.Exists(ps)) { Balloon(title, "找不到自愈脚本 healthcheck.ps1"); return; }
        Balloon(title, arg == "-Fix" ? "正在检查内核、面板和系统代理，最多等 40 秒…" : "正在关闭系统代理和 TUN，马上就能直连上网…");
        Process proc = null;
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo(PS_EXE, "-NoProfile -ExecutionPolicy Bypass -File \"" + ps + "\" " + arg);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            proc = Process.Start(psi);
        }
        catch (Exception ex) { Balloon(title, "执行失败：" + ex.Message); return; }
        Process p2 = proc;
        System.Windows.Forms.Timer wt = new System.Windows.Forms.Timer();
        int ticks = 0;
        wt.Interval = 1000;
        wt.Tick += delegate
        {
            ticks++;
            bool done = p2 == null || p2.HasExited || ticks > 180;
            if (!done) { return; }
            wt.Stop();
            wt.Dispose();
            string line = LastFixLine();
            Balloon(title, line == "" ? "已执行完成" : line);
        };
        wt.Start();
    }

    static string LastFixLine()
    {
        try
        {
            string f = Path.Combine(FDir.Root, "logs", "fix.log");
            if (!File.Exists(f)) { return ""; }
            string[] all = File.ReadAllLines(f);
            for (int i = all.Length - 1; i >= 0; i--)
            {
                string s = (all[i] == null ? "" : all[i].Trim());
                if (s.Length < 10) { continue; }
                int sp = s.IndexOf(' ');
                if (sp > 0 && sp < 25) { s = s.Substring(sp + 1); }
                return s;
            }
        }
        catch (Exception) { }
        return "";
    }

    string NodeText(string nm)
    {
        foreach (NodeInfo n in data.Nodes)
        {
            if (n.Name != nm) { continue; }
            if (n.HasDelay && n.HasMbps) { return nm + "   " + n.Delay + "ms · " + n.Mbps.ToString("0.0") + "M"; }
            if (n.HasDelay) { return nm + "   " + n.Delay + "ms"; }
            break;
        }
        return nm;
    }

    void RestartPanel()
    {
        Balloon("正在重启后台", "大约 5 秒后自动恢复，代理不会中断");
        ThreadPool.QueueUserWorkItem(delegate
        {
            KillServer();
            // 等 10830 端口真正释放，否则新起的 server.js 会 EADDRINUSE 退出并被 VBS 退避 30 秒
            for (int i = 0; i < 15; i++)
            {
                Thread.Sleep(400);
                try { if (!PortInUse(10830)) break; } catch (Exception) { }
            }
            StartPanel();
            // 只重启面板，不动内核（内核由 StartMihomo.vbs 守护）；
            // 但要确认内核还在，不在则补拉起，否则"代理不会中断"是假的
            try { if (!CoreStillUp(FDir.Root)) StartCore(); } catch (Exception) { }
        });
    }

    static void KillServer()
    {
        // 只终止本程序的面板进程；内核由 StartMihomo.vbs 守护，不在这里杀
        try
        {
            string pf = Path.Combine(FDir.Panel, "server.pid");
            string txt = "";
            try { txt = File.ReadAllText(pf).Trim(); } catch (Exception) { }
            int pid;
            if (int.TryParse(txt, out pid) && pid > 0)
            {
                try
                {
                    Process p = Process.GetProcessById(pid);
                    // 必须同时满足：进程名是 node、命令行含本目录的 server.js，避免 PID 复用误杀
                    if (string.Equals(p.ProcessName, "node", StringComparison.OrdinalIgnoreCase))
                    {
                        string cl = "";
                        try { cl = new ManagementObjectSearcher("select CommandLine from Win32_Process where ProcessId=" + pid).Get().OfType<ManagementBaseObject>().Select(o => Convert.ToString(o["CommandLine"])).FirstOrDefault() ?? ""; } catch (Exception) { }
                        string srv = Path.Combine(FDir.Panel, "server.js");
                        if (cl.IndexOf(srv, StringComparison.OrdinalIgnoreCase) >= 0) p.Kill();
                    }
                }
                catch (Exception) { }
                try { File.Delete(pf); } catch (Exception) { }
            }
        }
        catch (Exception) { }
        // 兜底：命令行仍严格匹配本安装目录下的 server.js
        try
        {
            string srv = Path.Combine(FDir.Panel, "server.js");
            ManagementObjectSearcher q = new ManagementObjectSearcher("select ProcessId,CommandLine from Win32_Process where Name='node.exe'");
            foreach (ManagementBaseObject raw in q.Get())
            {
                string cl = Convert.ToString(raw["CommandLine"]);
                if (cl != null && cl.IndexOf(srv, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    try { Process.GetProcessById(Convert.ToInt32(raw["ProcessId"])).Kill(); } catch (Exception) { }
                }
            }
        }
        catch (Exception) { }
    }

    static bool PortInUse(int port)
    {
        try
        {
            string cmd = "netstat -ano -p TCP";
            string outp = "";
            using (System.Diagnostics.Process pr = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(CMD_EXE, "/c " + cmd) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }))
            {
                outp = pr.StandardOutput.ReadToEnd();
                pr.WaitForExit(5000);
            }
            foreach (string line in outp.Split('\n'))
            {
                if (line.IndexOf(":" + port.ToString(), StringComparison.OrdinalIgnoreCase) < 0) continue;
                string[] ps = line.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (ps.Length >= 4 && ps[3].ToUpperInvariant() == "LISTENING") return true;
            }
            return false;
        }
        catch (Exception) { return false; }
    }

    DateTime lastHeal = DateTime.MinValue;

    void EnsureBackend()
    {
        if ((DateTime.Now - lastHeal).TotalSeconds < 15) { return; }
        lastHeal = DateTime.Now;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                if (!PingPanel()) { StartPanel(); Thread.Sleep(2500); }
                string cfg = Path.Combine(FDir.Root, "config.yaml");
                for (int i = 0; i < 12 && !File.Exists(cfg); i++) { Thread.Sleep(1000); }
                if (!CoreStillUp(FDir.Root)) { StartCore(); }
            }
            catch (Exception) { }
        });
    }

    static bool PingPanel()
    {
        try { Api.Get("/api/status"); return true; }
        catch (Exception) { return false; }
    }

    void StartPanel()
    {
        string node = Path.Combine(FDir.Root, "node.exe");
        if (!File.Exists(node)) { return; }
        // 端口还占着说明面板其实活着（只是刚才那次 Ping 超时）。再起一个会立刻 EADDRINUSE 退出，
        // 却已经把 server.pid 覆盖成这个死进程的 PID，之后 KillServer 的主路径就永久失效了。
        try { if (PortInUse(10830)) { return; } } catch (Exception) { }
        ProcessStartInfo psi = new ProcessStartInfo(node, "\"" + Path.Combine(FDir.Panel, "server.js") + "\"");
        psi.WorkingDirectory = FDir.Panel;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        try
        {
            Process p = Process.Start(psi);
            if (p != null)
            {
                try { if (!p.HasExited) { File.WriteAllText(Path.Combine(FDir.Panel, "server.pid"), p.Id.ToString()); } } catch (Exception) { }
            }
        }
        catch (Exception) { }
    }

    void StartCore()
    {
        string exe = Path.Combine(FDir.Root, "mihomo-windows-amd64.exe");
        if (!File.Exists(exe)) { return; }
        string cfg = Path.Combine(FDir.Root, "config.yaml");
        ProcessStartInfo psi = new ProcessStartInfo(exe, "-d \"" + FDir.Root + "\" -f \"" + cfg + "\"");
        psi.WorkingDirectory = FDir.Root;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        try { Process p = Process.Start(psi); if (p != null) { try { File.WriteAllText(Path.Combine(FDir.Root, "core.pid"), p.Id.ToString()); } catch (Exception) { } } } catch (Exception) { }
    }

    void RunSilent(string cmd)
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            if (cmd.EndsWith(".bat"))
            {
                psi.FileName = CMD_EXE;
                psi.Arguments = "/c \"" + cmd + "\"";
            }
            else
            {
                psi.FileName = PS_EXE;
                psi.Arguments = cmd.Substring(cmd.IndexOf("powershell.exe") + 15).Trim();
            }
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            Process.Start(psi);
        }
        catch (Exception ex) { Balloon("执行失败", ex.Message); }
    }

    void OpenUrl(string url)
    {
        try { Process.Start(url); } catch (Exception ex) { Balloon("打开失败", ex.Message); }
    }

    public void ReAddIcon()
    {
        try
        {
            ni.Visible = false;
            ni.Icon = Ico.Tray;
            ni.Text = "游隼 Falcon";
            ni.Visible = true;
        }
        catch (Exception) { }
    }

    static readonly Color Paper = Color.FromArgb(255, 252, 252, 253);
    static readonly Color MenuText = Color.FromArgb(255, 24, 24, 28);
    static readonly Color MenuWarn = Color.FromArgb(255, 154, 92, 0);
    static readonly Color MenuErr = Color.FromArgb(255, 190, 45, 40);

    // 完全退出：关系统代理 -> 记标记（阻止自检把程序拉回来）-> 停守护脚本/内核/面板 -> 退出
    void QuitAll()
    {
        DialogResult dr = MessageBox.Show("完全退出会关闭系统代理，并停止内核和后台服务。\r\n以后要重新启动，双击桌面「游隼 Falcon」图标。\r\n\r\n确定完全退出吗？", "游隼 Falcon · 完全退出", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (dr != DialogResult.OK) { return; }
        bool proxyOff = false, coreDown = false;
        try
        {
            // 面板要是已经挂了，/api/proxy 会失败；失败还继续往下走的话，
            // 系统代理会一直指着已经死掉的内核 —— 用户直接断网，而且完全不知道原因。
            // 所以必须确认代理真的关掉了，不行就直接调 set_proxy.ps1。
            // 光「没抛异常」不够：接口可能返回 200 但正文是 {"ok":false}，那样系统代理其实还开着。
            try { string pr = Api.Post("/api/proxy", "{\"on\":false}", 15000); proxyOff = pr.IndexOf("\"ok\":true") >= 0; } catch (Exception) { }
            if (!proxyOff)
            {
                try
                {
                    string sp = Path.Combine(FDir.Root, "set_proxy.ps1");
                    if (File.Exists(sp))
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(PS_EXE, "-NoProfile -ExecutionPolicy Bypass -File \"" + sp + "\" -On 0");
                        psi.UseShellExecute = false; psi.CreateNoWindow = true;
                        Process p = Process.Start(psi);
                        // 必须看退出码：set_proxy.ps1 失败时会输出 ERROR 并 exit 1。
                        // 无条件置 true 会让下面弹「已退出」，而注册表里代理还指着已经死掉的内核 —— 用户直接断网。
                        if (p != null) { bool done = p.WaitForExit(15000); proxyOff = done && p.ExitCode == 0; }
                    }
                }
                catch (Exception) { }
            }
            try { File.WriteAllText(Path.Combine(FDir.Root, "fully-quit.flag"), DateTime.Now.ToString("s") + "\r\n"); } catch (Exception) { }
            KillByDir("wscript.exe", FDir.Root);
            KillByDir("cscript.exe", FDir.Root);
            KillByDir("mihomo-windows-amd64.exe", FDir.Root);
            // 开着 TUN 时内核是提权进程，上面的 Kill 会被拒绝。这里补一次提权停核（会弹 UAC）。
            if (CoreStillUp(FDir.Root))
            {
                try
                {
                    string rs = Path.Combine(FDir.Root, "_restart_core.ps1");
                    if (File.Exists(rs))
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(PS_EXE, "-NoProfile -ExecutionPolicy Bypass -File \"" + rs + "\" -KillOnly");
                        psi.UseShellExecute = false; psi.CreateNoWindow = true;
                        Process p = Process.Start(psi);
                        if (p != null) { p.WaitForExit(120000); }
                    }
                }
                catch (Exception) { }
            }
            coreDown = !CoreStillUp(FDir.Root);
            KillServer();
        }
        catch (Exception) { }
        try { ni.Visible = false; } catch (Exception) { }
        string msg = "双击桌面「游隼 Falcon」图标可以重新启动。";
        if (!proxyOff) { msg = "注意：系统代理没能关闭！\r\n请到「Internet 选项 → 连接 → 局域网设置」里取消代理，否则上不了网。\r\n\r\n" + msg; }
        else if (!coreDown) { msg = "注意：内核没能停掉（开着 TUN 时需要管理员权限，可能被拒绝了）。\r\n\r\n" + msg; }
        try { MessageBox.Show("已退出。\r\n" + msg, "游隼 Falcon", MessageBoxButtons.OK, proxyOff && coreDown ? MessageBoxIcon.Information : MessageBoxIcon.Warning); } catch (Exception) { }
        Quit();
    }

    static bool CoreStillUp(string dir)
    {
        try
        {
            ManagementObjectSearcher q = new ManagementObjectSearcher("select CommandLine,ExecutablePath from Win32_Process where Name='mihomo-windows-amd64.exe'");
            foreach (ManagementBaseObject raw in q.Get())
            {
                string cl = Convert.ToString(raw["CommandLine"]) ?? "";
                string ep = Convert.ToString(raw["ExecutablePath"]) ?? "";
                if (cl.IndexOf(dir, StringComparison.OrdinalIgnoreCase) >= 0 || ep.IndexOf(dir, StringComparison.OrdinalIgnoreCase) >= 0) { return true; }
            }
        }
        catch (Exception) { }
        return false;
    }

    // 只杀命令行/可执行路径落在本安装目录里的进程，避免误杀别的同名程序
    static void KillByDir(string name, string dir)
    {
        try
        {
            ManagementObjectSearcher q = new ManagementObjectSearcher("select ProcessId,CommandLine,ExecutablePath from Win32_Process where Name='" + name + "'");
            foreach (ManagementBaseObject raw in q.Get())
            {
                string cl = Convert.ToString(raw["CommandLine"]) ?? "";
                string ep = Convert.ToString(raw["ExecutablePath"]) ?? "";
                if (cl.IndexOf(dir, StringComparison.OrdinalIgnoreCase) >= 0 || ep.IndexOf(dir, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    try { Process.GetProcessById(Convert.ToInt32(raw["ProcessId"])).Kill(); } catch (Exception) { }
                }
            }
        }
        catch (Exception) { }
    }

    void Quit()
    {
        try { timer.Stop(); ni.Visible = false; ni.Dispose(); } catch (Exception) { }
        try { form.Hide(); form.Dispose(); } catch (Exception) { }
        ExitThread();
    }
}

static class Program
{
    static Mutex mutex;

    [STAThread]
    static void Main()
    {
        bool created = false;
        try { mutex = new Mutex(true, "Local\\FalconApp", out created); }
        catch (Exception) { created = true; }
        if (!created)
        {
            MessageBox.Show("游隼 Falcon已经在运行了，看右下角托盘里的绿色隼形图标。", "游隼 Falcon", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        GC.KeepAlive(mutex);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
        {
            try { File.AppendAllText(Path.Combine(FDir.Panel, "desk.log"), DateTime.Now.ToString("s") + " UI " + e.Exception + "\r\n"); } catch (Exception) { }
        };
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
        {
            try { File.AppendAllText(Path.Combine(FDir.Panel, "desk.log"), DateTime.Now.ToString("s") + " FATAL " + e.ExceptionObject + "\r\n"); } catch (Exception) { }
        };
        Api.Init();
        Ico.Init();
        MainForm f = new MainForm();
        TrayCtx tray = new TrayCtx(f);
        string[] argv = Environment.GetCommandLineArgs();
        bool show = false;
        for (int i = 1; i < argv.Length; i++)
        {
            if (argv[i] == "--show") { show = true; }
            if (argv[i] == "--page" && i + 1 < argv.Length) { f.StartPage = argv[i + 1]; show = true; }
        }
        if (show) { f.Show(); }
        for (int i = 1; i < argv.Length; i++)
        {
            if (argv[i] == "--menu")
            {
                System.Windows.Forms.Timer mt = new System.Windows.Forms.Timer();
                mt.Interval = 900;
                mt.Tick += delegate { mt.Stop(); tray.DebugShowMenu(); };
                mt.Start();
            }
        }
        Application.Run(tray);
    }
}