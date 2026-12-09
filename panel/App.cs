using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

static class P
{
    public static Color Bg = ColorTranslator.FromHtml("#0b0f14");
    public static Color Card = ColorTranslator.FromHtml("#1a2230");
    public static Color Card2 = ColorTranslator.FromHtml("#202a39");
    public static Color Text = ColorTranslator.FromHtml("#e9edf3");
    public static Color Sub = ColorTranslator.FromHtml("#93a0b4");
    public static Color Accent = ColorTranslator.FromHtml("#2f6fe4");
    public static Color Ok = ColorTranslator.FromHtml("#2ecc71");
    public static Color Warn = ColorTranslator.FromHtml("#e8a33d");
    public static Color Err = ColorTranslator.FromHtml("#ef5350");
    // 关闭/未启用态统一用灰色，不再拿绿色表示"尚未生效"
    public static Color Off = ColorTranslator.FromHtml("#6b7685");
    // 危险操作按钮底色（白字对比度 6.6:1，优于直接用 Err 的 3.5:1）
    public static Color Danger = ColorTranslator.FromHtml("#b3261e");
    public static Color Line = ColorTranslator.FromHtml("#333f52");
    public static Color Input = ColorTranslator.FromHtml("#10161f");
    public static Color RowA = ColorTranslator.FromHtml("#1a2230");
    public static Color RowB = ColorTranslator.FromHtml("#1d2634");
    public static Color RowSel = ColorTranslator.FromHtml("#2b4670");
    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Max(0, Math.Min(1, t));
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
    // 字号收敛为 5 档，层级一眼可辨
    public const float Tiny = 9f;
    public const float Body = 10.5f;
    public const float Section = 12f;
    public const float Title = 15f;
    public const float Display = 18f;
    static Dictionary<float, Font> fc = new Dictionary<float, Font>();
    static Dictionary<float, Font> fcb = new Dictionary<float, Font>();
    public static Font F(float sz)
    {
        Font f;
        if (!fc.TryGetValue(sz, out f)) { f = new Font("Microsoft YaHei UI", sz, FontStyle.Regular); fc[sz] = f; }
        return f;
    }
    public static Font FB(float sz)
    {
        Font f;
        if (!fcb.TryGetValue(sz, out f)) { f = new Font("Microsoft YaHei UI", sz, FontStyle.Bold); fcb[sz] = f; }
        return f;
    }
}

static class FDir
{
    public static readonly string Root;
    public static readonly string Panel;
    static FDir()
    {
        string b = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        if (Directory.Exists(Path.Combine(b, "panel"))) { Root = b; }
        else { Root = Path.GetDirectoryName(b); }
        Panel = Path.Combine(Root, "panel");
    }
    public static string R(string name) { return Path.Combine(Root, name); }
}

static class Api
{
    public const string Base = "http://127.0.0.1:10830";
    static string token = "";
    static DateTime tokenAt = DateTime.MinValue;
    public static void Init() { RefreshToken(); }
    // 首次启动时面板进程才生成 token.txt，故每次发送前按需重读（带 2 秒缓存）
    static void RefreshToken()
    {
        if ((DateTime.Now - tokenAt).TotalSeconds < 2 && token != "") return;
        try { string t = File.ReadAllText(Path.Combine(FDir.Panel, "token.txt")).Trim(); if (t != "") { token = t; tokenAt = DateTime.Now; } }
        catch (Exception) { }
    }
    public static string Get(string path) { return Send("GET", path, null, 20000); }
    public static string Post(string path, string body, int ms) { return Send("POST", path, body == null ? "{}" : body, ms); }

    static string Send(string method, string path, string body, int timeout)
    {
        RefreshToken();
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(Base + path);
        req.Proxy = null;
        req.Method = method;
        req.Timeout = timeout;
        req.ReadWriteTimeout = timeout;
        req.KeepAlive = false;
        req.Headers["X-Panel"] = token;
        try
        {
            if (body != null)
            {
                byte[] buf = Encoding.UTF8.GetBytes(body);
                req.ContentType = "application/json";
                req.ContentLength = buf.Length;
                using (Stream s = req.GetRequestStream()) { s.Write(buf, 0, buf.Length); }
            }
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            { return sr.ReadToEnd(); }
        }
        catch (WebException we)
        {
            if (we.Response != null)
            {
                string errBody = "";
                try
                {
                    using (StreamReader sr = new StreamReader(we.Response.GetResponseStream(), Encoding.UTF8))
                    { errBody = sr.ReadToEnd(); }
                }
                catch (Exception) { }
                int code = 0;
                try { code = (int)((HttpWebResponse)we.Response).StatusCode; } catch (Exception) { }
                // 4xx/5xx 抛异常，避免把错误当成功结果继续解析
                if (code >= 400)
                {
                    string msg = errBody;
                    try
                    {
                        Dictionary<string, object> d = J.Obj(errBody);
                        string e = J.S(d, "error");
                        if (e != "") { msg = e; }
                    }
                    catch (Exception) { }
                    if (msg.Length > 160) { msg = msg.Substring(0, 160); }
                    throw new Exception(msg == "" ? ("请求失败（HTTP " + code + "）") : msg);
                }
                return errBody;
            }
            throw new Exception("后台面板没响应。右键托盘图标选「重启后台」；还不行就双击桌面的「修复代理」");
        }
    }
}

static class J
{
    static JavaScriptSerializer ser = new JavaScriptSerializer();
    public static Dictionary<string, object> Obj(string s)
    {
        object o = ser.DeserializeObject(s);
        return o as Dictionary<string, object>;
    }
    public static string S(Dictionary<string, object> d, string k)
    {
        object v; if (d != null && d.TryGetValue(k, out v) && v != null) { return Convert.ToString(v); }
        return "";
    }
    public static bool B(Dictionary<string, object> d, string k)
    {
        object v;
        if (d != null && d.TryGetValue(k, out v) && v != null)
        { if (v is bool) { return (bool)v; } return Convert.ToString(v) == "true"; }
        return false;
    }
    public static int I(Dictionary<string, object> d, string k, int def)
    {
        object v;
        if (d != null && d.TryGetValue(k, out v) && v != null) { try { return Convert.ToInt32(v); } catch (Exception) { return def; } }
        return def;
    }
    public static Dictionary<string, object> O(Dictionary<string, object> d, string k)
    {
        object v;
        if (d != null && d.TryGetValue(k, out v) && v != null) { return v as Dictionary<string, object>; }
        return null;
    }
    public static double D(Dictionary<string, object> d, string k, double def)
    {
        object v;
        if (d != null && d.TryGetValue(k, out v) && v != null) { try { return Convert.ToDouble(v); } catch (Exception) { return def; } }
        return def;
    }
    public static string Q(string s) { return ser.Serialize(s == null ? "" : s); }
    public static List<object> L(Dictionary<string, object> d, string k)
    {
        object v;
        if (d != null && d.TryGetValue(k, out v) && v != null)
        {
            List<object> l = v as List<object>;
            if (l != null) { return l; }
            object[] arr = v as object[];
            if (arr != null) { return new List<object>(arr); }
            ArrayList a = v as ArrayList;
            if (a != null) { return new List<object>(a.ToArray()); }
        }
        return new List<object>();
    }
}

class NodeInfo
{
    public string Name = "";
    public string Label = "";
    public string Entry = "";
    public bool Sel;
    public bool HasDelay;
    public int Delay;
    public bool HasMbps;
    public double Mbps;
    public long DelayTs;
    public long MbpsTs;
    public bool Manual;
    public bool HasLink;
    public string Type = "";

    public double Geo()
    {
        string s = (Label ?? "").ToLowerInvariant();
        if (s.Contains("日本") || s.Contains("东京") || s.Contains("大阪") || s.Contains("香港")) { return 1.0; }
        if (CodeHit(s, "hk") || CodeHit(s, "jp") || CodeHit(s, "tyo")) { return 1.0; }
        if (s.Contains("韩国") || s.Contains("首尔") || s.Contains("台湾") || s.Contains("台北")) { return 0.9; }
        if (CodeHit(s, "kr") || CodeHit(s, "tw")) { return 0.9; }
        if (s.Contains("新加坡")) { return 0.8; }
        if (CodeHit(s, "sg") || CodeHit(s, "sin")) { return 0.8; }
        if (s.Contains("美国") || s.Contains("洛杉矶") || s.Contains("圣何塞") || s.Contains("西雅图")) { return 0.4; }
        if (CodeHit(s, "us") || CodeHit(s, "usa") || CodeHit(s, "lax")) { return 0.4; }
        return 0.6;
    }
    static bool CodeHit(string s, string code)
    {
        int i = s.IndexOf(code);
        while (i >= 0)
        {
            bool a = i == 0 || !AsciiAlnum(s[i - 1]);
            int j = i + code.Length;
            bool b = j >= s.Length || !AsciiAlnum(s[j]);
            if (a && b) { return true; }
            i = s.IndexOf(code, i + 1);
        }
        return false;
    }
    static bool AsciiAlnum(char c) { return (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'); }
    public double Score()
    {
        if (!HasMbps) { return 0; }
        double m = Math.Min(Mbps, 800.0) / 800.0;
        double d = 1.0 - Math.Min(HasDelay ? Delay : 900, 900) / 900.0;
        return 0.45 * m + 0.35 * d + 0.20 * Geo();
    }
}

class Ov
{
    public bool ProxyOn;
    public bool Tun;
    public string Mode = "rule";
    public bool Busy;
    public string MainNow = "";
    public string LiveNow = "";
    public List<string> Pool = new List<string>();
    public List<string> LiveAll = new List<string>();
    public List<NodeInfo> Nodes = new List<NodeInfo>();
    public bool FillOn;
    public int FillDone, FillLeft, FillTotal;
    public bool AllowLan;
    public int Port = 10820;
    public List<string> LanIPs = new List<string>();
    public string LanUser = "";
    public string LanPass = "";
    public long SubUsed, SubTotal, SubExpire;
    public long SubLast, SubNext;
    public int SubIntervalH = 24;

    public static Ov Parse(string s)
    {
        Ov o = new Ov();
        Dictionary<string, object> d = J.Obj(s);
        if (d == null) { throw new Exception("面板返回的数据看不懂"); }
        o.ProxyOn = J.B(d, "proxyOn");
        o.Tun = J.B(d, "tun");
        o.Mode = J.S(d, "mode"); if (o.Mode == "") { o.Mode = "rule"; }
        o.Busy = J.B(d, "busy");
        o.MainNow = J.S(d, "mainNow");
        o.LiveNow = J.S(d, "liveNow");
        Dictionary<string, object> fl = J.O(d, "fill");
        if (fl != null)
        {
            o.FillOn = J.B(fl, "on");
            o.FillDone = J.I(fl, "done", 0);
            o.FillLeft = J.I(fl, "left", 0);
            o.FillTotal = J.I(fl, "total", 0);
        }
        o.AllowLan = J.B(d, "allowLan");
        o.SubLast = (long)J.D(d, "subLast", 0);
        o.SubNext = (long)J.D(d, "subNext", 0);
        o.SubIntervalH = J.I(d, "subIntervalH", 24);
        o.Port = J.I(d, "port", 10820);
        foreach (object x in J.L(d, "lanIPs")) { o.LanIPs.Add(Convert.ToString(x)); }
        o.LanUser = J.S(d, "lanUser");
        o.LanPass = J.S(d, "lanPass");
        Dictionary<string, object> si = J.O(d, "subInfo");
        if (si != null)
        {
            o.SubUsed = (long)J.D(si, "upload", 0) + (long)J.D(si, "download", 0);
            o.SubTotal = (long)J.D(si, "total", 0);
            o.SubExpire = (long)J.D(si, "expire", 0);
        }
        foreach (object x in J.L(d, "pool")) { o.Pool.Add(Convert.ToString(x)); }
        foreach (object x in J.L(d, "liveAll")) { o.LiveAll.Add(Convert.ToString(x)); }
        foreach (object x in J.L(d, "nodes"))
        {
            Dictionary<string, object> nd = x as Dictionary<string, object>;
            if (nd == null) { continue; }
            NodeInfo n = new NodeInfo();
            n.Name = J.S(nd, "name");
            n.Label = J.S(nd, "label");
            n.Entry = J.S(nd, "entry");
            n.Sel = J.B(nd, "sel");
            int dl = J.I(nd, "delay", 0);
            if (dl > 0) { n.HasDelay = true; n.Delay = dl; }
            double mb = J.D(nd, "mbps", 0);
            if (mb > 0) { n.HasMbps = true; n.Mbps = mb; }
            n.DelayTs = (long)J.D(nd, "delayTs", 0);
            n.MbpsTs = (long)J.D(nd, "mbpsTs", 0);
            n.Manual = J.B(nd, "manual");
            n.HasLink = J.B(nd, "hasLink");
            n.Type = J.S(nd, "type");
            o.Nodes.Add(n);
        }
        return o;
    }
}

static class Ico
{
    static void Dbg(string m)
    {
        try { System.IO.File.AppendAllText(Path.Combine(FDir.Panel, "desk.log"), DateTime.Now.ToString("HH:mm:ss") + " " + m + "\r\n"); } catch { }
    }
    public static Icon Good;
    public static Icon Tray;
    public static Icon Bad;
    public static Icon Off;
    public static Icon Warn;
    public static void Init()
    {
        // 有卡通隼图标就优先用它（falcon.ico 随程序一起发布），画不出来再退回手绘剪影
        try
        {
            string f = Path.Combine(FDir.Panel, "falcon.ico");
            if (File.Exists(f))
            {
                Good = new Icon(f, 32, 32);
                Tray = new Icon(f, 16, 16);
                
            }
            else Dbg("ico missing " + f);
        }
        catch (Exception ex) { Dbg("ico fail " + ex.GetType().Name + " " + ex.Message); }
        if (Good == null) { Good = Make(ColorTranslator.FromHtml("#2ecc71")); }
        if (Tray == null) { Tray = Make(ColorTranslator.FromHtml("#2ecc71")); }
        // 状态图标：卡通隼 + 右下角状态点；拿不到卡通图时退回手绘剪影
        Bad = Dot(ColorTranslator.FromHtml("#ef5350"));
        Off = Dot(ColorTranslator.FromHtml("#6b7685"));
        Warn = Dot(ColorTranslator.FromHtml("#e8a33d"));
    }
    // 在卡通隼右下角点一枚状态色圆点（离线灰 / 故障红 / 忙橙）
    static Icon Dot(Color c)
    {
        try
        {
            string f = Path.Combine(FDir.Panel, "falcon.ico");
            if (!File.Exists(f)) { return Make(c); }
            Bitmap src;
            using (Icon baseIco = new Icon(f, 32, 32)) { src = baseIco.ToBitmap(); }
            using (Bitmap b = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    g.DrawImage(src, 0, 0, 32, 32);
                    using (SolidBrush br = new SolidBrush(c))
                    {
                        g.FillEllipse(br, 19, 19, 13, 13);
                    }
                    using (Pen p = new Pen(Color.FromArgb(240, 255, 255, 255), 2f))
                    {
                        g.DrawEllipse(p, 19, 19, 13, 13);
                    }
                }
                src.Dispose();
                IntPtr h = b.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(h))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally { DestroyIcon(h); }
            }
        }
        catch (Exception) { return Make(c); }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);
    // 画一枚"隼"形剪影：上掠的双翼 + 收拢的尾。原来画的是圆+白块，
    // 16×16 缩到托盘后糊成一团白，认不出是什么图标。
    static Icon Make(Color c)
    {
        Bitmap bmp = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (SolidBrush b = new SolidBrush(c))
            {
                // 左翼
                g.FillPolygon(b, new Point[] { new Point(15, 14), new Point(2, 6), new Point(4, 13), new Point(14, 17) });
                // 右翼
                g.FillPolygon(b, new Point[] { new Point(17, 14), new Point(30, 6), new Point(28, 13), new Point(18, 17) });
                // 身体 + 尾
                g.FillPolygon(b, new Point[] { new Point(14, 13), new Point(18, 13), new Point(17, 27), new Point(15, 27) });
            }
            using (SolidBrush w = new SolidBrush(Color.White))
            {
                // 头部一点白，眼睛位置留白让形状更有辨识度
                g.FillEllipse(w, 13, 8, 6, 5);
            }
        }
        IntPtr h = bmp.GetHicon();
        try { using (Icon tmp = Icon.FromHandle(h)) { return (Icon)tmp.Clone(); } }
        finally { DestroyIcon(h); bmp.Dispose(); }
    }
}

// 深色界面下的勾选框：系统 Flat 样式在深底上会画成一块白方块，白色勾子落在白底上完全看不见，
// 用户会以为「点不动、打不了勾」。这里整个自己画：未勾＝深色底＋细描边，已勾＝主色实底＋白色勾。
class FlatCheckBox : CheckBox
{
    public FlatCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.Transparent;
        ForeColor = P.Text;
        Cursor = Cursors.Hand;
        Height = 26;
        // 自绘控件：状态一变必须自己重画，否则勾会停在旧样子
        CheckedChanged += delegate { Invalidate(); };
        EnabledChanged += delegate { Invalidate(); };
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        Invalidate();
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Color bg = Parent != null ? Parent.BackColor : P.Card;
        using (SolidBrush b = new SolidBrush(bg)) { g.FillRectangle(b, ClientRectangle); }
        int bs = 16;
        int by = (ClientSize.Height - bs) / 2;
        Rectangle box = new Rectangle(1, by, bs, bs);
        using (SolidBrush b = new SolidBrush(Checked ? P.Accent : P.Card2)) { g.FillRectangle(b, box); }
        using (Pen p = new Pen(Checked ? P.Accent : P.Mix(P.Line, Color.White, 0.4))) { g.DrawRectangle(p, box.X, box.Y, bs - 1, bs - 1); }
        if (Checked)
        {
            using (Pen p = new Pen(Color.White, 2f))
            {
                p.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                p.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                g.DrawLines(p, new Point[] { new Point(box.X + 4, box.Y + 8), new Point(box.X + 7, box.Y + 11), new Point(box.X + 12, box.Y + 5) });
            }
        }
        Rectangle tr = new Rectangle(box.Right + 8, 0, Math.Max(0, ClientSize.Width - box.Right - 8), ClientSize.Height);
        TextRenderer.DrawText(g, Text, Font, tr, ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues)
        {
            int tw = Math.Min(tr.Width, TextRenderer.MeasureText(Text, Font).Width);
            ControlPaint.DrawFocusRectangle(g, new Rectangle(tr.X - 1, 4, tw + 2, ClientSize.Height - 8), ForeColor, bg);
        }
    }
}

static class U
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    public static void DarkTitle(IntPtr h)
    {
        // Win11 用 20，Win10 老版本用 19；两个都试一次，不支持的会自己忽略
        try { int v = 1; DwmSetWindowAttribute(h, 20, ref v, 4); } catch (Exception) { }
        try { int v2 = 1; DwmSetWindowAttribute(h, 19, ref v2, 4); } catch (Exception) { }
    }
    public static Button Btn(string text, int w, int h, Color bg, Color fg)
    {
        Button b = new Button();
        b.Text = text; b.Width = w; b.Height = h;
        b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0;
        b.BackColor = bg; b.ForeColor = fg; b.Font = P.F(P.Body);
        b.Cursor = Cursors.Hand; b.TabStop = false;
        // 深色主题下系统默认的悬停/按下是浅灰，会突然闪一块白；显式给同色系的两种状态
        b.FlatAppearance.MouseOverBackColor = P.Mix(bg, Color.White, 0.10);
        b.FlatAppearance.MouseDownBackColor = P.Mix(bg, Color.Black, 0.14);
        return b;
    }
    public static Label Lbl(string text, float sz, Color c, int x, int y, int w, bool bold)
    {
        Label l = new Label();
        l.Text = text; l.AutoSize = false; l.Left = x; l.Top = y; l.Width = w;
        // 高度按字号算，否则 13f/14f/16f 的文字在 24px 固定高度里会被裁
        l.Height = Math.Max(24, (int)(sz * 1.34f) + 2);
        l.ForeColor = c; l.Font = bold ? P.FB(sz) : P.F(sz);
        l.BackColor = Color.Transparent; l.TextAlign = ContentAlignment.MiddleLeft;
        // WinForms 的 Label 没有 WordWrap（那是 ASP.NET 的），长文案要自己折行，
        // 否则单行渲染、超宽直接被裁掉
        if (text != null && text.IndexOf('\n') < 0 && text.Length > 0)
        {
            int per = Math.Max(6, (int)(w / Math.Max(6f, sz * 0.95f)));   // 估算每行可放的中文字符数
            if (text.Length > per)
            {
                string wrapped = "";
                for (int i = 0; i < text.Length; i += per)
                {
                    if (i > 0) wrapped += "\r\n";
                    wrapped += text.Substring(i, Math.Min(per, text.Length - i));
                }
                l.Text = wrapped;
                l.TextAlign = ContentAlignment.TopLeft;
                int lines = 1 + (wrapped.Length - 1) / per;
                l.Height = Math.Max(l.Height, (int)(sz * 1.42f) * lines + 4);
            }
        }
        else if (text != null && text.IndexOf('\n') >= 0)
        {
            l.TextAlign = ContentAlignment.TopLeft;
            int lines = 1 + text.Split(new char[] { '\n' }, StringSplitOptions.None).Length - 1;
            l.Height = Math.Max(l.Height, (int)(sz * 1.42f) * lines + 4);
        }
        return l;
    }
    // 卡片式边框（次要按钮加 1px 描边，悬停时能看出可点）
    public static void Outline(Button b)
    {
        b.FlatAppearance.BorderSize = 1;
        b.FlatAppearance.BorderColor = P.Line;
        b.FlatAppearance.MouseOverBackColor = P.Mix(b.BackColor, Color.White, 0.14);
    }
    // 深色底下的勾选框/单选框：系统默认是浅灰框，会在深色卡片上非常突兀。
    // 这里显式套 DarkMode_Explorer 主题，让开关控件与整体深色风格一致。
    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hWnd, string subApp, string subId);
    public static void DarkToggle(CheckBox cb)
    {
        cb.FlatStyle = FlatStyle.Flat;
        cb.FlatAppearance.BorderSize = 0;
        cb.BackColor = Color.Transparent;
        cb.ForeColor = P.Text;
        cb.HandleCreated += delegate { try { SetWindowTheme(cb.Handle, "DarkMode_Explorer", null); } catch (Exception) { } };
    }
    public static void DarkToggle(RadioButton rb)
    {
        rb.FlatStyle = FlatStyle.Flat;
        rb.FlatAppearance.BorderSize = 0;
        rb.BackColor = Color.Transparent;
        rb.ForeColor = P.Text;
        rb.HandleCreated += delegate { try { SetWindowTheme(rb.Handle, "DarkMode_Explorer", null); } catch (Exception) { } };
    }
    // 输入框外框：系统 FixedSingle 在深色底上是一条浅灰线，突兀；这里用 1px 面板描边
    public static Panel Box(Control inner, Color line, Color bg, int left, int top, int w, int h)
    {
        Panel p = new Panel();
        p.Left = left; p.Top = top; p.Width = w; p.Height = h; p.BackColor = line;
        inner.BackColor = bg;
        p.Controls.Add(inner);
        EventHandler lay = delegate
        {
            inner.Width = Math.Max(10, p.Width - 2);
            inner.Height = Math.Max(10, p.Height - 2);
            inner.Left = 1;
            inner.Top = 1 + Math.Max(0, (p.Height - 2 - inner.Height) / 2);
        };
        p.Resize += lay;
        lay(null, EventArgs.Empty);
        return p;
    }
    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    public static void Drag(Form f)
    {
        ReleaseCapture();
        SendMessage(f.Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
    }
    // 深色界面里系统 MessageBox 是白底、标题栏也是浅色；这里自绘一个无边框小弹窗
    static Form Dlg(string msg, bool ask, out Label body, out Button yes, out Button no)
    {
        Form f = new Form();
        f.Text = "游隼 Falcon";
        f.FormBorderStyle = FormBorderStyle.None;
        f.StartPosition = FormStartPosition.CenterParent;
        f.ShowInTaskbar = false;
        f.BackColor = P.Line;
        f.ForeColor = P.Text;
        f.Font = P.F(P.Body);
        f.KeyPreview = true;
        Panel inner = new Panel();
        inner.BackColor = P.Card;
        f.Controls.Add(inner);

        Panel bar = new Panel();
        bar.BackColor = P.Card2; bar.Left = 0; bar.Top = 0; bar.Height = 34;
        bar.Cursor = Cursors.SizeAll;
        inner.Controls.Add(bar);
        Label cap = Lbl("游隼 Falcon", P.Body, P.Sub, 14, 0, 200, true);
        cap.Height = 34; cap.TextAlign = ContentAlignment.MiddleLeft; cap.BackColor = Color.Transparent;
        cap.Cursor = Cursors.SizeAll;
        bar.Controls.Add(cap);
        Button x = Btn("\u2715", 34, 34, P.Card2, P.Sub);
        x.Font = P.F(10f);
        x.FlatAppearance.MouseOverBackColor = ColorTranslator.FromHtml("#b3261e");
        x.FlatAppearance.MouseDownBackColor = ColorTranslator.FromHtml("#b3261e");
        x.MouseEnter += delegate { x.ForeColor = Color.White; };
        x.MouseLeave += delegate { x.ForeColor = P.Sub; };
        x.Click += delegate { f.DialogResult = DialogResult.Cancel; f.Close(); };
        bar.Controls.Add(x);

        body = new Label();
        body.Text = msg; body.AutoSize = false;
        body.Left = 20; body.Top = 34 + 16; body.Width = 400;
        body.ForeColor = P.Text; body.BackColor = Color.Transparent;
        inner.Controls.Add(body);
        using (Graphics g = f.CreateGraphics())
        {
            SizeF sz = g.MeasureString(msg, body.Font, 396);
            body.Height = Math.Max(34, (int)Math.Ceiling(sz.Height) + 6);
        }
        int h = body.Top + body.Height + 16 + 32 + 14;
        f.ClientSize = new Size(442, h + 2);
        inner.SetBounds(1, 1, 440, h);
        bar.Width = 440; x.Left = 440 - 34;

        yes = Btn(ask ? "确定" : "知道了", 92, 32, P.Accent, Color.White);
        yes.Left = 440 - 20 - 92; yes.Top = h - 14 - 32;
        yes.DialogResult = DialogResult.OK;
        inner.Controls.Add(yes);
        f.AcceptButton = yes;
        no = null;
        if (ask)
        {
            no = Btn("取消", 92, 32, P.Card2, P.Text);
            no.Left = yes.Left - 10 - 92; no.Top = yes.Top;
            no.DialogResult = DialogResult.Cancel;
            inner.Controls.Add(no);
            f.CancelButton = no;
        }
        MouseEventHandler drag = delegate(object s, MouseEventArgs me)
        {
            ReleaseCapture();
            SendMessage(f.Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
        };
        bar.MouseDown += drag; cap.MouseDown += drag;
        f.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { f.DialogResult = DialogResult.Cancel; f.Close(); }
        };
        return f;
    }
    public static void Info(string msg, bool warn)
    {
        Label body; Button yes, no;
        Form f = Dlg(msg, false, out body, out yes, out no);
        if (warn) { yes.BackColor = P.Warn; yes.ForeColor = Color.Black; }
        f.ShowDialog(Form.ActiveForm);
        f.Dispose();
    }
    public static bool Confirm(string msg)
    {
        Label body; Button yes, no;
        Form f = Dlg(msg, true, out body, out yes, out no);
        DialogResult r = f.ShowDialog(Form.ActiveForm);
        f.Dispose();
        return r == DialogResult.OK;
    }
    public static Panel Card(int x, int y, int w, int h)
    {
        Panel p = new Panel();
        p.Left = x; p.Top = y; p.Width = w; p.Height = h; p.BackColor = P.Card;
        p.Paint += (s, e) => { using (Pen pen = new Pen(P.Line)) { e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); } };
        return p;
    }
}

class MainForm : Form
{
    public Ov Data = new Ov();
    public TrayCtx Tray;
    public static void Dbg(string m) { try { System.IO.File.AppendAllText(Path.Combine(FDir.Panel, "desk.log"), DateTime.Now.ToString("HH:mm:ss") + " " + m + "\r\n"); } catch { } }
    public string StartPage = "ov";

    Button bProxy;
    Button bMode;
    Label lTitle, lSub, lFoot;
    bool healing; bool netBad; int netFail;
    string rateText = "";
    Panel host, pageOv, pageNd, pageSt, pageSr, pageCn, pageRu;
    Button navOv, navNd, navSt, navSr, navCn, navRu;
    ListView lvConn, lvRule;
    Label lConnStat, lRuleStat;
    string curPage = "ov";
    bool detailBusy;
    bool showAllRules;

    Label cvProxy, cvTun, cvMain, cvLive, cvMode, cvPool, cvBest, cvSub, cvConn;
    Label lDelayInfo;

    ListView lv;
    Label lSelCount, lNodeHint, lNodeStat, lNodeEmpty;
    Button bFillSpeed;
    Button bAddNode;
    TextBox tbSearch;
    Panel pbSearch, pbSub, pbSubsUrl, pbRules;

    CheckBox ckProxy;
    CheckBox ckTun;
    CheckBox ckLan;
    Label lLanAddr;
    bool lanEditing;
    RadioButton rbRule, rbGlobal, rbDirect;
    TextBox tbSub;
    Label lSubInfo;
    Label lSubAuto;
    Button bSubUpd;
    Button bSubNow;

    RichTextBox tbSubsUrl, tbRules;
    Label lSubsSt, lRulesSt;
    Button bSubsSave, bRulesSave;

    bool suppress;
    bool rebuilding;
    bool selEdited;
    readonly HashSet<string> checkedSet = new HashSet<string>();
    bool dirty = true;
    System.Windows.Forms.Timer searchDeb;
    bool infoBusy;
    string ipText = "";
    DateTime lastOk = DateTime.MinValue;
    System.Windows.Forms.Timer tick;
    System.Windows.Forms.Timer statusTick;
    int sortCol = -1;
    bool sortDesc = true;
    bool busyUi;
    readonly List<Button> opBtns = new List<Button>();
    string busyLabel = "";
    DateTime appStart = DateTime.Now;
    DateTime busyStart = DateTime.MinValue;
    bool staleShown;
    Panel[] row1 = new Panel[5];
    Panel[] row2 = new Panel[3];
    Panel cSubCard, cConnCard;
    Label lMode;
    Label note1, note2;
    Button btnAuto, btnTest, btnNodes;

    public MainForm()
    {
        Text = "游隼 Falcon";
        // 高 DPI 适配：manifest 声明了 dpiAware，必须让 WinForms 按 DPI 缩放控件，
        // 否则 125%/150% 缩放下固定像素布局会整体错位
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(1040, 700);
        // 最小高度要保证「快速操作」按钮整行可见：再矮就会压到窗口底边
        MinimumSize = new Size(940, 700);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = P.Bg;
        ForeColor = P.Text;
        Font = P.F(9f);
        Icon = Ico.Good;
        DoubleBuffered = true;
        // 深色标题栏要在句柄创建后才设；提前访问 Handle 会触发一次空表单的 AutoScale，
        // 导致后续创建的控件全部按 96DPI 落地、不参与缩放（125%/150% 下整窗错位）
        Shown += delegate { try { U.DarkTitle(Handle); } catch (Exception) { } };

        host = new Panel();
        host.Dock = DockStyle.Fill;
        host.BackColor = P.Bg;
        Controls.Add(host);
        BuildHeader();
        BuildSide();
        BuildOverview();
        BuildNodes();
        BuildSettings();
        BuildSubsRules();
        BuildConnPage();
        BuildRulePage();
        BuildFooter();

        navOv.Click += (s, e) => ShowPage("ov");
        navNd.Click += (s, e) => ShowPage("nd");
        navSt.Click += (s, e) => ShowPage("st");
        navSr.Click += (s, e) => ShowPage("sr");
        navCn.Click += (s, e) => ShowPage("cn");
        navRu.Click += (s, e) => ShowPage("ru");
        ShowPage("ov");

        FormClosing += (s, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
        };
        tick = new System.Windows.Forms.Timer();
        tick.Interval = 3000;
        tick.Tick += delegate { TickInfo(); };
        statusTick = new System.Windows.Forms.Timer();
        statusTick.Interval = 2000;
        statusTick.Tick += delegate { CheckStale(); };
        VisibleChanged += delegate { if (Visible) { tick.Start(); statusTick.Start(); } else { tick.Stop(); statusTick.Stop(); } };
        Shown += delegate { ShowPage(StartPage); tick.Start(); statusTick.Start(); if (Tray != null) { Tray.Refresh(); } };
    }

    void BuildHeader()
    {
        Panel h = new Panel();
        h.Dock = DockStyle.Top; h.Height = 96; h.BackColor = P.Card;
        h.Paint += delegate(object s, PaintEventArgs e) { using (Pen pen = new Pen(P.Line)) { e.Graphics.DrawLine(pen, 0, h.Height - 1, h.Width, h.Height - 1); } };
        Controls.Add(h);

        lTitle = U.Lbl("游隼 Falcon", 16f, P.Text, 22, 12, 280, true);
        h.Controls.Add(lTitle);
        lSub = U.Lbl("本地代理控制台 · 正在读取状态…", 8.5f, P.Sub, 24, 62, 660, false);
        lSub.Cursor = Cursors.Hand;
        lSub.Click += delegate { CopyIp(); };
        h.Controls.Add(lSub);

        bProxy = U.Btn("开启系统代理", 168, 34, P.Card2, P.Text);
        bProxy.Click += delegate { if (netBad) { Heal(); } else { ToggleProxy(); } };
        h.Controls.Add(bProxy);
        opBtns.Add(bProxy);

        lMode = U.Lbl("模式", 9f, P.Sub, 0, 28, 34, false);
        h.Controls.Add(lMode);

        bMode = U.Btn("规则分流", 132, 30, P.Card2, P.Text);
        bMode.Click += delegate { CycleMode(); };
        h.Controls.Add(bMode);
        opBtns.Add(bMode);

        Button bRef = U.Btn("刷新", 62, 32, P.Card2, P.Text);
        bRef.Click += delegate { if (Tray != null) { Tray.Refresh(); } };
        h.Controls.Add(bRef);
        h.Tag = bRef;

        h.Resize += delegate { LayoutHeader(h); };
        LayoutHeader(h);
    }

    void LayoutHeader(Panel h)
    {
        if (bProxy == null || h.Width < 50) { return; }
        int w = h.Width;
        Button bRef = (Button)h.Tag;
        int top = 20;
        bRef.Left = w - 20 - bRef.Width; bRef.Top = top;
        bMode.Left = bRef.Left - 16 - bMode.Width; bMode.Top = top + 2;
        lMode.Left = bMode.Left - lMode.Width - 6; lMode.Top = top + 6;
        bProxy.Left = lMode.Left - 24 - bProxy.Width; bProxy.Top = top + 1;
        lSub.Width = Math.Max(180, bProxy.Left - lSub.Left - 16);
        lSub.AutoEllipsis = true;
    }

    void BuildSide()
    {
        Panel side = new Panel();
        side.Dock = DockStyle.Left; side.Width = 168; side.BackColor = P.Card;
        side.Paint += (s, e) => { using (Pen pen = new Pen(P.Line)) { e.Graphics.DrawLine(pen, side.Width - 1, 0, side.Width - 1, side.Height); } };
        Controls.Add(side);

        navOv = U.Btn("概览", 136, 40, P.Card, P.Text);
        navNd = U.Btn("节点", 136, 40, P.Card, P.Text);
        navCn = U.Btn("连接", 136, 40, P.Card, P.Text);
        navRu = U.Btn("规则命中", 136, 40, P.Card, P.Text);
        navSr = U.Btn("订阅规则", 136, 40, P.Card, P.Text);
        navSt = U.Btn("设置", 136, 40, P.Card, P.Text);
        Button[] navs = new Button[] { navOv, navNd, navCn, navRu, navSr, navSt };
        int y = 14;
        foreach (Button b in navs)
        {
            b.Left = 16; b.Top = y; y += 46;
            b.TextAlign = ContentAlignment.MiddleLeft;
            b.Padding = new Padding(18, 0, 0, 0);
            side.Controls.Add(b);
        }

        Label tip = U.Lbl("代理核心由托盘守护\r\n关掉本窗口不影响上网", 8f, P.Sub, 16, 0, 140, false);
        tip.Height = 44; tip.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        tip.Top = side.Height - 96;
        side.Controls.Add(tip);
        side.Resize += (s, e) => { tip.Top = side.Height - 96; };
    }

    void BuildOverview()
    {
        pageOv = new Panel(); pageOv.Dock = DockStyle.Fill; pageOv.BackColor = P.Bg;
        host.Controls.Add(pageOv);

        Label t = U.Lbl("概览", P.Title, P.Text, 24, 12, 200, true); t.Height = 30;
        pageOv.Controls.Add(t);

        // 状态卡片行：代理 / TUN / 主出口 / 直播出口 / 模式 一眼可见，不必进设置页
        // 注意：这里只能有一行。以前卡片上方还叠着一行 30px 高的「芯片」，与大卡片同在 y≈44，
        // 结果互相盖住、重绘时穿出残字（截图里的「行模式」「TUN 模式」错位就是这么来的）。
        string[] caps = new string[] { "系统代理", "TUN 模式", "主出口", "直播出口", "运行模式" };
        for (int i = 0; i < 5; i++)
        {
            Panel c = U.Card(0, 0, 200, 92);
            pageOv.Controls.Add(c);
            c.Controls.Add(U.Lbl(caps[i], 8.5f, P.Sub, 16, 12, 170, false));
            Label v = U.Lbl("-", 13f, P.Text, 16, 36, 170, true);
            v.Height = 34;
            c.Controls.Add(v);
            row1[i] = c;
            if (i == 0) { cvProxy = v; }
            if (i == 1) { cvTun = v; }
            if (i == 2) { cvMain = v; }
            if (i == 3) { cvLive = v; }
            if (i == 4) { cvMode = v; }
        }

        Label t2 = U.Lbl("运行状况", 11f, P.Text, 20, 156, 200, true);
        pageOv.Controls.Add(t2);

        Panel c2 = U.Card(0, 0, 200, 92); pageOv.Controls.Add(c2);
        c2.Controls.Add(U.Lbl("池内节点", 8.5f, P.Sub, 16, 12, 170, false));
        cvPool = U.Lbl("-", 14f, P.Text, 16, 36, 170, true); cvPool.Height = 36; c2.Controls.Add(cvPool);

        Panel c3 = U.Card(0, 0, 200, 92); pageOv.Controls.Add(c3);
        c3.Controls.Add(U.Lbl("当前最快（延迟）", 8.5f, P.Sub, 16, 12, 170, false));
        cvBest = U.Lbl("-", 12f, P.Text, 16, 36, 170, true); cvBest.Height = 36; c3.Controls.Add(cvBest);

        Panel c4 = U.Card(0, 0, 200, 92); pageOv.Controls.Add(c4);
        c4.Controls.Add(U.Lbl("最近测速", 8.5f, P.Sub, 16, 12, 170, false));
        lDelayInfo = U.Lbl("-", 10f, P.Text, 16, 34, 170, false); lDelayInfo.Height = 46; c4.Controls.Add(lDelayInfo);

        row2[0] = c2; row2[1] = c3; row2[2] = c4;

        Label t2b = U.Lbl("订阅与连接", 11f, P.Text, 20, 294, 200, true);
        pageOv.Controls.Add(t2b);

        cSubCard = U.Card(0, 0, 200, 92); pageOv.Controls.Add(cSubCard);
        cSubCard.Controls.Add(U.Lbl("订阅流量", 8.5f, P.Sub, 16, 12, 400, false));
        cvSub = U.Lbl("正在读取…", 10.5f, P.Text, 16, 34, 400, false); cvSub.Height = 48; cSubCard.Controls.Add(cvSub);

        cConnCard = U.Card(0, 0, 200, 92); pageOv.Controls.Add(cConnCard);
        cConnCard.Controls.Add(U.Lbl("当前连接", 8.5f, P.Sub, 16, 12, 300, false));
        cvConn = U.Lbl("-", 13f, P.Text, 16, 36, 200, true); cvConn.Height = 34; cConnCard.Controls.Add(cvConn);
        // 危险操作要和其它按钮长得不一样，否则用户容易误点
        Button bKill = U.Btn("全部断开", 88, 28, P.Card2, P.Err);
        U.Outline(bKill);
        bKill.Left = 200; bKill.Top = 38;
        bKill.Click += (s, e) => KillConns();
        cConnCard.Controls.Add(bKill);

        Label t3 = U.Lbl("快捷操作", 11f, P.Text, 20, 428, 200, true);
        // Lbl 默认高度至少 24（428..451），会压到 y=446 的按钮顶上：透明 Label 会用父容器底色
        // 把这个区域重画一遍，于是「自动择优」左上角露出 6px 窗口底色。压到 18 正好收在按钮上方
        t3.Height = 18;
        pageOv.Controls.Add(t3);

        btnAuto = U.Btn("自动择优（测延迟 + 测速，约 1-3 分钟）", 340, 42, P.Accent, Color.White);
        btnAuto.Click += delegate { AutoPick(); };
        pageOv.Controls.Add(btnAuto);
        opBtns.Add(btnAuto);

        btnTest = U.Btn("测延迟（当前池）", 160, 42, P.Card2, P.Text);
        btnTest.Click += delegate { TestAll(); };
        pageOv.Controls.Add(btnTest);
        opBtns.Add(btnTest);

        btnNodes = U.Btn("去挑节点", 120, 42, P.Card2, P.Text);
        btnNodes.Click += delegate { ShowPage("nd"); };
        pageOv.Controls.Add(btnNodes);

        note1 = U.Lbl("", P.Tiny, P.Sub, 24, 0, 500, false);
        note1.Text = "说明：自动择优先测所有节点的延迟（同一入口限并发，失败会补测一次），再给最快的十几个测下载速度，按「速度 45% + 延迟 35% + 地区 20%」挑 6 个组池并生效；其余节点会自动排队补测速度，节点表里的「速度」会陆续填满。测速走独立入口，不影响正在看的视频。\r\n国内网站默认直连（.cn 与国内 IP 都走直连规则）。想全部不走代理：模式切到「直连不代理」；想彻底不用代理：点右上角「关闭代理」。";
        pageOv.Controls.Add(note1);

        note2 = U.Lbl("", P.Tiny, P.Sub, 24, 0, 500, false);
        note2.Text = "";
        pageOv.Controls.Add(note2);

        pageOv.Resize += delegate { LayoutOverview(); };
        LayoutOverview();
    }

    void LayoutOverview()
    {
        if (pageOv == null || pageOv.ClientSize.Width < 100) { return; }
        int W = pageOv.ClientSize.Width - 40;
        int gap = 14;
        int cw = (W - gap * 4) / 5;
        // 窗口窄时先收紧间距，再不行才缩卡片；绝不能像以前那样把 cw 夹到 148 硬撑，
        // 那样 5 张卡总宽会超出可视区，最右边一张被窗口裁掉
        if (cw < 150) { gap = 8; cw = (W - gap * 4) / 5; }
        if (cw < 96) { cw = 96; }
        // 卡片值随宽度换字号，避免「S-ddb9c650」被截成「S-ddb9c65」
        Font vf = cw < 160 ? P.FB(11.5f) : P.FB(13f);
        for (int i = 0; i < 5; i++)
        {
            row1[i].Bounds = new Rectangle(20 + i * (cw + gap), 44, cw, 92);
            row1[i].Controls[0].Width = cw - 26;
            row1[i].Controls[1].Width = cw - 26;
            row1[i].Controls[1].Font = vf;
        }
        int w2 = (W - gap * 2) / 3;
        if (w2 < 170) { w2 = 170; }
        for (int i = 0; i < 3; i++)
        {
            row2[i].Bounds = new Rectangle(20 + i * (w2 + gap), 190, w2, 92);
            row2[i].Controls[0].Width = w2 - 32;
            row2[i].Controls[1].Width = w2 - 32;
        }
        int w3 = (W - gap) / 2;
        if (w3 < 240) { w3 = 240; }
        cSubCard.Bounds = new Rectangle(24, 328, w3, 92);
        cSubCard.Controls[0].Width = w3 - 32;   // 卡片标题也要跟着缩放，否则窗口收窄时文字溢出卡片
        cSubCard.Controls[1].Width = w3 - 32;
        cConnCard.Bounds = new Rectangle(24 + w3 + gap, 328, w3, 92);
        cConnCard.Controls[0].Width = w3 - 32;
        cConnCard.Controls[1].Width = Math.Max(80, w3 - 140);
        cConnCard.Controls[2].Left = w3 - 108;
        btnAuto.Bounds = new Rectangle(24, 446, 340, 42);
        btnTest.Bounds = new Rectangle(376, 446, 160, 42);
        btnNodes.Bounds = new Rectangle(548, 446, 120, 42);
        // 两段说明合并到 note1（原来 note2 在 y=560，超出可视高度整段看不到）
        note1.Bounds = new Rectangle(24, 504, W, 76);
        note2.Bounds = new Rectangle(24, 582, W, 20);
        // 内容总高约 610；窗口更矮时靠滚动条看下面的说明，不会被永久挡住
        // 窗口太矮时说明文字会超出可视区：直接隐藏，而不是让用户看到被切掉的一半
        bool tight = pageOv.ClientSize.Height < 560;
        note1.Visible = !tight;
        note2.Visible = !tight;
    }

    void BuildNodes()
    {
        pageNd = new Panel(); pageNd.Dock = DockStyle.Fill; pageNd.BackColor = P.Bg; pageNd.Padding = new Padding(20); pageNd.Visible = false;
        host.Controls.Add(pageNd);

        Label t = U.Lbl("节点", 13f, P.Text, 0, 0, 200, true); t.Height = 30;
        pageNd.Controls.Add(t);

        Button bAuto = U.Btn("自动择优", 96, 34, P.Accent, Color.White);
        bAuto.Left = 0; bAuto.Top = 36;
        bAuto.Click += (s, e) => AutoPick();
        pageNd.Controls.Add(bAuto);
        opBtns.Add(bAuto);

        Button bSpeedSel = U.Btn("测选中速度", 104, 34, P.Card2, P.Text);
        bSpeedSel.Left = 106; bSpeedSel.Top = 36;
        bSpeedSel.Click += (s, e) => SpeedSelected();
        pageNd.Controls.Add(bSpeedSel);
        opBtns.Add(bSpeedSel);

        Button bAll = U.Btn("全选", 62, 34, P.Card2, P.Text);
        bAll.Left = 220; bAll.Top = 36;
        bAll.Click += (s, e) => SetAllChecked(true);
        pageNd.Controls.Add(bAll);

        Button bNone = U.Btn("全不选", 72, 34, P.Card2, P.Text);
        bNone.Left = 288; bNone.Top = 36;
        bNone.Click += (s, e) => SetAllChecked(false);
        pageNd.Controls.Add(bNone);

        Button bApply = U.Btn("应用勾选并生效", 140, 34, P.Accent, Color.White);
        bApply.Left = 368; bApply.Top = 36;
        bApply.Click += (s, e) => ApplySelected();
        pageNd.Controls.Add(bApply);
        opBtns.Add(bApply);

        lSelCount = U.Lbl("勾选 0 个节点", 9f, P.Sub, 246, 84, 200, false);
        lSelCount.TextAlign = ContentAlignment.MiddleLeft;
        pageNd.Controls.Add(lSelCount);

        tbSearch = new TextBox();
        tbSearch.ForeColor = P.Text; tbSearch.BorderStyle = BorderStyle.None;
        tbSearch.TextChanged += delegate
        {
            if (searchDeb == null)
            {
                searchDeb = new System.Windows.Forms.Timer();
                searchDeb.Interval = 180;
                searchDeb.Tick += delegate { searchDeb.Stop(); RebuildNodes(); };
            }
            searchDeb.Stop(); searchDeb.Start();
        };
        tbSearch.BackColor = P.Card2;
        pbSearch = U.Box(tbSearch, P.Line, P.Card2, 0, 80, 230, 26);
        pageNd.Controls.Add(pbSearch);

        Label ph = U.Lbl("搜索节点名 / 地区…", 9f, P.Sub, 8, 85, 200, false);
        ph.BackColor = P.Card2;
        ph.Cursor = Cursors.IBeam;
        ph.Click += delegate { tbSearch.Focus(); };
        pageNd.Controls.Add(ph);
        ph.BringToFront();
        tbSearch.TextChanged += delegate { ph.Visible = tbSearch.Text.Length == 0; };
        tbSearch.GotFocus += delegate { ph.Visible = tbSearch.Text.Length == 0; };
        tbSearch.LostFocus += delegate { ph.Visible = tbSearch.Text.Length == 0; };
        lNodeHint = U.Lbl("绿点＝当前在用 · 绿色＝已选入池 · 双击设为主出口", 8.5f, P.Sub, 452, 84, 260, false);
        pageNd.Controls.Add(lNodeHint);

        bFillSpeed = U.Btn("补测速度", 96, 34, P.Card2, P.Text);
        bFillSpeed.Left = 516; bFillSpeed.Top = 36;
        bFillSpeed.Click += delegate { FillSpeed(); };
        pageNd.Controls.Add(bFillSpeed);
        opBtns.Add(bFillSpeed);

        bAddNode = U.Btn("添加节点", 96, 34, P.Card2, P.Text);
        bAddNode.Left = 624; bAddNode.Top = 36;
        bAddNode.Click += delegate { AddNodeDialog(); };
        pageNd.Controls.Add(bAddNode);
        opBtns.Add(bAddNode);

        lNodeStat = U.Lbl("", 8.5f, P.Sub, 0, 84, 250, false);
        lNodeStat.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        lNodeStat.TextAlign = ContentAlignment.MiddleRight;
        pageNd.Controls.Add(lNodeStat);

        lNodeEmpty = U.Lbl("", 10f, P.Sub, 0, 150, 400, false);
        lNodeEmpty.Height = 60; lNodeEmpty.TextAlign = ContentAlignment.MiddleCenter;
        lNodeEmpty.Visible = false;
        pageNd.Controls.Add(lNodeEmpty);

        lv = new Lvx();
        lv.Left = 0; lv.Top = 108;
        lv.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        lv.View = View.Details;
        lv.FullRowSelect = true;
        lv.CheckBoxes = true;
        lv.HideSelection = false;
        lv.MultiSelect = false;
        lv.BackColor = P.Card;
        lv.ForeColor = P.Text;
        lv.BorderStyle = BorderStyle.None;
        lv.Font = P.F(P.Body);
        lv.Columns.Add("节点", 330);
        lv.Columns.Add("延迟", 90);
        lv.Columns.Add("速度", 110);
        lv.Columns.Add("用途", 96);
        lv.Columns.Add("综合", 74);
        lv.ShowItemToolTips = true;
        lv.OwnerDraw = true;
        lv.HandleCreated += delegate { try { SetWindowTheme(lv.Handle, "DarkMode_Explorer", null); } catch (Exception) { } };
        lv.DrawColumnHeader += LvDrawHeader;
        lv.DrawItem += delegate(object s, DrawListViewItemEventArgs e)
        {
            DrawRowAll(e.Graphics, e.Item, e.Item.Selected);
        };
        lv.DrawSubItem += LvDrawSubItem;
        lv.ClientSizeChanged += delegate { FitCols(); };
        lv.Resize += delegate { FitCols(); };
        ImageList il = new ImageList();
        il.ImageSize = new Size(1, 28);
        lv.SmallImageList = il;
        lv.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
        {
            if (rebuilding) { return; }
            NodeInfo n = e.Item.Tag as NodeInfo;
            if (n != null) { if (e.Item.Checked) { checkedSet.Add(n.Name); } else { checkedSet.Remove(n.Name); } }
            dirty = true;
            selEdited = true;
            UpdateSelCount();
        };
        lv.ColumnClick += (s, e) => SortBy(e.Column);
        lv.DoubleClick += (s, e) => SetMainFromSelection();
        lv.MouseUp += delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) { return; }
            ListViewItem hit = lv.GetItemAt(e.X, e.Y);
            if (hit == null) { return; }
            hit.Selected = true;
            ContextMenuStrip cm = new ContextMenuStrip();
            cm.BackColor = P.Card; cm.ForeColor = P.Text; cm.Font = P.F(P.Body);
            cm.Renderer = new ToolStripProfessionalRenderer(new DarkTable());
            cm.RenderMode = ToolStripRenderMode.Professional;
            cm.Closed += delegate { try { cm.Dispose(); } catch (Exception) { } };
            ToolStripMenuItem m1 = new ToolStripMenuItem("设为主出口（日常网页）"); m1.ForeColor = P.Text;
            m1.Click += delegate { SetMainFromSelection(); };
            ToolStripMenuItem m2 = new ToolStripMenuItem("设为直播 / 视频出口"); m2.ForeColor = P.Text;
            m2.Click += delegate { SetLiveFromSelection(); };
            ToolStripMenuItem m3 = new ToolStripMenuItem("测这个节点的速度"); m3.ForeColor = P.Text;
            m3.Click += delegate { SpeedOneFromSelection(); };
            cm.Items.Add(m1); cm.Items.Add(m2); cm.Items.Add(m3);
            NodeInfo nn = hit.Tag as NodeInfo;
            if (nn != null && nn.HasLink)
            {
                ToolStripMenuItem m5 = new ToolStripMenuItem("复制分享链接");
                m5.ForeColor = P.Text;
                m5.Click += delegate { CopyNodeLink(nn.Name); };
                cm.Items.Add(m5);
            }
            if (nn != null && nn.Manual)
            {
                ToolStripMenuItem m6 = new ToolStripMenuItem("重命名");
                m6.ForeColor = P.Text;
                m6.Click += delegate { RenameNode(nn); };
                cm.Items.Add(m6);
                ToolStripMenuItem m4 = new ToolStripMenuItem("删除这个节点");
                m4.ForeColor = P.Err;
                m4.Click += delegate { DeleteNode(nn.Name); };
                cm.Items.Add(m4);
            }
            cm.Show(lv, e.Location);
        };
        pageNd.Controls.Add(lv);

        pageNd.Resize += (s, e) =>
        {
            int W = pageNd.ClientSize.Width - 40;
            lv.Width = W;
            lv.Height = pageNd.ClientSize.Height - 108 - 8;
            FitCols();
            int stW = Math.Min(250, Math.Max(120, W - 500));
            lNodeStat.Width = stW;
            lNodeStat.Left = W - stW;
            int hintW = lNodeStat.Left - 8 - 452;
            lNodeHint.Width = Math.Max(60, hintW);
            lNodeHint.Visible = hintW > 80;
        };
    }

    void BuildSettings()
    {
        pageSt = new Panel(); pageSt.Dock = DockStyle.Fill; pageSt.BackColor = P.Bg; pageSt.Padding = new Padding(20); pageSt.Visible = false; pageSt.AutoScroll = true;
        host.Controls.Add(pageSt);

        Label t = U.Lbl("设置", 13f, P.Text, 0, 0, 200, true); t.Height = 30;
        pageSt.Controls.Add(t);

        Panel c1 = U.Card(0, 44, 520, 204); c1.Tag = "c1";
        pageSt.Controls.Add(c1);
        Label h1 = U.Lbl("系统代理", 11f, P.Text, 18, 12, 200, true);
        c1.Controls.Add(h1);
        ckProxy = new FlatCheckBox();
        ckProxy.Text = "让 Windows 的浏览器 / 软件走这个代理";
        ckProxy.Left = 18; ckProxy.Top = 44; ckProxy.Width = 470; ckProxy.Height = 26;
        ckProxy.ForeColor = P.Text; ckProxy.BackColor = P.Card; ckProxy.Font = P.F(P.Body);
        ckProxy.CheckedChanged += (s, e) => { if (!suppress) { ToggleProxyTo(ckProxy.Checked); } };
        c1.Controls.Add(ckProxy);
        ckTun = new FlatCheckBox();
        ckTun.Text = "TUN 模式（游戏、不认代理的软件也能走）";
        ckTun.Left = 18; ckTun.Top = 74; ckTun.Width = 470; ckTun.Height = 26;
        ckTun.ForeColor = P.Text; ckTun.BackColor = P.Card; ckTun.Font = P.F(P.Body);
        ckTun.CheckedChanged += (s, e) => { if (!suppress) { ToggleTun(ckTun.Checked); } };
        c1.Controls.Add(ckTun);
        Label h1b = U.Lbl("上面是给浏览器用的系统代理；TUN 是更彻底的一层，连游戏和不认代理的软件也能走。切换会重启内核约 5 秒。", P.Tiny, P.Sub, 18, 106, 480, false);
        h1b.Height = 36; h1b.Tag = "wrap";
        c1.Controls.Add(h1b);
        ckLan = new FlatCheckBox();
        ckLan.Text = "允许手机 / 平板连电脑的代理（同一个 Wi-Fi）";
        ckLan.Left = 18; ckLan.Top = 146; ckLan.Width = 470; ckLan.Height = 26;
        ckLan.ForeColor = P.Text; ckLan.BackColor = P.Card; ckLan.Font = P.F(P.Body);
        ckLan.CheckedChanged += (s, e) => { if (!suppress && !lanEditing) { ToggleLan(ckLan.Checked); } };
        c1.Controls.Add(ckLan);
        // 局域网信息较长（含用户名密码），拆两行显示且开自动省略，避免被裁掉
        lLanAddr = U.Lbl("", P.Tiny, P.Sub, 18, 176, 332, false);
        lLanAddr.Height = 20; lLanAddr.AutoEllipsis = true;
        c1.Controls.Add(lLanAddr);
        Button bCopyLan = U.Btn("复制地址", 88, 28, P.Card2, P.Text);
        bCopyLan.Left = 356; bCopyLan.Top = 172;
        U.Outline(bCopyLan);
        bCopyLan.Click += (s, e) => CopyLanAddr();
        c1.Controls.Add(bCopyLan);

        Panel c4 = U.Card(0, 262, 520, 190); c4.Tag = "c4";
        pageSt.Controls.Add(c4);
        Label h4 = U.Lbl("订阅（节点来源）", 11f, P.Text, 18, 12, 240, true);
        c4.Controls.Add(h4);
        tbSub = new TextBox();
        tbSub.ForeColor = P.Text; tbSub.BorderStyle = BorderStyle.None;
        tbSub.Font = P.F(9f);
        pbSub = U.Box(tbSub, P.Line, P.Card2, 18, 46, 366, 26);
        c4.Controls.Add(pbSub);
        bSubUpd = U.Btn("保存并更新", 104, 30, P.Accent, Color.White);
        bSubUpd.Left = 398; bSubUpd.Top = 45;
        bSubUpd.Click += (s, e) => SaveSub();
        c4.Controls.Add(bSubUpd);
        opBtns.Add(bSubUpd);
        lSubInfo = U.Lbl("正在读取订阅状态…", P.Tiny, P.Sub, 18, 82, 480, false);
        c4.Controls.Add(lSubInfo);
        lSubAuto = U.Lbl("", P.Tiny, P.Sub, 18, 104, 480, false);
        c4.Controls.Add(lSubAuto);
        bSubNow = U.Btn("立即更新", 96, 30, P.Card2, P.Text);
        bSubNow.Left = 294; bSubNow.Top = 45;
        bSubNow.Click += (s, e) => UpdateSubNow();
        c4.Controls.Add(bSubNow);
        opBtns.Add(bSubNow);
        Label h4b = U.Lbl("把机场面板里的订阅链接粘到这里，点「保存并更新」会自动下载节点、测一遍延迟，并把最快的几个放进池子。只有换机场、或机场换了域名时才需要重新粘。", 8.5f, P.Sub, 18, 130, 480, false);
        h4b.Height = 44; h4b.Tag = "wrap";
        c4.Controls.Add(h4b);

        Panel c2 = U.Card(0, 466, 520, 140); c2.Tag = "c2";
        pageSt.Controls.Add(c2);
        Label h2 = U.Lbl("代理模式", 11f, P.Text, 18, 12, 200, true);
        c2.Controls.Add(h2);
        rbRule = MakeRadio("规则分流：国外走代理，国内网站直连（推荐）", 18, 44, c2);
        rbGlobal = MakeRadio("全局代理：所有网站都走代理", 18, 74, c2);
        rbDirect = MakeRadio("直连不代理：全部不走代理（国内网站最快）", 18, 104, c2);
        rbRule.CheckedChanged += (s, e) => { if (rbRule.Checked && !suppress) { SetMode("rule"); } };
        rbGlobal.CheckedChanged += (s, e) => { if (rbGlobal.Checked && !suppress) { SetMode("global"); } };
        rbDirect.CheckedChanged += (s, e) => { if (rbDirect.Checked && !suppress) { SetMode("direct"); } };

        Panel c3 = U.Card(0, 620, 520, 164); c3.Tag = "c3";
        pageSt.Controls.Add(c3);
        Label h3 = U.Lbl("维护", 11f, P.Text, 18, 12, 200, true);
        c3.Controls.Add(h3);
        Button bCfg = U.Btn("配置目录", 96, 34, P.Card2, P.Text);
        bCfg.Left = 18; bCfg.Top = 46;
        bCfg.Click += (s, e) => OpenPath(FDir.Root);
        c3.Controls.Add(bCfg);
        Button bLog = U.Btn("看日志", 96, 34, P.Card2, P.Text);
        bLog.Left = 122; bLog.Top = 46;
        bLog.Click += (s, e) => OpenPath(Path.Combine(FDir.Panel, "server.log"));
        c3.Controls.Add(bLog);
        Label h3b = U.Lbl("后台随开机自动启动，不用手动开，也不用管计划任务。\r\n改完勾选后，点「节点」页顶部的「应用勾选并生效」，配置会自动热重载，不用重启。", 8.5f, P.Sub, 18, 92, 480, false);
        h3b.Height = 58; h3b.Tag = "wrap";
        c3.Controls.Add(h3b);

        Label foot = U.Lbl("这个窗口只负责控制，关掉它代理照常运行；要彻底退出，右键托盘图标选「退出界面」。", P.Tiny, P.Sub, 0, 796, 620, false);
        pageSt.Controls.Add(foot);
        pageSt.Resize += delegate
        {
            int wd = pageSt.ClientSize.Width - 40;
            if (wd < 300) { return; }
            c1.Width = wd; c2.Width = wd; c3.Width = wd; c4.Width = wd;
            pbSub.Width = Math.Max(120, wd - 252);
            bSubNow.Left = wd - 226;
            bSubUpd.Left = wd - 122;
            lSubInfo.Width = wd - 48;
            lSubAuto.Width = wd - 48;
            h4b.Width = wd - 48;
            ckProxy.Width = wd - 48;
            ckTun.Width = wd - 48;
            ckLan.Width = wd - 48;
            h1b.Width = wd - 48;
            rbRule.Width = wd - 48; rbGlobal.Width = wd - 48; rbDirect.Width = wd - 48;
            h3b.Width = wd - 48;
            foot.Top = c3.Top + c3.Height + 18;
        };
    }

    void BuildSubsRules()
    {
        pageSr = new Panel(); pageSr.Dock = DockStyle.Fill; pageSr.BackColor = P.Bg; pageSr.Padding = new Padding(20); pageSr.Visible = false; pageSr.AutoScroll = true;
        host.Controls.Add(pageSr);

        Label t = U.Lbl("订阅与分流规则", 13f, P.Text, 0, 0, 300, true); t.Height = 30;
        pageSr.Controls.Add(t);

        Panel s1 = U.Card(0, 44, 520, 224); s1.Tag = "s1";
        pageSr.Controls.Add(s1);
        Label h1 = U.Lbl("订阅源（一行一个链接）", 11f, P.Text, 18, 12, 300, true);
        s1.Controls.Add(h1);
        tbSubsUrl = new RichTextBox();
        tbSubsUrl.ScrollBars = RichTextBoxScrollBars.Vertical;
        tbSubsUrl.ForeColor = P.Text; tbSubsUrl.BorderStyle = BorderStyle.None;
        tbSubsUrl.Font = P.F(9f); tbSubsUrl.WordWrap = false; tbSubsUrl.DetectUrls = false;
        pbSubsUrl = U.Box(tbSubsUrl, P.Line, P.Input, 18, 44, 480, 84);
        s1.Controls.Add(pbSubsUrl);
        bSubsSave = U.Btn("保存并更新", 110, 32, P.Accent, Color.White);
        bSubsSave.Left = 18; bSubsSave.Top = 140;
        bSubsSave.Click += (s, e) => SaveSubs();
        s1.Controls.Add(bSubsSave);
        opBtns.Add(bSubsSave);
        Button bSubsNow = U.Btn("立即更新全部", 118, 32, P.Card2, P.Text);
        bSubsNow.Left = 138; bSubsNow.Top = 140;
        bSubsNow.Click += (s, e) => UpdateSubsNow();
        s1.Controls.Add(bSubsNow);
        opBtns.Add(bSubsNow);
        lSubsSt = U.Lbl("正在读取订阅…", P.Tiny, P.Sub, 18, 180, 480, false);
        lSubsSt.Height = 34; lSubsSt.Tag = "wrap";
        s1.Controls.Add(lSubsSt);

        Panel s2 = U.Card(0, 284, 520, 264); s2.Tag = "s2";
        pageSr.Controls.Add(s2);
        Label h2 = U.Lbl("自定义分流规则（一行一条）", 11f, P.Text, 18, 12, 300, true);
        s2.Controls.Add(h2);
        Label h2b = U.Lbl("类型,值,出口。例：DOMAIN-SUFFIX,example.com,主出口；类型可用 DOMAIN / DOMAIN-SUFFIX / DOMAIN-KEYWORD / IP-CIDR / GEOIP / PROCESS-NAME / PROCESS-PATH / DST-PORT。出口写：主出口、流媒体、并发池、登录出口、出口、DIRECT、REJECT。", 8.4f, P.Sub, 18, 34, 480, false);
        h2b.Height = 72; h2b.Tag = "wrap";
        s2.Controls.Add(h2b);
        tbRules = new RichTextBox();
        tbRules.ScrollBars = RichTextBoxScrollBars.Vertical;
        tbRules.ForeColor = P.Text; tbRules.BorderStyle = BorderStyle.None;
        tbRules.Font = P.F(9f); tbRules.WordWrap = false; tbRules.DetectUrls = false;
        pbRules = U.Box(tbRules, P.Line, P.Input, 18, 112, 480, 86);
        s2.Controls.Add(pbRules);
        bRulesSave = U.Btn("保存规则并生效", 130, 32, P.Accent, Color.White);
        bRulesSave.Left = 18; bRulesSave.Top = 208;
        bRulesSave.Click += (s, e) => SaveRules();
        s2.Controls.Add(bRulesSave);
        opBtns.Add(bRulesSave);
        lRulesSt = U.Lbl("", P.Tiny, P.Sub, 160, 215, 340, false);
        s2.Controls.Add(lRulesSt);

        Label foot = U.Lbl("订阅会自动更新；规则改完立即生效，不用重启。", P.Tiny, P.Sub, 0, 548, 620, false);
        pageSr.Controls.Add(foot);
        pageSr.Resize += delegate
        {
            int wd = pageSr.ClientSize.Width - 40;
            if (wd < 300) { return; }
            s1.Width = wd; s2.Width = wd;
            pbSubsUrl.Width = wd - 48; pbRules.Width = wd - 48;
            lSubsSt.Width = wd - 48; h2b.Width = wd - 48;
            lRulesSt.Width = wd - 180;
            foot.Top = s2.Top + s2.Height + 18;
        };
    }

    void LoadSubsRules()
    {
        if (tbSubsUrl == null) { return; }
        ThreadPool.QueueUserWorkItem(delegate(object st)
        {
            string subText = null, ruleText = null, stText = "订阅状态读取失败", err = "";
            try
            {
                Dictionary<string, object> d = J.Obj(Api.Get("/api/subs?full=1"));
                StringBuilder sb = new StringBuilder();
                List<object> urls = J.L(d, "urls");
                if (urls.Count == 0) { List<object> its = J.L(d, "items"); foreach (object x in its) { Dictionary<string, object> it = x as Dictionary<string, object>; if (it != null) { sb.AppendLine(J.S(it, "url")); } } }
                else { foreach (object x in urls) { sb.AppendLine(Convert.ToString(x)); } }
                subText = sb.ToString().Trim();
                int n = J.L(d, "items").Count;
                long upd = (long)J.D(d, "updated", 0);
                List<object> items = J.L(d, "items");
                string bad = "";
                foreach (object x in items) { Dictionary<string, object> it = x as Dictionary<string, object>; string le = it == null ? "" : J.S(it, "lastErr"); if (le != "") { bad = le; } }
                stText = "已保存 " + n + " 条订阅 · 当前 " + J.I(d, "count", 0) + " 个节点" + (upd > 0 ? (" · 更新于 " + AgeText(upd)) : "") + (bad != "" ? (" · 最近一次错误：" + bad) : "");

                Dictionary<string, object> rd = J.Obj(Api.Get("/api/rules"));
                StringBuilder rb = new StringBuilder();
                foreach (object x in J.L(rd, "rules"))
                {
                    Dictionary<string, object> r = x as Dictionary<string, object>;
                    if (r == null) { continue; }
                    rb.AppendLine(J.S(r, "type") + "," + J.S(r, "value") + "," + J.S(r, "target"));
                }
                ruleText = rb.ToString().Trim();
            }
            catch (Exception ex) { err = ex.Message; }
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (err != "")
                    {
                        if (lSubsSt != null) { lSubsSt.Text = "读取失败：" + err; lSubsSt.ForeColor = P.Warn; }
                        return;
                    }
                    if (tbSubsUrl != null && !tbSubsUrl.Focused) { tbSubsUrl.Text = subText == null ? "" : subText; PaintTxt(tbSubsUrl); }
                    if (tbRules != null && !tbRules.Focused) { tbRules.Text = ruleText == null ? "" : ruleText; PaintTxt(tbRules); }
                    if (lSubsSt != null) { lSubsSt.Text = stText; lSubsSt.ForeColor = P.Sub; }
                });
            }
            catch (Exception) { }
        });
    }

    // RichTextBox 设了深色底之后，默认文字色会被重置成黑色，这里统一刷回浅色
    static void PaintTxt(RichTextBox tb)
    {
        if (tb == null) { return; }
        tb.SelectAll();
        tb.SelectionColor = P.Text;
        tb.SelectionStart = 0;
        tb.SelectionLength = 0;
    }

    void SaveSubs()
    {
        if (tbSubsUrl == null) { return; }
        List<string> urls = new List<string>();
        foreach (string raw in tbSubsUrl.Text.Replace("\r", "").Split(new char[] { '\n' }))
        {
            string u = raw.Trim();
            if (u == "") { continue; }
            if (u.IndexOf("http://") != 0 && u.IndexOf("https://") != 0) { SetFoot("第 " + (urls.Count + 1) + " 行不是链接，要以 http:// 或 https:// 开头", P.Warn); return; }
            if (!urls.Contains(u)) { urls.Add(u); }
        }
        StringBuilder sb = new StringBuilder();
        sb.Append("{\"urls\":[");
        for (int i = 0; i < urls.Count; i++) { if (i > 0) { sb.Append(","); } sb.Append(J.Q(urls[i])); }
        sb.Append("]}");
        string body = sb.ToString();
        int n = urls.Count;
        RunAsync(n == 0 ? "正在清空订阅…" : ("正在下载 " + n + " 条订阅并测速…"), () => Api.Post("/api/subs/sync", body, 600000), r =>
        {
            Dictionary<string, object> d = null;
            try { d = J.Obj(r); } catch (Exception) { }
            if (d == null || !J.B(d, "ok"))
            {
                SetFoot("保存失败：" + ErrText(r), P.Err);
                if (lSubsSt != null) { lSubsSt.Text = "保存失败：" + ErrText(r); lSubsSt.ForeColor = P.Err; }
                return;
            }
            if (n == 0) { SetFoot("订阅已清空，已有节点保留为手动节点", P.Ok); if (lSubsSt != null) { lSubsSt.Text = "没有订阅，全部节点按手动节点保留"; } }
            else
            {
                string types = TypeText(d);
                SetFoot("订阅已更新：" + J.I(d, "total", 0) + " 个节点" + (types != "" ? "（" + types + "）" : "") + "，主出口：" + J.S(d, "mainNow"), P.Ok);
            }
            dirty = true;
            selEdited = false;
            LoadSubsRules();
            if (Tray != null) { Tray.Refresh(); }
        });
    }

    void UpdateSubsNow()
    {
        RunAsync("正在更新全部订阅…", () => Api.Post("/api/subs/update", "{}", 600000), r =>
        {
            Dictionary<string, object> d = null;
            try { d = J.Obj(r); } catch (Exception) { }
            if (d == null || !J.B(d, "ok")) { SetFoot("更新失败：" + ErrText(r), P.Err); return; }
            SetFoot("订阅已更新：" + J.I(d, "total", 0) + " 个节点，主出口：" + J.S(d, "mainNow"), P.Ok);
            dirty = true;
            selEdited = false;
            LoadSubsRules();
        });
    }

    static string TypeText(Dictionary<string, object> d)
    {
        Dictionary<string, object> bt = d != null && d.ContainsKey("byType") ? d["byType"] as Dictionary<string, object> : null;
        string s = "";
        if (bt != null) { foreach (KeyValuePair<string, object> kv in bt) { s += (s == "" ? "" : " / ") + kv.Key + " " + Convert.ToString(kv.Value); } }
        return s;
    }

    void SaveRules()
    {
        if (tbRules == null) { return; }
        List<string> lines = new List<string>();
        int ln = 0;
        foreach (string raw in tbRules.Text.Replace("\r", "").Split(new char[] { '\n' }))
        {
            ln++;
            string s = raw.Trim();
            if (s == "") { continue; }
            if (s.IndexOf('#') == 0) { continue; }
            string[] parts = s.Split(new char[] { ',' }, 3);
            if (parts.Length < 3) { SetFoot("第 " + ln + " 行不对，要写成「类型,值,出口」", P.Warn); return; }
            lines.Add(parts[0].Trim().ToUpper() + "," + parts[1].Trim() + "," + parts[2].Trim());
        }
        StringBuilder sb = new StringBuilder();
        sb.Append("{\"rules\":[");
        for (int i = 0; i < lines.Count; i++)
        {
            string[] p = lines[i].Split(new char[] { ',' }, 3);
            if (i > 0) { sb.Append(","); }
            sb.Append("{\"type\":" + J.Q(p[0]) + ",\"value\":" + J.Q(p[1]) + ",\"target\":" + J.Q(p[2]) + "}");
        }
        sb.Append("]}");
        string body = sb.ToString();
        RunAsync("正在保存规则…", () => Api.Post("/api/rules", body, 120000), r =>
        {
            Dictionary<string, object> d = null;
            try { d = J.Obj(r); } catch (Exception) { }
            if (d == null || !J.B(d, "ok"))
            {
                string msg = ErrText(r);
                SetFoot("规则保存失败：" + msg, P.Err);
                if (lRulesSt != null) { lRulesSt.Text = msg; lRulesSt.ForeColor = P.Err; }
                return;
            }
            int n2 = J.L(d, "rules").Count;
            SetFoot("规则已保存 " + n2 + " 条并生效", P.Ok);
            if (lRulesSt != null) { lRulesSt.Text = "已生效：" + n2 + " 条"; lRulesSt.ForeColor = P.Ok; }
        });
    }

    RadioButton MakeRadio(string text, int x, int y, Control parent)
    {
        RadioButton r = new RadioButton();
        r.Text = text; r.Left = x; r.Top = y; r.Width = 470; r.Height = 26;
        r.ForeColor = P.Text; r.BackColor = P.Card; r.Font = P.F(P.Body);
        r.FlatStyle = FlatStyle.Flat;
        parent.Controls.Add(r);
        return r;
    }

    // ---------- 连接页 / 规则命中页：把 metacubexd 的排障能力搬进桌面窗口 ----------
    static ListView MakeDetailList()
    {
        ListView lv = new ListView();
        lv.View = View.Details;
        lv.FullRowSelect = true;
        lv.HideSelection = false;
        lv.MultiSelect = false;
        lv.BackColor = P.Card;
        lv.ForeColor = P.Text;
        lv.BorderStyle = BorderStyle.None;
        lv.Font = P.F(P.Body);
        lv.ShowItemToolTips = true;
        lv.Dock = DockStyle.Fill;
        return lv;
    }

    void BuildConnPage()
    {
        pageCn = new Panel(); pageCn.Dock = DockStyle.Fill; pageCn.BackColor = P.Bg;
        pageCn.Padding = new Padding(20); pageCn.Visible = false;
        host.Controls.Add(pageCn);

        pageCn.Controls.Add(U.Lbl("实时连接", P.Section, P.Text, 0, 0, 220, true));
        lConnStat = U.Lbl("正在读取…", P.Tiny, P.Sub, 150, 4, 440, false);
        pageCn.Controls.Add(lConnStat);

        Button bCloseOne = U.Btn("断开选中", 96, 30, P.Card2, P.Err);
        U.Outline(bCloseOne);
        pageCn.Controls.Add(bCloseOne);
        Button bCloseAll = U.Btn("全部断开", 96, 30, P.Card2, P.Err);
        U.Outline(bCloseAll);
        pageCn.Controls.Add(bCloseAll);

        lvConn = MakeDetailList();
        lvConn.Columns.Add("网站 / 域名", 260);
        lvConn.Columns.Add("走哪个出口", 110);
        lvConn.Columns.Add("命中规则", 130);
        lvConn.Columns.Add("上传", 90);
        lvConn.Columns.Add("下载", 90);
        lvConn.Columns.Add("类型", 60);
        pageCn.Controls.Add(lvConn);

        bCloseOne.Click += delegate { CloseSelectedConn(); };
        bCloseAll.Click += delegate { KillConns(); };
        pageCn.Resize += delegate { LayoutDetail(pageCn, lConnStat, bCloseOne, bCloseAll); };
    }

    void BuildRulePage()
    {
        pageRu = new Panel(); pageRu.Dock = DockStyle.Fill; pageRu.BackColor = P.Bg;
        pageRu.Padding = new Padding(20); pageRu.Visible = false;
        host.Controls.Add(pageRu);

        pageRu.Controls.Add(U.Lbl("规则命中", P.Section, P.Text, 0, 0, 220, true));
        lRuleStat = U.Lbl("正在读取…", P.Tiny, P.Sub, 150, 4, 440, false);
        pageRu.Controls.Add(lRuleStat);

        lvRule = MakeDetailList();
        lvRule.Columns.Add("规则类型", 130);
        lvRule.Columns.Add("匹配内容", 260);
        lvRule.Columns.Add("走哪个出口", 130);
        lvRule.Columns.Add("命中次数", 90);
        pageRu.Controls.Add(lvRule);

        FlatCheckBox ckAll = new FlatCheckBox();
        ckAll.Text = "显示未命中的规则";
        ckAll.Left = 0; ckAll.Top = 34; ckAll.Width = 180; ckAll.Height = 26;
        ckAll.ForeColor = P.Text; ckAll.BackColor = P.Card; ckAll.Font = P.F(P.Body);
        ckAll.Checked = false;
        ckAll.CheckedChanged += delegate { showAllRules = ckAll.Checked; LoadRules(); };
        pageRu.Controls.Add(ckAll);

        pageRu.Resize += delegate { LayoutDetail(pageRu, lRuleStat, null, null); };
    }

    // 列表占满页面下半部分，标题/操作行固定在上方
    void LayoutDetail(Panel page, Label stat, Button b1, Button b2)
    {
        int top = b1 == null ? 66 : 40;
        int w = page.ClientSize.Width;
        int h = page.ClientSize.Height;
        if (w < 100 || h < 100) { return; }
        if (stat != null) { stat.Width = Math.Max(120, w - 250); }
        if (b1 != null) { b1.Left = Math.Max(120, w - 216); b1.Top = 2; }
        if (b2 != null) { b2.Left = Math.Max(224, w - 112); b2.Top = 2; }
        foreach (Control c in page.Controls)
        {
            if (c is ListView)
            {
                c.Top = top; c.Left = 0;
                c.Width = Math.Max(200, w); c.Height = Math.Max(80, h - top);
            }
        }
    }

    void LoadConns()
    {
        if (detailBusy) { return; }
        detailBusy = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string err = "";
            List<object> rows = new List<object>();
            int total = 0;
            try
            {
                Dictionary<string, object> d = J.Obj(Api.Get("/api/conns"));
                if (d == null) { err = "读取失败"; }
                else if (J.S(d, "error") != "") { err = J.S(d, "error"); }
                else { rows = J.L(d, "conns"); total = J.I(d, "total", 0); }
            }
            catch (Exception ex) { err = ex == null ? "读取失败" : ex.Message; }
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    lvConn.Items.Clear();
                    for (int i = 0; i < rows.Count; i++)
                    {
                        Dictionary<string, object> x = rows[i] as Dictionary<string, object>;
                        if (x == null) { continue; }
                        string host = J.S(x, "host");
                        if (host == "") { host = "（无域名）"; }
                        string rule = J.S(x, "rule");
                        string payload = J.S(x, "payload");
                        if (payload != "") { rule += " · " + payload; }
                        ListViewItem it = new ListViewItem(host);
                        it.SubItems.Add(J.S(x, "chain"));
                        it.SubItems.Add(rule == "" ? "-" : rule);
                        it.SubItems.Add(FmtBytes(J.I(x, "up", 0)));
                        it.SubItems.Add(FmtBytes(J.I(x, "down", 0)));
                        it.SubItems.Add(J.S(x, "type"));
                        it.Tag = J.S(x, "id");
                        lvConn.Items.Add(it);
                    }
                    lConnStat.Text = err != "" ? err : ("共 " + total + " 条连接，最多显示 300 条 · 每 3 秒刷新");
                });
            }
            catch (Exception) { }
            detailBusy = false;
        });
    }

    void LoadRules()
    {
        if (detailBusy) { return; }
        detailBusy = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string err = "";
            List<object> rows = new List<object>();
            try
            {
                Dictionary<string, object> d = J.Obj(Api.Get("/api/rules-live"));
                if (d == null) { err = "读取失败"; }
                else if (J.S(d, "error") != "") { err = J.S(d, "error"); }
                else { rows = J.L(d, "rules"); }
            }
            catch (Exception ex) { err = ex == null ? "读取失败" : ex.Message; }
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    lvRule.Items.Clear();
                    int shown = 0, hit = 0;
                    for (int i = 0; i < rows.Count; i++)
                    {
                        Dictionary<string, object> x = rows[i] as Dictionary<string, object>;
                        if (x == null) { continue; }
                        int n = J.I(x, "hits", 0);
                        if (n > 0) { hit++; }
                        if (n == 0 && !showAllRules) { continue; }
                        ListViewItem it = new ListViewItem(J.S(x, "type"));
                        it.SubItems.Add(J.S(x, "payload"));
                        it.SubItems.Add(J.S(x, "proxy"));
                        it.SubItems.Add(n.ToString());
                        lvRule.Items.Add(it);
                        shown++;
                    }
                    lRuleStat.Text = err != "" ? err : ("命中 " + hit + " 条 / 共 " + rows.Count + " 条，显示 " + shown + " 条");
                });
            }
            catch (Exception) { }
            detailBusy = false;
        });
    }

    void CloseSelectedConn()
    {
        if (lvConn.SelectedItems.Count == 0) { return; }
        string id = lvConn.SelectedItems[0].Tag as string;
        if (string.IsNullOrEmpty(id)) { return; }
        ThreadPool.QueueUserWorkItem(delegate
        {
            try { Api.Post("/api/conns/kill", "{\"id\":\"" + id + "\"}", 10000); }
            catch (Exception) { }
            LoadConns();
        });
    }

    void BuildFooter()
    {
        Panel f = new Panel();
        f.Dock = DockStyle.Bottom; f.Height = 30; f.BackColor = P.Card;
        f.Paint += (s, e) => { using (Pen pen = new Pen(P.Line)) { e.Graphics.DrawLine(pen, 0, 0, f.Width, 0); } };
        Controls.Add(f);
        lFoot = U.Lbl("就绪", P.Tiny, P.Sub, 176, 5, 500, false);
        f.Controls.Add(lFoot);
        f.Resize += (s, e) => { lFoot.Width = f.Width - 200; };
    }

    void ShowPage(string which)
    {
        curPage = which;
        pageOv.Visible = which == "ov";
        pageNd.Visible = which == "nd";
        pageSt.Visible = which == "st";
        pageSr.Visible = which == "sr";
        pageCn.Visible = which == "cn";
        pageRu.Visible = which == "ru";
        Button[] navs = new Button[] { navOv, navNd, navCn, navRu, navSr, navSt };
        string[] keys = new string[] { "ov", "nd", "cn", "ru", "sr", "st" };
        for (int i = 0; i < 6; i++)
        {
            bool on = keys[i] == which;
            navs[i].BackColor = on ? P.Card2 : P.Card;
            navs[i].ForeColor = on ? Color.White : P.Sub;
            navs[i].Font = on ? P.FB(10f) : P.F(10f);
        }
        if (which == "nd" && dirty) { RebuildNodes(); }
        if (which == "st") { SyncSettings(); }
        if (which == "sr") { LoadSubsRules(); }
        if (which == "cn") { LoadConns(); }
        if (which == "ru") { LoadRules(); }
    }

    public void Apply(Ov o)
    {
        Data = o;
        // 原来只在第一次 Apply 时同步一次勾选（selInit），之后服务端自动择优、订阅更新改了池子，
        // 桌面这边的勾选永远是旧的，看着像没生效。只要用户没手动改过勾选，就一直跟随服务端。
        if (!selEdited)
        {
            checkedSet.Clear();
            foreach (NodeInfo n in o.Nodes) { if (n.Sel) { checkedSet.Add(n.Name); } }
        }
        suppress = true;
        try
        {
            bool on = o.ProxyOn;
            SyncProxyBtn();
            bMode.Text = ModeText(o.Mode);
            ckProxy.Checked = on;
            ckTun.Checked = o.Tun;
            rbRule.Checked = o.Mode == "rule";
            rbGlobal.Checked = o.Mode == "global";
            rbDirect.Checked = o.Mode == "direct";
        }
        finally { suppress = false; }

        UpdateSub();
        cvProxy.Text = o.ProxyOn ? "已开启" : "已关闭";
        cvProxy.ForeColor = o.ProxyOn ? P.Ok : P.Sub;
        cvTun.Text = o.Tun ? "已开启" : "已关闭";
        cvTun.ForeColor = o.Tun ? P.Ok : P.Sub;
        cvMain.Text = o.MainNow == "" ? "-" : o.MainNow;
        cvLive.Text = o.LiveNow == "" ? "-" : o.LiveNow;
        cvMode.Text = ModeText(o.Mode);
        cvPool.Text = o.Pool.Count + " 个";
        string best = "-"; int bd = 99999;
        int measured = 0;
        double bestMbps = 0; string bestName = "";
        foreach (NodeInfo n in o.Nodes)
        {
            if (n.HasDelay) { measured++; if (n.Delay < bd) { bd = n.Delay; best = n.Name; } }
            if (n.HasMbps && n.Mbps > bestMbps) { bestMbps = n.Mbps; bestName = n.Name; }
        }
        cvBest.Text = best == "-" ? "-" : best + " · " + bd + "ms";
        cvSub.Text = SubText(o);
        if (!lanEditing && ckLan.Checked != o.AllowLan) { lanEditing = true; ckLan.Checked = o.AllowLan; lanEditing = false; }
        lLanAddr.Text = LanText(o);
        if (lSubAuto != null) { lSubAuto.Text = SubAutoText(o); }
        long newest = 0;
        foreach (NodeInfo n in o.Nodes) { if (n.MbpsTs > newest) { newest = n.MbpsTs; } }
        string age = AgeText(newest);
        lDelayInfo.Text = measured == 0 ? "还没测过，点「自动择优」" : ("已测 " + measured + " 个节点" + (age == "" ? "" : "（" + age + "）") + "\r\n最快下载 " + (bestName == "" ? "-" : bestName + " " + bestMbps.ToString("0.0") + " Mbps"));

        lastOk = DateTime.Now;
        if (pageNd.Visible) { RebuildNodes(); } else { dirty = true; }
        UpdateSelCount();
    }

    static string ModeText(string m)
    {
        // 与设置页、托盘菜单统一为同一套叫法，避免用户对不上
        return m == "global" ? "全局代理" : (m == "direct" ? "直连不代理" : "规则分流");
    }

    static bool IsJunk(string s)
    {
        string[] bad = new string[] { "剩余流量", "到期", "官网", "订阅", "客服", "请下载", "重置", "过期", "访问地址", "网址", "套餐", "节点少", "优惠", "购买" };
        foreach (string b in bad) { if (s.IndexOf(b) >= 0) { return true; } }
        return s.Length == 0;
    }

    static string CleanLabel(string s)
    {
        if (s == null) { return ""; }
        s = s.Trim();
        int i = s.IndexOf("://");
        if (i >= 0) { s = s.Substring(i + 3); }
        if (s.Length > 46) { s = s.Substring(0, 46) + "…"; }
        return s;
    }

    static string AgeText(long ms)
    {
        if (ms <= 0) { return ""; }
        double m = (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds - ms;
        if (m < 60000) { return "刚刚"; }
        if (m < 3600000) { return (int)(m / 60000) + " 分钟前"; }
        return (int)(m / 3600000) + " 小时前";
    }

    static string FmtBytes(double b)
    {
        if (b < 1024) { return b.ToString("0") + " B"; }
        if (b < 1024 * 1024) { return (b / 1024).ToString("0.0") + " KB"; }
        if (b < 1024.0 * 1024 * 1024) { return (b / 1024 / 1024).ToString("0.0") + " MB"; }
        double g = b / 1024 / 1024 / 1024;
        return g.ToString(g < 10 ? "0.00" : "0.0") + " GB";
    }

    static string SubText(Ov o)
    {
        string s = "";
        if (o.SubTotal > 0) { s = "已用 " + FmtBytes(o.SubUsed) + " / " + FmtBytes(o.SubTotal); }
        else if (o.SubUsed > 0) { s = "已用 " + FmtBytes(o.SubUsed); }
        else { s = "机场没给流量信息"; }
        if (o.SubExpire > 0)
        {
            try
            {
                DateTime t = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(o.SubExpire).ToLocalTime();
                string left = t > DateTime.Now ? "（还剩 " + Math.Max(1, (int)(t - DateTime.Now).TotalDays) + " 天）" : "（已到期）";
                s += "\r\n到期 " + t.ToString("yyyy-MM-dd") + left;
            }
            catch (Exception) { }
        }
        else if (o.SubTotal > 0) { s += "\r\n不限到期时间"; }
        return s;
    }

    static string SubAutoText(Ov o)
    {
        string s = o.SubLast > 0 ? "上次更新 " + AgeText(o.SubLast) : "还没更新过";
        if (o.SubNext > 0)
        {
            long left = o.SubNext - (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            if (left <= 0) { s += " · 接下来一分钟内会自动更新"; }
            else
            {
                int mins = (int)Math.Max(1, Math.Round(left / 60000.0));
                s += mins < 90 ? (" · 约 " + mins + " 分钟后自动更新") : (" · 约 " + (int)Math.Round(mins / 60.0) + " 小时后自动更新");
            }
        }
        else { s += " · 每 " + o.SubIntervalH + " 小时自动更新一次"; }
        return s;
    }

    void UpdateSubNow()
    {
        RunAsync("正在更新订阅…", () => Api.Post("/api/subs/update", "{}", 600000), delegate(string r)
        {
            Dictionary<string, object> d = null;
            try { d = J.Obj(r); } catch (Exception) { }
            if (d == null || !J.B(d, "ok"))
            {
                SetFoot("更新失败：" + ErrText(r), P.Err);
                return;
            }
            SetFoot("订阅已更新：" + J.I(d, "total", 0) + " 个节点，选中 " + J.I(d, "selected", 0) + " 个", P.Ok);
            dirty = true;
            LoadSubInfo();
        }, delegate(string er) { SetFoot("更新失败：" + er, P.Err); });
    }

    static string LanText(Ov o)
    {
        if (o.LanIPs == null || o.LanIPs.Count == 0) { return o.AllowLan ? "没读到本机局域网 IP，先连上 Wi-Fi 或网线" : "手机 / 平板连同一个 Wi-Fi 就能用"; }
        string s = "";
        for (int i = 0; i < o.LanIPs.Count && i < 2; i++) { if (s != "") { s += "  /  "; } s += o.LanIPs[i] + ":" + o.Port; }
        if (!o.AllowLan) { return "开启后填：" + s; }
        // 局域网共享带认证，必须把用户名密码一起告诉用户，否则手机填不出来
        string cred = "";
        if (o.LanUser != "") { cred = "，用户名 " + o.LanUser + "，密码 " + o.LanPass; }
        return "填这个地址：" + s + cred;
    }

    void ToggleLan(bool on)
    {
        if (busyUi) { lanEditing = true; ckLan.Checked = !on; lanEditing = false; SetFoot("上一个操作还没结束，等它跑完", P.Warn); return; }
        RunAsync(on ? "正在开启局域网共享…" : "正在关闭局域网共享…",
            () => Api.Post("/api/lan", "{\"on\":" + (on ? "true" : "false") + "}", 90000),
            delegate(string r)
            {
                SetFoot(on ? "局域网共享已开启，手机用下面的地址填代理" : "局域网共享已关闭", P.Ok);
                dirty = true;
            },
            delegate(string er)
            {
                SetFoot("切换失败：" + er, P.Err);
                lanEditing = true; ckLan.Checked = !on; lanEditing = false;
            });
    }

    void CopyLanAddr()
    {
        string t = lLanAddr.Text == null ? "" : lLanAddr.Text;
        int k = t.IndexOf("：");
        if (k >= 0) { t = t.Substring(k + 1); }
        // 剩下的还带着「，用户名 xxx，密码 yyy」，直接进剪贴板等于把局域网口令到处泄露。
        int c = t.IndexOf("，");
        if (c >= 0) { t = t.Substring(0, c); }
        if (t == "" || t.IndexOf(":") < 0) { SetFoot("还没读到局域网地址", P.Warn); return; }
        try { Clipboard.SetText(t); SetFoot("局域网地址已复制：" + t, P.Ok); }
        catch (Exception) { }
    }

    void KillConns()
    {
        if (!U.Confirm("把当前所有连接断开吗？正在下载的东西会中断，网页刷新就恢复。")) { return; }
        RunAsync("正在断开连接…", () => Api.Post("/api/conns/kill", "{}", 15000), delegate(string r)
        {
            SetFoot("已断开全部连接", P.Ok);
            cvConn.Text = "0 条";
        }, delegate(string er) { SetFoot("断开失败：" + er, P.Err); });
    }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hWnd, string subApp, string subId);

    void LvDrawHeader(object sender, DrawListViewColumnHeaderEventArgs e)
    {
        using (SolidBrush bg = new SolidBrush(P.Card2)) { e.Graphics.FillRectangle(bg, e.Bounds); }
        Rectangle r = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height);
        TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        if (e.ColumnIndex == 1 || e.ColumnIndex == 2 || e.ColumnIndex == 4) { f |= TextFormatFlags.Right; }
        string htext = e.Header.Text;
        Color hcol = P.Sub;
        if (e.ColumnIndex == sortCol) { htext += sortDesc ? " \u25bc" : " \u25b2"; hcol = P.Text; }
        TextRenderer.DrawText(e.Graphics, htext, P.FB(9f), r, hcol, f);
        using (Pen pen = new Pen(P.Line)) { e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1); }
    }

    // 不用 e.Bounds：悬停/局部重绘时 WinForms 会把整个行矩形传进来，
    // 若按它填色就会把同行其它列的文字擦掉。这里按列宽自己算矩形并裁剪。
    Rectangle ColRect(ListViewItem it, int col)
    {
        Rectangle row = it.Bounds;
        int x = row.Left;
        for (int i = 0; i < col && i < lv.Columns.Count; i++) { x += lv.Columns[i].Width; }
        int w = (col >= 0 && col < lv.Columns.Count) ? lv.Columns[col].Width : row.Right - x;
        if (x > row.Right) { x = row.Right; }
        if (x + w > row.Right) { w = row.Right - x; }
        if (w < 0) { w = 0; }
        return new Rectangle(x, row.Top, w, row.Height);
    }

    // 悬停时 WinForms 只作局部失效，单独重画一列会把同行其它列擦掉；
    // 所以整行一起画：DrawItem 和第 0 列都走 DrawRowAll，其它列只补自己的内容。
    void DrawRowAll(Graphics g1, ListViewItem it, bool sel)
    {
        Rectangle row = it.Bounds;
        Color back = sel ? P.RowSel : (it.Index % 2 == 0 ? P.RowA : P.RowB);
        using (SolidBrush bg = new SolidBrush(back)) { g1.FillRectangle(bg, row); }
        for (int c = 0; c < lv.Columns.Count; c++)
        {
            try { DrawCell(g1, it, c, sel, back); } catch (Exception) { }
        }
    }

    void DrawCell(Graphics g1, ListViewItem it, int col, bool sel, Color back)
    {
        Rectangle c = ColRect(it, col);
        if (c.Width <= 0) { return; }
        NodeInfo n = it.Tag as NodeInfo;
        bool dim = n == null || (!n.HasDelay && !n.HasMbps);
        bool act = n != null && (n.Name == Data.MainNow || n.Name == Data.LiveNow);
        Color fg = dim ? P.Sub : P.Text;
        if (it.Checked) { fg = P.Ok; }
        string txt = it.SubItems.Count > col ? it.SubItems[col].Text : "";
        if (col == 3 && txt != "—") { fg = P.Mix(P.Sub, P.Text, 0.5); }
        System.Drawing.Drawing2D.GraphicsState oldClip = g1.Save();
        g1.SetClip(c, CombineMode.Intersect);
        try
        {
            using (SolidBrush bg = new SolidBrush(back)) { g1.FillRectangle(bg, c); }
            if (sel && col == 0)
            {
                using (SolidBrush bar = new SolidBrush(P.Accent)) { g1.FillRectangle(bar, c.Left, c.Top, 3, c.Height); }
            }
            int left = c.Left;
            if (col == 0)
            {
                Rectangle cr = new Rectangle(c.Left + 3, c.Top + (c.Height - 15) / 2, 15, 15);
                using (SolidBrush fill = new SolidBrush(it.Checked ? P.Accent : P.Card2)) { g1.FillRectangle(fill, cr); }
                using (Pen pen = new Pen(it.Checked ? P.Accent : P.Mix(P.Line, P.Sub, 0.55))) { g1.DrawRectangle(pen, cr); }
                if (it.Checked)
                {
                    using (Pen tick = new Pen(Color.White, 2f))
                    {
                        g1.DrawLine(tick, cr.Left + 3, cr.Top + 8, cr.Left + 6, cr.Top + 11);
                        g1.DrawLine(tick, cr.Left + 6, cr.Top + 11, cr.Left + 12, cr.Top + 4);
                    }
                }
                left = cr.Right + 8;
                if (act)
                {
                    int cy = c.Top + c.Height / 2;
                    using (SolidBrush halo = new SolidBrush(P.Mix(P.Ok, back, 0.45))) { g1.FillEllipse(halo, left - 1, cy - 7, 14, 14); }
                    using (SolidBrush dot = new SolidBrush(P.Ok)) { g1.FillEllipse(dot, left + 2, cy - 4, 8, 8); }
                    left += 18;
                }
            }
            Rectangle tr = new Rectangle(left, c.Top, c.Right - left - 10, c.Height);
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (col == 1 || col == 2 || col == 4) { flags |= TextFormatFlags.Right; }
            if (tr.Width > 0) { TextRenderer.DrawText(g1, txt, P.F(P.Body), tr, fg, flags); }
            if (col == 0 && it.Focused && sel)
            {
                using (Pen pen = new Pen(P.Mix(P.Accent, P.RowSel, 0.4))) { g1.DrawRectangle(pen, new Rectangle(c.Left, c.Top, c.Width - 1, c.Height - 1)); }
            }
        }
        finally { g1.Restore(oldClip); }
    }

    void LvDrawSubItem(object sender, DrawListViewSubItemEventArgs e)
    {
        bool sel = e.Item.Selected;
        if (e.ColumnIndex == 0)
        {
            DrawRowAll(e.Graphics, e.Item, sel);
        }
        else
        {
            Color back = sel ? P.RowSel : (e.ItemIndex % 2 == 0 ? P.RowA : P.RowB);
            DrawCell(e.Graphics, e.Item, e.ColumnIndex, sel, back);
        }
    }

    void DeleteNode(string name)
    {
        if (!U.Confirm("把这个手动节点删掉吗？")) { return; }
        RunAsync("正在删除节点…", () => Api.Post("/api/nodes/remove", "{\"name\":" + J.Q(name) + "}", 15000), delegate(string r)
        {
            checkedSet.Remove(name);
            SetFoot("已删除节点", P.Ok);
            dirty = true;
            RebuildNodes();
        }, delegate(string er)
        {
            SetFoot("删除失败：" + er, P.Err);
        });
    }

    void CopyNodeLink(string name)
    {
        RunAsync("正在读取节点链接…", () => Api.Get("/api/nodes/link?name=" + Uri.EscapeDataString(name)), delegate(string r)
        {
            Dictionary<string, object> d = null;
            try { d = J.Obj(r); } catch (Exception) { }
            string link = d == null ? "" : J.S(d, "link");
            if (link == "") { SetFoot("这个节点没有保存原始链接", P.Warn); return; }
            try { Clipboard.SetText(link); SetFoot("分享链接已复制，可以直接发给别人或导入别的软件", P.Ok); }
            catch (Exception) { SetFoot("复制失败，剪贴板被别的程序占着", P.Err); }
        }, delegate(string er) { SetFoot("读取失败：" + er, P.Err); });
    }

    void RenameNode(NodeInfo n)
    {
        if (n == null) { return; }
        string label = PromptDialog("重命名节点", "起个自己好认的名字，最多 40 个字", n.Label);
        if (label == null) { return; }
        label = label.Trim();
        if (label.Length == 0) { SetFoot("名字不能空着", P.Warn); return; }
        if (label.Length > 40) { label = label.Substring(0, 40); }
        RunAsync("正在改名…", () => Api.Post("/api/nodes/rename", "{\"name\":" + J.Q(n.Name) + ",\"label\":" + J.Q(label) + "}", 15000), delegate(string r)
        {
            n.Label = label;
            SetFoot("节点已改名为「" + label + "」", P.Ok);
            dirty = true;
            RebuildNodes();
        }, delegate(string er) { SetFoot("改名失败：" + er, P.Err); });
    }

    string PromptDialog(string title, string tip, string initial)
    {
        Form f = new Form();
        f.FormBorderStyle = FormBorderStyle.None;
        f.StartPosition = FormStartPosition.CenterParent;
        f.ShowInTaskbar = false;
        f.BackColor = P.Line;
        f.ForeColor = P.Text;
        f.Font = P.F(P.Body);
        f.KeyPreview = true;

        Panel inner = new Panel();
        inner.BackColor = P.Card;
        f.Controls.Add(inner);
        inner.SetBounds(1, 1, 418, 176);

        Panel bar = new Panel();
        bar.BackColor = P.Card2;
        bar.SetBounds(0, 0, 418, 34);
        inner.Controls.Add(bar);
        Label cap = U.Lbl(title, P.Body, P.Text, 14, 0, 260, true);
        cap.Height = 34; cap.TextAlign = ContentAlignment.MiddleLeft;
        bar.Controls.Add(cap);
        Button x = U.Btn("✕", 34, 34, P.Card2, P.Sub);
        x.Left = 384;
        x.FlatAppearance.MouseOverBackColor = Color.FromArgb(179, 38, 30);
        x.Click += delegate { f.Close(); };
        bar.Controls.Add(x);

        inner.Controls.Add(U.Lbl(tip, P.Tiny, P.Sub, 20, 46, 378, false));

        TextBox tb = new TextBox();
        tb.BorderStyle = BorderStyle.None;
        tb.ForeColor = P.Text;
        tb.BackColor = P.Input;
        tb.Font = P.F(P.Body);
        tb.Text = initial == null ? "" : initial;
        TextBox tb2 = tb;
        Panel box = U.Box(tb, P.Line, P.Input, 20, 76, 378, 32);
        inner.Controls.Add(box);

        string result = null;

        Button no = U.Btn("取消", 84, 32, P.Card2, P.Text);
        no.Left = 314; no.Top = 126;
        no.Click += delegate { f.Close(); };
        inner.Controls.Add(no);

        Button ok = U.Btn("确定", 84, 32, P.Accent, Color.White);
        ok.Left = 222; ok.Top = 126;
        ok.Click += delegate { result = tb2.Text; f.Close(); };
        inner.Controls.Add(ok);

        MouseEventHandler drag = delegate(object s, MouseEventArgs me)
        {
            if (me.Button != MouseButtons.Left) { return; }
            U.Drag(f);
        };
        bar.MouseDown += drag;
        cap.MouseDown += drag;
        f.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { f.Close(); }
            if (e.KeyCode == Keys.Enter) { result = tb2.Text; f.Close(); }
        };

        f.ClientSize = new Size(420, 178);
        f.ActiveControl = tb2;
        tb2.SelectAll();
        f.ShowDialog(Form.ActiveForm);
        f.Dispose();
        return result;
    }

    void AddNodeDialog()
    {
        Form f = new Form();
        f.FormBorderStyle = FormBorderStyle.None;
        f.StartPosition = FormStartPosition.CenterParent;
        f.ShowInTaskbar = false;
        f.BackColor = P.Line;
        f.ForeColor = P.Text;
        f.Font = P.F(P.Body);
        f.KeyPreview = true;

        Panel inner = new Panel();
        inner.BackColor = P.Card;
        f.Controls.Add(inner);
        inner.SetBounds(1, 1, 540, 262);

        Panel bar = new Panel();
        bar.BackColor = P.Card2;
        bar.SetBounds(0, 0, 540, 34);
        inner.Controls.Add(bar);
        Label cap = U.Lbl("添加节点", P.Body, P.Text, 14, 0, 200, true);
        cap.Height = 34; cap.TextAlign = ContentAlignment.MiddleLeft;
        bar.Controls.Add(cap);
        Button x = U.Btn("✕", 34, 34, P.Card2, P.Sub);
        x.Left = 506;
        x.FlatAppearance.MouseOverBackColor = Color.FromArgb(179, 38, 30);
        x.Click += delegate { f.Close(); };
        bar.Controls.Add(x);

        inner.Controls.Add(U.Lbl("一行一个分享链接，支持 ss / vmess / vless / trojan / hysteria2 / anytls", 8.5f, P.Sub, 20, 44, 480, false));

        TextBox tb = new TextBox();
        tb.Multiline = true;
        tb.ScrollBars = ScrollBars.Vertical;
        tb.BorderStyle = BorderStyle.None;
        tb.BackColor = P.Input; tb.ForeColor = P.Text; tb.Font = P.F(9f);
        tb.HandleCreated += delegate { try { SetWindowTheme(tb.Handle, "DarkMode_Explorer", null); } catch (Exception) { } };
        Panel box = U.Box(tb, P.Line, P.Input, 20, 72, 500, 110);
        inner.Controls.Add(box);

        Label st = U.Lbl("只加到本机节点表，随时能右键删掉", 8.5f, P.Sub, 20, 190, 500, false);
        inner.Controls.Add(st);

        try
        {
            if (Clipboard.ContainsText())
            {
                string c = Clipboard.GetText().Trim();
                string[] heads = new string[] { "ss://", "vmess://", "vless://", "trojan://", "hysteria2://", "hy2://", "anytls://" };
                foreach (string h in heads) { if (c.StartsWith(h) && c.IndexOf('\n') < 0 && c.Length < 2048) { tb.Text = c; break; } }
            }
        }
        catch (Exception) { }

        Button no = U.Btn("取消", 92, 32, P.Card2, P.Text);
        no.Left = 428; no.Top = 214;
        no.Click += delegate { f.Close(); };
        inner.Controls.Add(no);

        Button ok = U.Btn("添加", 92, 32, P.Accent, Color.White);
        ok.Left = 326; ok.Top = 214;
        inner.Controls.Add(ok);

        ok.Click += delegate
        {
            string txt = tb.Text.Trim();
            if (txt.Length == 0) { st.Text = "先把节点链接粘进来"; st.ForeColor = P.Warn; tb.Focus(); return; }
            if (busyUi) { st.Text = "上一个操作还没结束，等它跑完"; st.ForeColor = P.Warn; return; }
            ok.Enabled = false; no.Enabled = false;
            st.ForeColor = P.Sub; st.Text = "正在识别并添加…";
            RunAsync("正在添加节点…", () => Api.Post("/api/nodes/add", "{\"link\":" + J.Q(txt) + "}", 30000), delegate(string r)
            {
                Dictionary<string, object> d = null;
                try { d = J.Obj(r); } catch (Exception) { }
                int added = d == null ? 0 : J.I(d, "added", 0);
                int dup = d == null ? 0 : J.I(d, "dup", 0);
                int bad = d == null ? 0 : J.I(d, "bad", 0);
                string msg = "已添加 " + added + " 个节点";
                if (dup > 0) { msg += "，重复跳过 " + dup + " 个"; }
                if (bad > 0) { msg += "，没认出 " + bad + " 个"; }
                SetFoot(msg, P.Ok);
                dirty = true;
                f.Close();
            }, delegate(string er)
            {
                ok.Enabled = true; no.Enabled = true;
                st.ForeColor = P.Err;
                st.Text = ErrText(er);
            });
        };

        MouseEventHandler drag = delegate(object s, MouseEventArgs me)
        {
            if (me.Button != MouseButtons.Left) { return; }
            U.Drag(f);
        };
        bar.MouseDown += drag;
        cap.MouseDown += drag;
        f.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) { f.Close(); } };

        f.ClientSize = new Size(542, 264);
        f.ShowDialog(Form.ActiveForm);
        f.Dispose();
    }

    void RebuildNodes()
    {
        if (lv == null) { return; }
        if (!pageNd.Visible) { dirty = true; return; }
        int keepTop = 0;
        try { if (lv.TopItem != null) { keepTop = lv.TopItem.Index; } } catch (Exception) { }
        string kw = tbSearch == null ? "" : tbSearch.Text.Trim().ToLower();
        rebuilding = true;
        lv.BeginUpdate();
        try
        {
        lv.Items.Clear();
        foreach (NodeInfo n in Data.Nodes)
        {
            if (kw != "" && n.Label.ToLower().IndexOf(kw) < 0 && n.Name.ToLower().IndexOf(kw) < 0) { continue; }
            string disp = CleanLabel(n.Label).Replace(" www", "").Trim();
            // 被判成「机场信息节点」的行直接不显示，但 checkedSet/CheckedNames/UpdateSelCount
            // 遍历的是 Data.Nodes —— 隐藏的节点会一直留在池子里、算进「勾选 N 个」，而且没法取消勾选。
            // 所以凡是已勾选、已在服务端池中、正在使用的节点一律照常显示。
            if (IsJunk(disp) && !checkedSet.Contains(n.Name) && !n.Sel && n.Name != Data.MainNow && n.Name != Data.LiveNow) { continue; }
            ListViewItem it = new ListViewItem(disp);
            it.Tag = n;
            it.Checked = checkedSet.Contains(n.Name);
            it.SubItems.Add(n.HasDelay ? n.Delay + " ms" : (n.DelayTs > 0 ? "超时" : "—"));
            it.SubItems.Add(n.HasMbps ? n.Mbps.ToString("0.0") + " Mbps" : (n.HasDelay ? "未测" : "—"));
            string use = "";
            if (n.Name == Data.MainNow) { use = "上网"; }
            if (n.Name == Data.LiveNow) { use += (use == "" ? "" : " · ") + "直播"; }
            it.SubItems.Add(use == "" ? "—" : use);
            // 综合分改成 0~100 整数，0~1 的裸小数用户看不懂
            it.SubItems.Add(n.HasMbps ? ((int)Math.Round(n.Score() * 100)).ToString() : "—");
            if (use != "") { it.ForeColor = P.Text; }
            else if (!n.HasDelay && !n.HasMbps) { it.ForeColor = P.Sub; }
            bool actRow = n.Name == Data.MainNow || n.Name == Data.LiveNow;
            string tip = actRow ? ("当前在用（" + (n.Name == Data.MainNow ? "上网" : "") + (n.Name == Data.LiveNow ? (n.Name == Data.MainNow ? " + 直播" : "直播") : "") + "）；") : "";
            if (it.Checked) { tip = "已选入加速池；" + tip; }
            tip += "综合 = 速度 45% + 延迟 35% + 地区 20%";
            if (n.HasDelay) { tip += "；延迟测于 " + AgeText(n.DelayTs); }
            if (n.HasMbps) { tip += (tip == "" ? "" : "；") + "测速于 " + AgeText(n.MbpsTs); }
            if (tip != "") { it.ToolTipText = tip; }
            lv.Items.Add(it);
        }
        }
        finally
        {
            lv.EndUpdate();
            rebuilding = false;
        }
        if (sortCol >= 0) { lv.ListViewItemSorter = new LvCmp(sortCol, sortDesc); lv.Sort(); }
        if (lv.Items.Count > 0) { try { int kt = keepTop < 0 ? 0 : keepTop; lv.EnsureVisible(Math.Min(kt, lv.Items.Count - 1)); } catch (Exception) { } }
        UpdateSelCount();
        UpdateNodeStat();
        FitCols();
        if (lNodeEmpty != null)
        {
            lNodeEmpty.Visible = lv.Items.Count == 0;
            if (lNodeEmpty.Visible)
            {
                lNodeEmpty.Bounds = new Rectangle(0, lv.Top + 40, Math.Max(200, lv.Width), 60);
                lNodeEmpty.Text = kw == "" ? "还没有节点。先到「订阅规则」页粘订阅链接。" : "没有匹配「" + tbSearch.Text.Trim() + "」的节点";
                lNodeEmpty.BringToFront();
            }
        }
        dirty = false;
    }

    void FitCols()
    {
        if (lv == null || lv.Columns.Count < 5) { return; }
        // 预留 26：右侧可能出现的竖向滚动条会吃掉客户区宽度，留少了就会挤出横向滚动条
        // 让第一列吃掉所有剩余宽度：多留的空白会被系统表头画成一块白底
        int w = lv.ClientSize.Width - 1 - (90 + 110 + 96 + 74);
        if (w < 240) { w = 240; }
        if (lv.Columns[0].Width != w) { lv.Columns[0].Width = w; }
    }

    void UpdateNodeStat()
    {
        FitCols();
        if (lNodeStat == null) { return; }
        int total = 0, alive = 0, speed = 0;
        foreach (NodeInfo n in Data.Nodes) { total++; if (n.HasDelay) { alive++; } if (n.HasMbps) { speed++; } }
        string t = "共 " + total + " 个 · 延迟 " + alive + " 个 · 速度 " + speed + " 个";
        if (Data.FillOn) { t += " · 补测中 " + Data.FillDone + "/" + (Data.FillDone + Data.FillLeft); }
        lNodeStat.Text = t;
    }

    void UpdateSelCount()
    {
        if (lSelCount == null || lv == null) { return; }
        int c = 0;
        foreach (NodeInfo n in Data.Nodes) { if (checkedSet.Contains(n.Name)) { c++; } }
        lSelCount.Text = "勾选 " + c + " 个节点";
    }

    void SetAllChecked(bool on)
    {
        rebuilding = true;
        foreach (ListViewItem it in lv.Items)
        {
            NodeInfo n = it.Tag as NodeInfo;
            if (n == null) { continue; }
            if (on) { checkedSet.Add(n.Name); } else { checkedSet.Remove(n.Name); }
            it.Checked = on;
        }
        rebuilding = false;
        dirty = true;
        selEdited = true;
        UpdateSelCount();
    }

    List<string> CheckedNames()
    {
        List<string> names = new List<string>();
        foreach (NodeInfo n in Data.Nodes) { if (checkedSet.Contains(n.Name)) { names.Add(n.Name); } }
        return names;
    }

    void SortBy(int col)
    {
        if (sortCol == col) { sortDesc = !sortDesc; } else { sortCol = col; sortDesc = col != 0; }
        lv.ListViewItemSorter = new LvCmp(sortCol, sortDesc);
        lv.Sort();
    }

    void SetMainFromSelection()
    {
        if (lv.SelectedItems.Count == 0) { return; }
        NodeInfo n = lv.SelectedItems[0].Tag as NodeInfo;
        if (n == null) { return; }
        if (!U.Confirm("把「主出口」固定为 " + n.Label + " 吗？\r\n（仍然保留池里其他节点做容灾；之后自动择优可能改回来）")) { return; }
        RunAsync("正在切换主出口…", () => Api.Post("/api/select", "{\"group\":\"主出口\",\"name\":" + J.Q(n.Name) + "}", 60000), r =>
        {
            if (r.IndexOf("\"ok\":true") < 0) { SetFoot("切换失败：" + ErrText(r), P.Err); }
            else { SetFoot("主出口已切到 " + n.Label, P.Ok); }
        });
    }

    void SetLiveFromSelection()
    {
        if (lv.SelectedItems.Count == 0) { return; }
        NodeInfo n = lv.SelectedItems[0].Tag as NodeInfo;
        if (n == null) { return; }
        if (!U.Confirm("把「直播 / 视频出口」固定为 " + n.Label + " 吗？\r\n这只会影响看视频/直播那条线，不动主出口。")) { return; }
        RunAsync("正在切换直播出口…", () => Api.Post("/api/select", "{\"group\":\"流媒体\",\"name\":" + J.Q(n.Name) + "}", 30000), r =>
        {
            if (r.IndexOf("\"ok\":true") < 0) { SetFoot("切换失败：" + ErrText(r), P.Err); }
            else { SetFoot("直播出口已切到 " + n.Label, P.Ok); }
        });
    }

    void SpeedOneFromSelection()
    {
        if (lv.SelectedItems.Count == 0) { return; }
        NodeInfo n = lv.SelectedItems[0].Tag as NodeInfo;
        if (n == null) { return; }
        RunAsync("正在测 " + n.Label + " 的速度（约 6 秒）…", () => Api.Get("/api/speed?name=" + Uri.EscapeDataString(n.Name)), r =>
        {
            if (r.IndexOf("\"error\"") >= 0) { SetFoot("测速失败：" + ErrText(r), P.Err); }
            else { SetFoot("测速完成", P.Ok); if (Tray != null) { Tray.Refresh(); } }
        });
    }

    static string FmtRate(double bps)
    {
        if (bps < 1024) { return bps.ToString("0") + " B/s"; }
        if (bps < 1048576) { return (bps / 1024).ToString("0.0") + " KB/s"; }
        return (bps / 1048576).ToString("0.00") + " MB/s";
    }

    void TickInfo()
    {
        // 连接页 / 规则页可见时自动刷新（各自内部有 detailBusy 防重叠）
        if (curPage == "cn" && Visible) { LoadConns(); }
        if (curPage == "ru" && Visible) { LoadRules(); }
        if (infoBusy || !Visible) { return; }
        infoBusy = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string line = ""; string ip = ""; string ct = "";
            try
            {
                Dictionary<string, object> d = J.Obj(Api.Get("/api/traffic"));
                line = "↓ " + FmtRate(J.D(d, "down", 0)) + "  ↑ " + FmtRate(J.D(d, "up", 0));
                ct = J.I(d, "conns", 0) + " 条";
            }
            catch (Exception) { }
            bool netOk = true;
            bool authFail = false;
            try { netOk = J.B(J.Obj(Api.Get("/api/net")), "ok"); }
            catch (Exception ex)
            {
                netOk = false;
                // 鉴权失败不是网络故障，别累积成"一键修好"
                authFail = ex != null && ex.Message != null && ex.Message.IndexOf("missing token") >= 0;
            }
            if (netOk) { netFail = 0; } else if (!authFail && !busyUi && !healing) { netFail++; }
            try
            {
                Dictionary<string, object> d = J.Obj(Api.Get("/api/ipinfo"));
                string c = J.S(d, "country"); string ci = J.S(d, "city"); string q = J.S(d, "query");
                if (q != "") { ip = q + " · " + GeoCn(c) + (ci == "" ? "" : " " + GeoCn(ci)); }
            }
            catch (Exception) { }
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (ip != "") { ipText = ip; }
                    if (line != "") { rateText = line; }
                    if (ct != "" && cvConn != null) { cvConn.Text = ct; }
                    if (!healing) { netBad = netFail >= 3; SyncProxyBtn(); }
                    UpdateSub();
                });
            }
            catch (Exception) { }
            infoBusy = false;
        });
    }

    static string GeoCn(string s)
    {
        if (string.IsNullOrEmpty(s)) { return ""; }
        string[,] m = new string[,] {
            { "Japan", "日本" }, { "Tokyo", "东京" }, { "Osaka", "大阪" },
            { "Singapore", "新加坡" }, { "United States", "美国" }, { "Republic of Korea", "韩国" },
            { "Korea", "韩国" }, { "Seoul", "首尔" }, { "Hong Kong", "香港" }, { "Taiwan", "台湾" },
            { "Germany", "德国" }, { "Netherlands", "荷兰" }, { "United Kingdom", "英国" }, { "Canada", "加拿大" }
        };
        for (int i = 0; i < m.GetLength(0); i++) { s = s.Replace(m[i, 0], m[i, 1]); }
        return s;
    }

    void UpdateSub()
    {
        string where = "";
        int k = ipText.IndexOf(" · ");
        if (k >= 0) { where = ipText.Substring(k + 3); }
        string t;
        if (netBad) { t = "⚠ 连不上外网，点上面的「一键修好」"; }
        else
        {
            t = "✅ 正常" + (where == "" ? "" : " · " + where);
            if (rateText != "") { t += " · " + rateText; }
            t += "（点此复制 IP）";
        }
        lSub.Text = t;
        lSub.ForeColor = netBad ? P.Err : P.Sub;
    }

    void CopyIp()
    {
        if (ipText == "") { SetFoot("还没读到出口 IP，稍等一下", P.Warn); return; }
        try { Clipboard.SetText(ipText); SetFoot("出口 IP 已复制：" + ipText, P.Ok); }
        catch (Exception) { }
    }

    void CheckStale()
    {
        if (busyUi)
        {
            double bs = (DateTime.Now - busyStart).TotalSeconds;
            SetFoot(busyLabel + "（已 " + (int)bs + " 秒，别关窗口）", P.Sub);
            return;
        }
        DateTime baseT = lastOk == DateTime.MinValue ? appStart : lastOk;
        double s = (DateTime.Now - baseT).TotalSeconds;
        if (s > 30)
        {
            netBad = true;
            SyncProxyBtn();
            if (!staleShown) { staleShown = true; SetFoot("后台已经 " + (int)s + " 秒没响应（右键托盘 → 重启后台）", P.Err); }
        }
        else if (staleShown) { staleShown = false; SetFoot("后台已恢复", P.Ok); }
    }

    void SetBtns(bool on)
    {
        foreach (Button b in opBtns) { if (b != null) { b.Enabled = on; } }
    }

    void TintButton(Button b, Color bg, Color fg)
    {
        b.BackColor = bg;
        b.ForeColor = fg;
        b.FlatAppearance.MouseOverBackColor = P.Mix(bg, Color.White, 0.10);
        b.FlatAppearance.MouseDownBackColor = P.Mix(bg, Color.Black, 0.14);
        b.Invalidate();
    }

    void SyncProxyBtn()
    {
        if (bProxy == null) { return; }
        if (netBad)
        {
            bProxy.Text = "一键修好";
            // 危险操作用深红底 + 白字（对比度 6.6:1），不用浅红底（仅 3.5:1）
            TintButton(bProxy, P.Danger, Color.White);
            bProxy.FlatAppearance.BorderSize = 0;
            return;
        }
        bool on = Data.ProxyOn;
        bProxy.Text = on ? "关闭代理" : "开启代理";
        // 语义：绿色实底 = 已生效；灰色描边 = 尚未生效。
        // 之前是反的（关闭时亮绿、开启时暗绿），用户会误以为已经在走代理。
        // 悬停/按下色是建按钮时按当时的底色算死的，换色后必须一起换，
        // 否则鼠标停在按钮上会一直是旧的灰色，看起来像没生效
        TintButton(bProxy, on ? P.Ok : P.Card2, on ? ColorTranslator.FromHtml("#08130c") : P.Text);
        bProxy.FlatAppearance.BorderSize = on ? 0 : 1;
        bProxy.FlatAppearance.BorderColor = P.Line;
    }

    void Heal()
    {
        if (healing) { return; }
        if (busyUi) { SetFoot("上一个操作还没结束，等它跑完再点「一键修好」", P.Warn); return; }
        healing = true;
        SyncProxyBtn();
        SetFoot("正在自动修，最多一两分钟，别关窗口…", P.Warn);
        RunAsync("正在自动修…", () => Api.Post("/api/heal", "{}", 180000), r =>
        {
            healing = false;
            if (r.IndexOf("\"ok\":true") < 0)
            {
                SetFoot("自动修没成功：" + ErrText(r) + "；点右上角「刷新」，或重启后台再试", P.Err);
                SyncProxyBtn();
                return;
            }
            netBad = false; netFail = 0;
            SyncProxyBtn(); UpdateSub();
            SetFoot("已修好，现在能上网了", P.Ok);
        }, delegate(string he)
        {
            healing = false;
            SyncProxyBtn();
            SetFoot("自动修出错了：" + he, P.Err);
        });
    }

    void ToggleTun(bool on)
    {
        RunAsync(on ? "正在开启 TUN 模式…" : "正在关闭 TUN 模式…",
            () => Api.Post("/api/tun", "{\"on\":" + (on ? "true" : "false") + "}", 180000),
            r =>
            {
                if (r.IndexOf("\"ok\":true") < 0) { SetFoot("TUN 切换失败：" + ErrText(r), P.Err); }
                else { SetFoot(on ? "TUN 已开启（内核已重启）" : "TUN 已关闭", P.Ok); }
            });
    }

    void ToggleProxy() { ToggleProxyTo(!Data.ProxyOn); }

    void ToggleProxyTo(bool on)
    {
        RunAsync(on ? "正在开启系统代理…" : "正在关闭系统代理…",
            () => Api.Post("/api/proxy", "{\"on\":" + (on ? "true" : "false") + "}", 40000),
            r => { if (r.IndexOf("\"ok\":true") < 0) { SetFoot("切换失败：" + ErrText(r), P.Err); } else { SetFoot(on ? "系统代理已开启" : "系统代理已关闭，全部直连", P.Ok); } });
    }

    void CycleMode()
    {
        string cur = Data.Mode;
        string next = cur == "rule" ? "global" : (cur == "global" ? "direct" : "rule");
        SetFoot("正在切换模式…", P.Sub);
        SetMode(next);
    }

    void SetMode(string m)
    {
        RunAsync("正在切换模式…", () => Api.Post("/api/mode", "{\"mode\":\"" + m + "\"}", 90000), r =>
        {
            if (r.IndexOf("\"ok\":true") < 0) { SetFoot("切换失败：" + ErrText(r), P.Err); }
            else { SetFoot("模式已切换：" + (m == "global" ? "全局代理" : (m == "direct" ? "直连不代理" : "规则分流")), P.Ok); }
        });
    }

    static string NamesJson(string key, List<string> names)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("{").Append(J.Q(key)).Append(":[");
        for (int i = 0; i < names.Count; i++) { if (i > 0) { sb.Append(","); } sb.Append(J.Q(names[i])); }
        sb.Append("]}");
        return sb.ToString();
    }

    void ApplySelected()
    {
        List<string> names = CheckedNames();
        if (names.Count == 0) { U.Info("至少要勾一个节点，否则没有出口可用。", true); return; }
        if (names.Count > 60) { U.Info("后台上限是 60 个节点，现在勾了 " + names.Count + " 个，请先取消一部分。", true); return; }
        string body = NamesJson("selected", names);
        string msg = "把这 " + names.Count + " 个节点设为加速池并立即生效吗？";
        if (!U.Confirm(msg)) { return; }
        RunAsync("正在应用配置…", () => Api.Post("/api/apply", body, 120000), r =>
        {
            if (r.IndexOf("\"ok\":true") < 0) { SetFoot("应用失败：" + ErrText(r), P.Err); U.Info("应用失败：\r\n" + ErrText(r), true); return; }
            // 服务端的节点数据（defaultOn、生效池）已经变了，这里必须标 dirty，
            // 否则窗口隐藏时走不到 RebuildNodes，用户之后打开「节点」页看到的还是旧数据。
            dirty = true;
            selEdited = false;
            SetFoot("配置已生效", P.Ok);
        });
    }

    void SpeedSelected()
    {
        List<string> names = CheckedNames();
        if (names.Count == 0) { U.Info("先勾选要测速的节点。", true); return; }
        if (names.Count > 60) { U.Info("后台上限是 60 个节点，现在勾了 " + names.Count + " 个，请先取消一部分。", true); return; }
        if (names.Count > 10)
        {
            if (!U.Confirm("勾了 " + names.Count + " 个，每个约 6 秒，全部测完约 " + (names.Count * 7) + " 秒。继续吗？")) { return; }
        }
        string body = NamesJson("names", names);
        int to = Math.Min(600000, 15000 + names.Count * 8000);
        RunAsync("正在测速（" + names.Count + " 个，约 " + (names.Count * 7) + " 秒）…", () => Api.Post("/api/speedbatch", body, to), r =>
        {
            if (r.IndexOf("results") < 0) { SetFoot("测速失败：" + ErrText(r), P.Err); return; }
            SetFoot("测速完成", P.Ok);
        });
    }

    void AutoPick()
    {
        RunAsync("正在自动择优（先测延迟，再给候选测速）…", () => Api.Post("/api/autopick", "{\"count\":6}", 600000), r =>
        {
            if (r.IndexOf("\"ok\":true") < 0) { SetFoot("自动择优失败：" + ErrText(r), P.Err); return; }
            // 同 ApplySelected：择优改了池子，要标 dirty 让节点页下次重建。
            dirty = true;
            selEdited = false;
            string picked = PickList(r);
            SetFoot("自动择优完成，已生效：" + picked, P.Ok);
        });
    }

    void FillSpeed()
    {
        RunAsync("正在把没测过速度的节点排进后台队列…", () => Api.Post("/api/speedfill", "{}", 30000), r =>
        {
            if (r.IndexOf("\"ok\":true") < 0) { SetFoot("补测没能开始：" + ErrText(r), P.Err); return; }
            Dictionary<string, object> d = J.Obj(r);
            if (J.I(d, "total", -1) == 0) { SetFoot("能连的节点都已经有速度数据了", P.Ok); return; }
            SetFoot("补测已在后台开始，节点表的「速度」会逐个填上", P.Ok);
            if (Tray != null) { Tray.Refresh(); }
        });
    }

    static string PickList(string json)
    {
        Dictionary<string, object> d = J.Obj(json);
        List<object> p = J.L(d, "picked");
        StringBuilder sb = new StringBuilder();
        foreach (object x in p) { if (sb.Length > 0) { sb.Append("、"); } sb.Append(Convert.ToString(x)); }
        return sb.Length == 0 ? "(无)" : sb.ToString();
    }

    void TestAll()
    {
        RunAsync("正在测当前池的延迟…", () => Api.Post("/api/testall", "{}", 180000), r =>
        {
            if (r.IndexOf("\"ok\":true") < 0) { SetFoot("测延迟失败：" + ErrText(r), P.Err); }
            else { SetFoot("延迟测试完成", P.Ok); }
        });
    }

    public void SyncSettings()
    {
        suppress = true;
        try
        {
            ckProxy.Checked = Data.ProxyOn;
            rbRule.Checked = Data.Mode == "rule";
            rbGlobal.Checked = Data.Mode == "global";
            rbDirect.Checked = Data.Mode == "direct";
        }
        finally { suppress = false; }
        LoadSubInfo();
    }

    void LoadSubInfo()
    {
        if (lSubInfo == null) { return; }
        ThreadPool.QueueUserWorkItem(delegate(object st)
        {
            string txt = "订阅状态读取失败";
            Color col = P.Sub;
            try
            {
                Dictionary<string, object> d = J.Obj(Api.Get("/api/sub"));
                int cnt = J.I(d, "count", 0);
                long upd = (long)J.D(d, "updated", 0);
                Dictionary<string, object> inf = d.ContainsKey("info") ? d["info"] as Dictionary<string, object> : null;
                string usage = "";
                if (inf != null)
                {
                    double total = J.D(inf, "total", 0), used = J.D(inf, "download", 0) + J.D(inf, "upload", 0), exp = J.D(inf, "expire", 0);
                    if (total > 0) { usage = " · 流量 " + Gb(used) + " / " + Gb(total); }
                    // 必须标明 Utc：不带 Kind 的 DateTime 被 ToLocalTime() 当成本地时间处理，
                    // 到期日会按本地时区偏移算错（SubText 里那份是对的）。
                    if (exp > 0) { usage += " · 到期 " + new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(exp).ToLocalTime().ToString("yyyy-MM-dd"); }
                }
                if (J.B(d, "hasUrl"))
                {
                    txt = "已保存 " + J.S(d, "url") + (upd > 0 ? ("，更新于 " + AgeText(upd)) : "") + " · 当前 " + cnt + " 个节点" + usage;
                }
                else { txt = "还没设置订阅，现在这 " + cnt + " 个节点是之前导入的"; }
            }
            catch (Exception ex) { txt = "订阅状态读取失败：" + ex.Message; col = P.Warn; }
            try { BeginInvoke((MethodInvoker)delegate { if (lSubInfo != null) { lSubInfo.Text = txt; lSubInfo.ForeColor = col; } }); }
            catch (Exception) { }
        });
    }

    static string Gb(double b) { return (b / 1073741824.0).ToString("0.0") + "GB"; }

    void SaveSub()
    {
        if (tbSub == null) { return; }
        string u = tbSub.Text.Trim();
        if (u == "") { SetFoot("先把订阅链接粘到框里（机场后台复制的那条）", P.Warn); tbSub.Focus(); return; }
        if (u.IndexOf("http://") != 0 && u.IndexOf("https://") != 0) { SetFoot("链接要以 http:// 或 https:// 开头", P.Warn); return; }
        RunAsync("正在下载订阅并测试节点…", () => Api.Post("/api/sub", "{\"url\":" + J.Q(u) + "}", 240000), r =>
        {
            Dictionary<string, object> d = null;
            try { d = J.Obj(r); } catch (Exception) { }
            if (d == null || !J.B(d, "ok"))
            {
                SetFoot("更新失败：" + ErrText(r), P.Err);
                return;
            }
            int total = J.I(d, "total", 0), selN = J.I(d, "selected", 0);
            string types = "";
            Dictionary<string, object> bt = d.ContainsKey("byType") ? d["byType"] as Dictionary<string, object> : null;
            if (bt != null) { foreach (KeyValuePair<string, object> kv in bt) { types += (types == "" ? "" : " / ") + kv.Key + " " + Convert.ToString(kv.Value); } }
            tbSub.Text = "";
            SetFoot("更新成功：" + total + " 个节点" + (types != "" ? "（" + types + "）" : "") + "，已选 " + selN + " 个进池", P.Ok);
            dirty = true;
            LoadSubInfo();
        });
    }

    void RunAsync(string label, Func<string> work, Action<string> done)
    {
        RunAsync(label, work, done, null);
    }

    void RunAsync(string label, Func<string> work, Action<string> done, Action<string> fail)
    {
        if (busyUi) { SetFoot("上一个操作还没结束…", P.Warn); return; }
        busyUi = true;
        busyStart = DateTime.Now;
        busyLabel = label;
        SetBtns(false);
        SetFoot(label + "（已 0 秒，别关窗口）", P.Sub);
        ThreadPool.QueueUserWorkItem(delegate(object state)
        {
            string r = "";
            string err = "";
            try { r = work(); }
            catch (Exception ex) { err = ex.Message; }
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    busyUi = false;
                    busyStart = DateTime.MinValue;
                    SetBtns(true);
                    if (err != "")
                    {
                        SetFoot("出错：" + err, P.Err);
                        if (fail != null) { try { fail(err); } catch (Exception e3) { SetFoot("处理结果出错：" + e3.Message, P.Err); } }
                    }
                    else { try { done(r); } catch (Exception e2) { SetFoot("处理结果出错：" + e2.Message, P.Err); } }
                    if (Tray != null) { Tray.Refresh(); }
                });
            }
            catch (Exception)
            {
                busyUi = false;
                try { SetBtns(true); SetFoot("界面线程异常，按钮已复位", P.Warn); } catch (Exception) { }
            }
        });
    }

    static string ErrText(string r)
    {
        try
        {
            Dictionary<string, object> d = J.Obj(r);
            string e = J.S(d, "error");
            if (e == "busy") { return "后台正在跑别的任务（测速/择优），等它结束再试。"; }
            if (e != "") { return e; }
        }
        catch (Exception) { }
        if (r != null && r.Length > 160) { return r.Substring(0, 160); }
        return r == null ? "" : r;
    }

    public void SetFoot(string text, Color c)
    {
        if (lFoot == null) { return; }
        lFoot.Text = text;
        lFoot.ForeColor = c;
    }

    public void Flash()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(url); } catch (Exception ex) { SetFoot("打开失败：" + ex.Message, P.Err); }
    }
    void OpenPath(string p)
    {
        try { System.Diagnostics.Process.Start(p); } catch (Exception ex) { SetFoot("打开失败：" + ex.Message, P.Err); }
    }
}

class LvCmp : IComparer
{
    int col; bool desc;
    public LvCmp(int c, bool d) { col = c; desc = d; }
    public int Compare(object a, object b)
    {
        ListViewItem x = (ListViewItem)a; ListViewItem y = (ListViewItem)b;
        NodeInfo nx = x.Tag as NodeInfo; NodeInfo ny = y.Tag as NodeInfo;
        int r = 0;
        if (nx == null || ny == null) { r = string.Compare(x.Text, y.Text); }
        else if (col == 0) { r = string.Compare(nx.Label, ny.Label); }
        else if (col == 1) { r = CmpNum(nx.HasDelay, nx.Delay, ny.HasDelay, ny.Delay); }
        else if (col == 2) { r = CmpNum(nx.HasMbps, nx.Mbps, ny.HasMbps, ny.Mbps); }
        else if (col == 3)
        {
            // 第 3 列显示的是「用途」（上网 / 直播 / —），原来却按 Entry（入口类型）排，顺序完全对不上。
            // 没在用的节点一律沉到最后。
            string sx = Sub(x, 3), sy = Sub(y, 3);
            bool ex = sx == "" || sx == "—", ey = sy == "" || sy == "—";
            if (ex != ey) { r = ex ? 1 : -1; }
            else { r = string.Compare(sx, sy); }
        }
        else { r = nx.Score().CompareTo(ny.Score()); }
        return desc ? -r : r;
    }
    static string Sub(ListViewItem it, int i) { return it.SubItems.Count > i ? it.SubItems[i].Text : ""; }
    static int CmpNum(bool hx, double vx, bool hy, double vy)
    {
        if (!hx && !hy) { return 0; }
        if (!hx) { return 1; }
        if (!hy) { return -1; }
        return vx.CompareTo(vy);
    }
}

// 双缓冲的 ListView：避免鼠标悬停/滚动时出现残留、文字缺失
class Lvx : ListView
{
    public Lvx()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        UpdateStyles();
    }
}