// ============================================================
//  快贴 KuaiTie v3 — 本地剪贴板历史（文本 + 图片）
//  界面与交互照抄 macOS Buffer（github.com/samirpatil2000/Buffer）：
//    顶部融合搜索栏(品牌|搜索|#标签|计数|齿轮) / 类型过滤芯片 /
//    左列表(单行紧凑) + 右详情(徽标头部+图标工具条+等宽预览+标签栏) /
//    底部动作栏(导航+快捷键+黑色粘贴按钮) / 多选紫色高亮 / 行内删除确认
//  纯本地、无联网、单文件。编译见 compile.ps1（csc /codepage:65001）
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace KuaiTie
{
    // ---------------- Win32 ----------------
    static class Native
    {
        public const int WM_HOTKEY = 0x0312;
        public const int WM_CLIPBOARDUPDATE = 0x031D;

        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern int SendInput(int n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wp, string lp);
        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        public const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2;

        public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4;
        public const uint VK_V = 0x56, VK_F9 = 0x78, VK_CONTROL = 0x11, VK_F1 = 0x70;

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public int type; public InputUnion u; }

        public static void SendCtrlV()
        {
            var downs = new INPUT[4];
            down(ref downs[0], VK_CONTROL); down(ref downs[1], VK_V);
            up(ref downs[2], VK_CONTROL);   up(ref downs[3], VK_V);
            SendInput(downs.Length, downs, Marshal.SizeOf(typeof(INPUT)));
        }
        static void down(ref INPUT i, uint vk) { i.type = 1; i.u.ki.wVk = (ushort)vk; i.u.ki.dwFlags = 0; }
        static void up(ref INPUT i, uint vk)   { i.type = 1; i.u.ki.wVk = (ushort)vk; i.u.ki.dwFlags = 2; }

        public static string KeyName(uint mod, uint vk)
        {
            StringBuilder sb = new StringBuilder();
            if ((mod & MOD_CONTROL) != 0) sb.Append("Ctrl+");
            if ((mod & MOD_ALT) != 0) sb.Append("Alt+");
            if ((mod & MOD_SHIFT) != 0) sb.Append("Shift+");
            if (vk >= 0x70 && vk <= 0x87) sb.Append("F" + (vk - 0x6F));
            else if (vk >= 'A' && vk <= 'Z' || vk >= '0' && vk <= '9') sb.Append((char)vk);
            else
            {
                switch ((Keys)vk)
                {
                    case Keys.Oem3: sb.Append("`"); break;
                    case Keys.Oemcomma: sb.Append(","); break;
                    case Keys.OemPeriod: sb.Append("."); break;
                    case Keys.OemQuestion: sb.Append("/"); break;
                    case Keys.Space: sb.Append("Space"); break;
                    default: sb.Append("键" + vk); break;
                }
            }
            return sb.ToString();
        }
    }

    // ---------------- 输入法状态 ----------------
    static class ImeCheck
    {
        [DllImport("imm32.dll")] static extern IntPtr ImmGetContext(IntPtr h);
        [DllImport("imm32.dll")] static extern bool ImmReleaseContext(IntPtr h, IntPtr c);
        [DllImport("imm32.dll", CharSet = CharSet.Unicode)]
        static extern int ImmGetCompositionString(IntPtr c, int id, byte[] buf, int len);
        const int GCS_COMPSTR = 0x800;

        public static bool IsComposing(Control ctl)
        {
            try
            {
                IntPtr imc = ImmGetContext(ctl.Handle);
                if (imc == IntPtr.Zero) return false;
                try { return ImmGetCompositionString(imc, GCS_COMPSTR, null, 0) > 0; }
                finally { ImmReleaseContext(ctl.Handle, imc); }
            }
            catch { return false; }
        }
    }

    // ---------------- 设置 ----------------
    public class KuaiSettings
    {
        public uint hkMod { get; set; }
        public uint hkVk { get; set; }
        public int cap { get; set; }
        public int minLen { get; set; }
        public KuaiSettings() { hkMod = 0; hkVk = 0; cap = 1000; minLen = 1; }
    }

    // ---------------- 数据模型 ----------------
    public class ClipItem
    {
        public string t { get; set; }
        public string x { get; set; }
        public string f { get; set; }
        public int w { get; set; }
        public int h { get; set; }
        public long ts { get; set; }
        public bool p { get; set; }
        public bool b { get; set; }
        public List<string> g { get; set; }
        [ScriptIgnore] public string preview;
        [ScriptIgnore] public long bytes;
        [ScriptIgnore] public bool HasTags { get { return g != null && g.Count > 0; } }
    }

    // ---------------- 存储层 ----------------
    public class ClipStore
    {
        public List<ClipItem> Items = new List<ClipItem>();
        string dataDir, jsonPath;
        JavaScriptSerializer ser = new JavaScriptSerializer();
        public KuaiSettings cfg;

        public ClipStore(KuaiSettings settings)
        {
            ser.MaxJsonLength = 64 * 1024 * 1024;
            cfg = settings;
            dataDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
            Directory.CreateDirectory(dataDir);
            jsonPath = Path.Combine(dataDir, "history.json");
            Load();
        }

        public string DataDir { get { return dataDir; } }
        public string ImgPath(string f) { return Path.Combine(dataDir, f); }

        void Load()
        {
            try
            {
                if (!File.Exists(jsonPath)) return;
                var list = ser.Deserialize<List<ClipItem>>(File.ReadAllText(jsonPath, System.Text.Encoding.UTF8));
                if (list == null) return;
                foreach (var it in list)
                {
                    if (it == null || it.t != "txt" && it.t != "img") continue;
                    if (it.t == "img" && !File.Exists(ImgPath(it.f))) continue;
                    if (it.g == null) it.g = new List<string>();
                    Prep(it);
                    Items.Add(it);
                }
                SortAll();
            }
            catch { }
        }

        public void Save()
        {
            try
            {
                var tmp = jsonPath + ".tmp";
                File.WriteAllText(tmp, ser.Serialize(Items), System.Text.Encoding.UTF8);
                if (File.Exists(jsonPath)) File.Delete(jsonPath);
                File.Move(tmp, jsonPath);
            }
            catch { }
        }

        public void SortAll()
        {
            var pinned = new List<ClipItem>();
            var normal = new List<ClipItem>();
            foreach (var i in Items) (i.p ? pinned : normal).Add(i);
            pinned.Sort((a, b) => b.ts.CompareTo(a.ts));
            normal.Sort((a, b) => b.ts.CompareTo(a.ts));
            Items = pinned;
            Items.AddRange(normal);
        }

        public int PinnedCount()
        {
            int k = 0;
            while (k < Items.Count && Items[k].p) k++;
            return k;
        }

        void Prep(ClipItem it)
        {
            if (it.t == "img")
            {
                it.preview = "图片 " + it.w + "×" + it.h;
                try { FileInfo fi = new FileInfo(ImgPath(it.f)); it.bytes = fi.Length; } catch { }
            }
            else
            {
                string s = it.x ?? "";
                StringBuilder sb = new StringBuilder();
                int n = 0;
                foreach (char c in s)
                {
                    if (c == '\r' || c == '\n' || c == '\t') sb.Append(' ');
                    else sb.Append(c);
                    if (++n >= 160) { sb.Append("…"); break; }
                }
                it.preview = sb.ToString();
            }
        }

        public ClipItem Capture()
        {
            string text = null;
            Image img = null;
            try
            {
                if (Clipboard.ContainsText()) text = Clipboard.GetText();
                else if (Clipboard.ContainsImage()) img = Clipboard.GetImage();
            }
            catch { return null; }

            if (img != null)
            {
                using (img) { try { return AddImage(new Bitmap(img)); } catch { return null; } }
            }
            if (string.IsNullOrEmpty(text)) return null;
            if (text.Trim().Length == 0) return null;
            if (text.Trim().Length < Math.Max(1, cfg.minLen)) return null;
            if (text.Length > 1000000) text = text.Substring(0, 1000000);
            return AddText(text);
        }

        public ClipItem AddText(string s)
        {
            ClipItem hit = null;
            for (int i = 0; i < Items.Count; i++)
                if (Items[i].t == "txt" && Items[i].x == s) { hit = Items[i]; break; }
            if (hit != null)
            {
                if (Items.Count > 0 && ReferenceEquals(Items[0], hit) && !hit.p) return null;
                hit.ts = Now();
                SortAll();
                Save();
                return hit;
            }
            ClipItem it = new ClipItem { t = "txt", x = s, ts = Now(), g = new List<string>() };
            Prep(it);
            Items.Insert(PinnedCount(), it);
            Trim();
            Save();
            return it;
        }

        public ClipItem AddImage(Bitmap bmp)
        {
            if (Items.Count > 0 && Items[0].t == "img" && !Items[0].p && Items[0].w == bmp.Width && Items[0].h == bmp.Height)
            {
                try
                {
                    byte[] a = File.ReadAllBytes(ImgPath(Items[0].f));
                    using (MemoryStream ms = new MemoryStream())
                    {
                        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                        byte[] b = ms.ToArray();
                        if (a.Length == b.Length)
                        {
                            bool same = true;
                            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) { same = false; break; }
                            if (same) { Items[0].ts = Now(); Save(); return Items[0]; }
                        }
                    }
                }
                catch { }
            }

            ClipItem it = new ClipItem { t = "img", w = bmp.Width, h = bmp.Height, ts = Now(), g = new List<string>() };
            it.f = "img_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png";
            try { bmp.Save(ImgPath(it.f), System.Drawing.Imaging.ImageFormat.Png); }
            catch { return null; }
            Prep(it);
            Items.Insert(PinnedCount(), it);
            Trim();
            Save();
            return it;
        }

        public void PutToClipboard(ClipItem it)
        {
            try
            {
                if (it.t == "img")
                {
                    using (FileStream fs = File.OpenRead(ImgPath(it.f)))
                    using (Image src = Image.FromStream(fs))
                    {
                        Bitmap copy = new Bitmap(src);
                        Clipboard.SetImage(copy);
                        copy.Dispose();
                    }
                }
                else Clipboard.SetText(it.x);
            }
            catch { }
        }

        public void BringToFront(ClipItem it) { it.ts = Now(); SortAll(); Save(); }
        public void TogglePin(ClipItem it) { it.p = !it.p; SortAll(); Save(); }
        public void ToggleBookmark(ClipItem it) { it.b = !it.b; Save(); }
        public void Delete(ClipItem it)
        {
            if (it == null) return;
            Items.Remove(it);
            if (it.t == "img") { try { File.Delete(ImgPath(it.f)); } catch { } }
            Save();
        }

        public void ClearAll()
        {
            foreach (var it in Items)
                if (it.t == "img") { try { File.Delete(ImgPath(it.f)); } catch { } }
            Items.Clear();
            Save();
        }

        void Trim()
        {
            if (cfg.cap <= 0) return;
            int unpinned = Items.Count - PinnedCount();
            while (unpinned > cfg.cap)
            {
                var last = Items[Items.Count - 1];
                Items.RemoveAt(Items.Count - 1);
                if (last.t == "img") { try { File.Delete(ImgPath(last.f)); } catch { } }
                unpinned--;
            }
        }

        static long Now() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds; }
    }

    // ---------------- 公用 ----------------
    static class Ui
    {
        public static Bitmap LoadNoLock(string path)
        {
            try
            {
                using (var ms = new MemoryStream(File.ReadAllBytes(path)))
                using (var t = new Bitmap(ms)) return new Bitmap(t);
            }
            catch { return null; }
        }

        public static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = Math.Max(1, rad * 2);
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void DrawStar(Graphics g, Rectangle r, Color c)
        {
            PointF[] pts = new PointF[10];
            double cx = r.Left + r.Width / 2.0, cy = r.Top + r.Height / 2.0;
            double R = Math.Min(r.Width, r.Height) / 2.0, r2 = R * 0.42;
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5;
                double rad = (i % 2 == 0) ? R : r2;
                pts[i] = new PointF((float)(cx + Math.Cos(a) * rad), (float)(cy + Math.Sin(a) * rad));
            }
            using (var br = new SolidBrush(c)) g.FillPolygon(br, pts);
        }

        public static Color Mix(Color a, Color b, double bWeight)
        {
            double w = Math.Max(0.0, Math.Min(1.0, bWeight));
            return Color.FromArgb(
                (int)(a.R * (1 - w) + b.R * w),
                (int)(a.G * (1 - w) + b.G * w),
                (int)(a.B * (1 - w) + b.B * w));
        }

        public static string TimeAgo(long ts)
        {
            if (ts <= 0) return "";
            var t = new DateTime(1970, 1, 1).AddSeconds(ts).ToLocalTime();
            var d = DateTime.Now - t;
            if (d.TotalSeconds < 60) return "刚刚";
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + " 分钟前";
            if (d.TotalHours < 24) return (int)d.TotalHours + " 小时前";
            if (d.TotalDays < 2) return "昨天 " + t.ToString("HH:mm");
            if (t.Year == DateTime.Now.Year) return t.ToString("MM-dd HH:mm");
            return t.ToString("yyyy-MM-dd");
        }
        public static string FullTime(long ts)
        {
            if (ts <= 0) return "";
            return new DateTime(1970, 1, 1).AddSeconds(ts).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        }
        public static string Kb(long b)
        {
            if (b <= 0) return "";
            if (b < 1024) return b + " B";
            if (b < 1024 * 1024) return (b / 1024) + " KB";
            return string.Format("{0:0.0} MB", b / 1024.0 / 1024.0);
        }
    }

    // ---------------- 扁平文字按钮 ----------------
    class LblBtn : Label
    {
        public bool Accent, Danger, Dark, Ghost;
        public int Radius = 5;
        bool hovering;
        public LblBtn(string text, Font font, EventHandler onClick)
        {
            Text = text;
            Font = font;
            AutoSize = true;
            Padding = new Padding(8, 4, 8, 4);
            Cursor = Cursors.Hand;
            TextAlign = ContentAlignment.MiddleCenter;
            BackColor = Color.Transparent;
            Click += onClick;
            MouseEnter += delegate { hovering = true; Invalidate(); };
            MouseLeave += delegate { hovering = false; Invalidate(); };
        }
        Color Bg()
        {
            if (Dark) return hovering ? Color.FromArgb(20, 26, 34) : Color.FromArgb(38, 44, 52);
            if (Accent) return hovering ? Color.FromArgb(40, 100, 220) : Color.FromArgb(52, 120, 246);
            if (Danger) return hovering ? Color.FromArgb(255, 218, 218) : Color.FromArgb(255, 235, 235);
            if (Ghost) return hovering ? Color.FromArgb(0, 0, 0, 22) : Color.Transparent;
            return hovering ? Color.FromArgb(0, 0, 0, 20) : Color.FromArgb(0, 0, 0, 10);
        }
        Color Fg()
        {
            if (Dark || Accent) return Color.White;
            if (Danger) return Color.FromArgb(220, 60, 60);
            return hovering ? Color.FromArgb(31, 35, 41) : Color.FromArgb(96, 104, 118);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var p = Ui.Round(r, Math.Max(1, Radius)))
            using (var br = new SolidBrush(Bg())) { e.Graphics.FillPath(br, p); }
            TextRenderer.DrawText(e.Graphics, Text, Font, r, Fg(),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    // ---------------- 小圆角芯片（可选中） ----------------
    class Chip : Label
    {
        public bool On;
        public string Key;
        public Color OnColor = Color.Empty; // 选中色（默认蓝，收藏芯片用金色）
        public Color CustomColor = Color.Empty;
        bool hovering;
        public event EventHandler Tapped;
        public Chip(string text, string key, Font font)
        {
            Text = text; Key = key; Font = font;
            AutoSize = true;
            Padding = new Padding(9, 4, 9, 4);
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            Click += delegate { if (Tapped != null) Tapped(this, EventArgs.Empty); };
            MouseEnter += delegate { hovering = true; Invalidate(); };
            MouseLeave += delegate { hovering = false; Invalidate(); };
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color bg, fg;
            if (On)
            {
                bg = OnColor != Color.Empty ? OnColor : Color.FromArgb(52, 120, 246); fg = Color.White;
            }
            else
            {
                bg = hovering ? Color.FromArgb(0, 0, 0, 22) : Color.FromArgb(0, 0, 0, 16); fg = Color.FromArgb(110, 118, 130);
            }
            using (var p = Ui.Round(r, 6))
            using (var br = new SolidBrush(bg)) { e.Graphics.FillPath(br, p); }
            if (CustomColor != Color.Empty)
                using (var pen = new Pen(Color.FromArgb(60, CustomColor)))
                    using (var p = Ui.Round(r, 6)) e.Graphics.DrawPath(pen, p);
            TextRenderer.DrawText(e.Graphics, Text, Font, r, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    // ---------------- 图片画布：滚轮缩放 / 拖动 / 双击复位 ----------------
    class ImageCanvas : Control
    {
        Bitmap img;
        double zoom = 1;
        Point offset = Point.Empty;
        bool dragging = false;
        Point lastDrag;
        public bool FitMode = true;

        public ImageCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserMouse, true);
            BackColor = Color.White;
        }

        public void SetImage(Bitmap b)
        {
            if (img != null) { var old = img; img = null; old.Dispose(); }
            img = b;
            FitMode = true;
            offset = Point.Empty;
            Invalidate();
        }
        public void ClearImage() { SetImage(null); }

        double FitZoom()
        {
            if (img == null || Width < 10 || Height < 10) return 1;
            return Math.Min((double)(Width - 24) / img.Width, (double)(Height - 24) / img.Height);
        }
        double CurZoom() { return FitMode ? FitZoom() : zoom; }

        void ZoomAt(double factor, Point anchor)
        {
            double old = CurZoom();
            zoom = Math.Max(0.02, Math.Min(32, old * factor));
            FitMode = false;
            double k = zoom / old;
            int cx = Width / 2, cy = Height / 2;
            offset = new Point(
                (int)((offset.X + anchor.X - cx) * k - (anchor.X - cx)),
                (int)((offset.Y + anchor.Y - cy) * k - (anchor.Y - cy)));
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ZoomAt(e.Delta > 0 ? 1.15 : 1 / 1.15, e.Location);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) { dragging = true; lastDrag = e.Location; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                offset = new Point(offset.X + e.X - lastDrag.X, offset.Y + e.Y - lastDrag.Y);
                lastDrag = e.Location;
                Invalidate();
            }
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragging = false; }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (FitMode) { zoom = 1.0; FitMode = false; }
            else { FitMode = true; offset = Point.Empty; }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(BackColor);
            if (img == null) return;
            double z = CurZoom();
            int w = Math.Max(1, (int)(img.Width * z)), h = Math.Max(1, (int)(img.Height * z));
            int x = (Width - w) / 2 + offset.X, y = (Height - h) / 2 + offset.Y;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(img, x, y, w, h);
            using (var pen = new Pen(Color.FromArgb(226, 228, 234))) g.DrawRectangle(pen, x, y, w - 1, h - 1);
            string tag = img.Width + "×" + img.Height + " · " + (int)Math.Round(z * 100) + "%" + (FitMode ? "" : "（双击复位）");
            var sz = TextRenderer.MeasureText(tag, Font);
            var br = new Rectangle(Width - sz.Width - 18, Height - sz.Height - 14, sz.Width + 12, sz.Height + 6);
            using (var bb = new SolidBrush(Color.FromArgb(20, 26, 34)))
            using (var p = Ui.Round(br, br.Height / 2 - 1)) { g.FillPath(bb, p); }
            TextRenderer.DrawText(g, tag, Font, br, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    // ---------------- 隐藏监听窗口 ----------------
    class ListenerForm : Form
    {
        public Action OnHotKey;
        public Action OnClipboardChange;
        System.Windows.Forms.Timer defer = new System.Windows.Forms.Timer();
        int suppressCount = 0;

        public ListenerForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            defer.Interval = 150;
            defer.Tick += delegate { defer.Stop(); if (OnClipboardChange != null) OnClipboardChange(); };
            var dummy = Handle;
        }
        public void SuppressOnce() { suppressCount++; }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.AddClipboardFormatListener(Handle);
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            Native.RemoveClipboardFormatListener(Handle);
            base.OnHandleDestroyed(e);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_CLIPBOARDUPDATE)
            {
                if (suppressCount > 0) suppressCount--;
                else { defer.Stop(); defer.Start(); }
            }
            else if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == 1)
            {
                if (OnHotKey != null) OnHotKey();
            }
            base.WndProc(ref m);
        }
    }

    // ================================================================
    //  主弹窗 —— 布局照抄 Buffer HistoryWindow：
    //  [搜索栏: 品牌|搜索框|#标签芯片|计数|齿轮]
    //  [过滤芯片: 全部/文本/图片]
    //  [分割线]
    //  [左列表 | 右详情]
    //  [分割线]
    //  [底栏: ↑↓ | 快捷键 | 状态 … 黑色粘贴按钮]
    // ================================================================
    class PopupForm : Form
    {
        AppCtx app;
        ClipStore store;
        float S = 1f, zoom = 1f;

        // 顶栏
        Panel topBar, searchField;
        PictureBox brandIcon;
        Label brandName, countLbl, clearBtn;
        Panel brandSep, magIcon;
        TextBox search;
        int topBarH, chipRowH, bottomBarH;

        // 过滤芯片
        Panel chipRow;
        Chip chipAll, chipTxt, chipImg, chipStar;
        string kindFilter = "all";   // all | txt | img | star(收藏)

        // 列表
        ListView list;
        Panel listDivider;
        int hoverIdx = -1;
        bool refreshing = false;
        Dictionary<string, Bitmap> thumbCache = new Dictionary<string, Bitmap>();
        List<string> thumbOrder = new List<string>();
        Font fRow, fSmall;

        // 详情
        Panel detail, detailHead, contentWrap, actionBarWrap;
        FlowLayoutPanel actionBar;
        Label typeBadge, sizeLbl;
        LblBtn aPaste, aCopy, aPin, aStar, aEdit, aSave, aDel;
        RichTextBox pvText;
        ImageCanvas pvCanvas;
        TextBox editor;
        Label pvEmpty;
        bool editing = false;
        ClipItem cur;

        // 多选摘要（Buffer：详情区显示统计+行内删除确认）
        Panel multiSummary;
        Label msCount, msTypes;
        LblBtn msDelArm, msDelYes, msDelNo;
        bool deleteArmed = false;

        // 底栏
        Panel bottomBar;
        LblBtn navUp, navDown;
        Label contextLbl;
        DateTime shownAt = DateTime.MinValue;

        public PopupForm(AppCtx owner, ClipStore st)
        {
            app = owner; store = st;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Icon = AppCtx.AppIcon;

            using (Graphics g = CreateGraphics()) S = g.DpiX / 96f;
            fRow = new Font("Microsoft YaHei UI", 9.75f);
            fSmall = new Font("Microsoft YaHei UI", 8.25f);

            BackColor = Color.FromArgb(240, 241, 243);
            topBarH = (int)(46 * S);
            chipRowH = (int)(32 * S);
            bottomBarH = (int)(48 * S);
            Size = new Size((int)(800 * S), (int)(560 * S));
            KeyPreview = true;

            BuildUi();
        }

        void BuildUi()
        {
            // ---------- 顶部搜索栏（Buffer searchBar） ----------
            topBar = new Panel();
            topBar.BackColor = Color.White;
            topBar.Dock = DockStyle.Top;
            topBar.Height = topBarH;
            topBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(0, 0, 0, 38)))
                    e.Graphics.DrawLine(pen, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
            };
            Controls.Add(topBar);

            brandIcon = new PictureBox();
            brandIcon.Size = new Size((int)(18 * S), (int)(18 * S));
            brandIcon.Location = new Point((int)(14 * S), (topBarH - (int)(18 * S)) / 2);
            brandIcon.SizeMode = PictureBoxSizeMode.Zoom;
            try { brandIcon.Image = AppCtx.AppIcon.ToBitmap(); } catch { }
            topBar.Controls.Add(brandIcon);

            brandName = new Label();
            brandName.Text = "快贴";
            brandName.Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            brandName.ForeColor = Color.FromArgb(31, 35, 41);
            brandName.AutoSize = true;
            brandName.Location = new Point(brandIcon.Right + (int)(6 * S), (topBarH - (int)(20 * S)) / 2);
            topBar.Controls.Add(brandName);

            brandSep = new Panel();
            brandSep.BackColor = Color.FromArgb(0, 0, 0, 30);
            brandSep.Size = new Size(1, (int)(14 * S));
            brandSep.Location = new Point(brandName.Right + (int)(8 * S), (topBarH - (int)(14 * S)) / 2);
            topBar.Controls.Add(brandSep);

            // 搜索框（圆角浅灰，内嵌放大镜 + 文本 + #标签芯片 + 清除）
            searchField = new Panel();
            searchField.Height = (int)(28 * S);
            searchField.BackColor = Color.White;
            searchField.Paint += delegate(object s, PaintEventArgs e)
            {
                var r = new Rectangle(0, 0, searchField.Width - 1, searchField.Height - 1);
                using (var p = Ui.Round(r, 6))
                using (var fill = new SolidBrush(Color.FromArgb(0, 0, 0, 16)))
                using (var pen = new Pen(Color.FromArgb(0, 0, 0, 26)))
                {
                    e.Graphics.FillPath(fill, p);
                    e.Graphics.DrawPath(pen, p);
                }
            };
            topBar.Controls.Add(searchField);

            magIcon = new Panel();
            magIcon.Size = new Size((int)(14 * S), (int)(14 * S));
            magIcon.BackColor = Color.Transparent;
            magIcon.Paint += delegate(object s, PaintEventArgs e)
            {
                var g = e.Graphics;
                using (var pen = new Pen(Color.FromArgb(140, 146, 158), Math.Max(1.5f, 1.5f * S)))
                {
                    var c = new Rectangle(0, 0, (int)(8 * S), (int)(8 * S));
                    g.DrawEllipse(pen, c);
                    g.DrawLine(pen, c.Right - 1, c.Bottom, magIcon.Width - 1, magIcon.Height - 1);
                }
            };
            searchField.Controls.Add(magIcon);

            search = new TextBox();
            search.BorderStyle = BorderStyle.None;
            search.Font = new Font("Microsoft YaHei UI", 10f);
            search.BackColor = Color.White;
            search.TextChanged += delegate { OnSearchChanged(); };
            search.KeyDown += Search_KeyDown;
            search.GotFocus += delegate { searchField.Invalidate(); };
            searchField.Controls.Add(search);

            clearBtn = new Label();
            clearBtn.Text = "✕";
            clearBtn.Font = fSmall;
            clearBtn.ForeColor = Color.FromArgb(140, 146, 158);
            clearBtn.Cursor = Cursors.Hand;
            clearBtn.Visible = false;
            clearBtn.Click += delegate { search.Text = ""; };
            searchField.Controls.Add(clearBtn);

            countLbl = new Label();
            countLbl.Text = "";
            countLbl.Font = fSmall;
            countLbl.ForeColor = Color.FromArgb(130, 138, 150);
            countLbl.AutoSize = true;
            topBar.Controls.Add(countLbl);

            // ---------- 过滤芯片行（Buffer filterChips） ----------
            chipRow = new Panel();
            chipRow.BackColor = Color.FromArgb(250, 250, 251);
            chipRow.Dock = DockStyle.Top;
            chipRow.Height = chipRowH;
            chipRow.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(0, 0, 0, 30)))
                    e.Graphics.DrawLine(pen, 0, chipRow.Height - 1, chipRow.Width, chipRow.Height - 1);
            };
            Controls.Add(chipRow);

            var chipFont = new Font("Microsoft YaHei UI", 9f);
            chipAll = MakeChip("全部", "all", chipFont);
            chipTxt = MakeChip("文本", "txt", chipFont);
            chipImg = MakeChip("图片", "img", chipFont);
            chipStar = MakeChip("★ 收藏", "star", chipFont);
            chipStar.OnColor = Color.FromArgb(230, 162, 60); // 收藏选中用金色
            chipAll.On = true;
            chipRow.Controls.Add(chipAll);
            chipRow.Controls.Add(chipTxt);
            chipRow.Controls.Add(chipImg);
            chipRow.Controls.Add(chipStar);

            // ---------- 中部：左列表 + 右详情 ----------
            list = new ListView();
            list.View = View.Details;
            list.HeaderStyle = ColumnHeaderStyle.None;
            list.FullRowSelect = true;
            list.MultiSelect = true;
            list.HideSelection = false;
            list.OwnerDraw = true;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Color.FromArgb(246, 247, 249);
            list.Font = fRow;
            ApplyRowHeight();
            typeof(Control).GetProperty("DoubleBuffered",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(list, true, null);
            list.Columns.Add("main", 400);
            list.DrawItem += List_DrawItem;
            list.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e) { e.DrawDefault = false; };
            list.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e) { e.DrawDefault = false; };
            list.MouseMove += List_MouseMove;
            list.MouseLeave += delegate
            {
                if (hoverIdx >= 0)
                {
                    int old = hoverIdx; hoverIdx = -1;
                    if (old < list.Items.Count) list.Invalidate(list.Items[old].Bounds);
                }
            };
            list.DoubleClick += List_DoubleClick;
            list.ItemSelectionChanged += List_ItemSelectionChanged;
            Controls.Add(list);

            // 列表/详情分隔线（Buffer Divider）
            listDivider = new Panel();
            listDivider.BackColor = Color.FromArgb(227, 229, 233);
            Controls.Add(listDivider);

            BuildDetail();

            // ---------- 底部动作栏（Buffer actionBar） ----------
            bottomBar = new Panel();
            bottomBar.BackColor = Color.White;
            bottomBar.Dock = DockStyle.Bottom;
            bottomBar.Height = bottomBarH;
            bottomBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(0, 0, 0, 38)))
                    e.Graphics.DrawLine(pen, 0, 0, bottomBar.Width, 0);
            };
            Controls.Add(bottomBar);

            var navFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            navDown = new LblBtn("↓", navFont, delegate { MoveSel(1, false); });
            navUp = new LblBtn("↑", navFont, delegate { MoveSel(-1, false); });
            navDown.Padding = new Padding(10, 6, 10, 6);
            navUp.Padding = new Padding(10, 6, 10, 6);
            contextLbl = new Label();
            contextLbl.Font = fSmall;
            contextLbl.ForeColor = Color.FromArgb(130, 138, 150);
            contextLbl.AutoSize = true;
            contextLbl.Text = "";
            bottomBar.Controls.Add(navDown);
            bottomBar.Controls.Add(navUp);
            bottomBar.Controls.Add(contextLbl);

            // 右键菜单
            var cms = new ContextMenuStrip();
            cms.Items.Add("粘贴到原窗口", null, delegate { PickSelected(true); });
            cms.Items.Add("仅复制", null, delegate { PickSelected(false); });
            cms.Items.Add(new ToolStripSeparator());
            cms.Items.Add("置顶 / 取消置顶", null, delegate { ActOnSelected(delegate(ClipItem it) { store.TogglePin(it); }); });
            cms.Items.Add("收藏 / 取消收藏", null, delegate { ActOnSelected(delegate(ClipItem it) { store.ToggleBookmark(it); }); });
            cms.Items.Add(new ToolStripSeparator());
            cms.Items.Add("删除", null, delegate { DeleteSelected(); });
            list.ContextMenuStrip = cms;

            ResumeLayout(false);
            Relayout();
            Resize += delegate { Relayout(); };
            UpdateContext();

            // 主窗口可拖动（Buffer isMovableByWindowBackground）
            topBar.MouseDown += DragMoveWindow;
            chipRow.MouseDown += DragMoveWindow;
            bottomBar.MouseDown += DragMoveWindow;
        }

        void DragMoveWindow(object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                Native.ReleaseCapture();
                Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
            }
        }

        Chip MakeChip(string text, string key, Font f)
        {
            var c = new Chip(text, key, f);
            c.Tapped += delegate
            {
                kindFilter = key;
                chipAll.On = key == "all";
                chipTxt.On = key == "txt";
                chipImg.On = key == "img";
                chipStar.On = key == "star";
                chipAll.Invalidate(); chipTxt.Invalidate(); chipImg.Invalidate(); chipStar.Invalidate();
                ApplyFilter();
            };
            return c;
        }

        void ApplyRowHeight()
        {
            int rh = (int)(34 * S * Math.Max(0.8f, zoom));
            var il = new ImageList();
            il.ImageSize = new Size(1, Math.Max(16, rh));
            il.Images.Add(new Bitmap(1, Math.Max(16, rh)));
            list.StateImageList = il;
            fRow = new Font("Microsoft YaHei UI", 9.75f * zoom);
            list.Font = fRow;
            thumbCache.Clear();
        }

        void BuildDetail()
        {
            detail = new Panel();
            detail.BackColor = Color.White;
            Controls.Add(detail);

            // 头部：居中类型徽标 + 右侧图标按钮（Buffer detailPane header）
            detailHead = new Panel();
            detailHead.BackColor = Color.FromArgb(250, 250, 251);
            detailHead.Height = (int)(36 * S);
            detailHead.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(0, 0, 0, 30)))
                    e.Graphics.DrawLine(pen, 0, detailHead.Height - 1, detailHead.Width, detailHead.Height - 1);
            };
            detail.Controls.Add(detailHead);

            typeBadge = new Label();
            typeBadge.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            typeBadge.ForeColor = Color.FromArgb(52, 120, 246);
            typeBadge.BackColor = Color.FromArgb(227, 237, 255);
            typeBadge.AutoSize = true;
            typeBadge.Padding = new Padding(9, 3, 9, 3);
            typeBadge.Paint += delegate(object s2, PaintEventArgs e2)
            {
                var l = (Label)s2;
                var r = new Rectangle(0, 0, l.Width - 1, l.Height - 1);
                using (var p = Ui.Round(r, 4))
                using (var br = new SolidBrush(Color.FromArgb(227, 237, 255))) { e2.Graphics.FillPath(br, p); }
                TextRenderer.DrawText(e2.Graphics, l.Text, l.Font, r, Color.FromArgb(52, 120, 246),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
            detailHead.Controls.Add(typeBadge);

            sizeLbl = new Label();
            sizeLbl.Font = fSmall;
            sizeLbl.ForeColor = Color.FromArgb(150, 156, 166);
            sizeLbl.AutoSize = true;
            detailHead.Controls.Add(sizeLbl);

            // 操作按钮条：放在文字/图片展示区正上方，可点击完成全部操作（不用记快捷键）
            actionBarWrap = new Panel();
            actionBarWrap.BackColor = Color.White;
            detail.Controls.Add(actionBarWrap);

            actionBar = new FlowLayoutPanel();
            actionBar.FlowDirection = FlowDirection.LeftToRight;
            actionBar.WrapContents = false;
            actionBar.AutoSize = true;
            actionBar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            actionBar.BackColor = Color.Transparent;
            actionBar.Padding = new Padding(0);
            actionBarWrap.Controls.Add(actionBar);

            var ab = new Font("Microsoft YaHei UI", 9.5f);
            aPaste = new LblBtn("⏎ 粘贴", new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), delegate { PickSelected(true); });
            aPaste.Dark = true;
            aCopy = new LblBtn("复制", ab, delegate { PickSelected(false); });
            aPin = new LblBtn("置顶", ab, delegate { ActOnSelected(delegate(ClipItem it) { store.TogglePin(it); }); });
            aStar = new LblBtn("收藏", ab, delegate { ActOnSelected(delegate(ClipItem it) { store.ToggleBookmark(it); }); });
            aEdit = new LblBtn("编辑", ab, delegate { StartEdit(); });
            aSave = new LblBtn("存盘", ab, delegate { SaveItemToDisk(); });
            aDel = new LblBtn("删除", ab, delegate { DeleteSelected(); });
            aDel.Danger = true;
            actionBar.Controls.Add(aPaste);
            actionBar.Controls.Add(aCopy);
            actionBar.Controls.Add(aPin);
            actionBar.Controls.Add(aStar);
            actionBar.Controls.Add(aEdit);
            actionBar.Controls.Add(aSave);
            actionBar.Controls.Add(aDel);

            // 内容区
            contentWrap = new Panel();
            contentWrap.BackColor = Color.White;
            detail.Controls.Add(contentWrap);

            pvText = new RichTextBox();
            pvText.ReadOnly = true;
            pvText.BorderStyle = BorderStyle.None;
            pvText.BackColor = Color.White;
            pvText.Font = new Font("Consolas", 10f);
            pvText.WordWrap = true;
            pvText.DetectUrls = true;
            pvText.Visible = false;
            contentWrap.Controls.Add(pvText);

            pvCanvas = new ImageCanvas();
            pvCanvas.Font = fSmall;
            pvCanvas.Visible = false;
            contentWrap.Controls.Add(pvCanvas);

            editor = new TextBox();
            editor.Multiline = true;
            editor.BorderStyle = BorderStyle.None;
            editor.Font = new Font("Consolas", 10f);
            editor.BackColor = Color.FromArgb(252, 253, 254);
            editor.Visible = false;
            editor.AcceptsReturn = true;
            editor.WordWrap = true;
            contentWrap.Controls.Add(editor);

            pvEmpty = new Label();
            pvEmpty.Text = "选择左侧条目查看内容";
            pvEmpty.Font = new Font("Microsoft YaHei UI", 10f);
            pvEmpty.ForeColor = Color.FromArgb(170, 176, 186);
            pvEmpty.AutoSize = true;
            contentWrap.Controls.Add(pvEmpty);

            // 多选摘要（Buffer multiSelectionSummary）
            multiSummary = new Panel();
            multiSummary.BackColor = Color.White;
            multiSummary.Visible = false;
            contentWrap.Controls.Add(multiSummary);

            msCount = new Label();
            msCount.Font = new Font("Microsoft YaHei UI", 20f, FontStyle.Bold);
            msCount.ForeColor = Color.FromArgb(31, 35, 41);
            msCount.AutoSize = true;
            multiSummary.Controls.Add(msCount);

            msTypes = new Label();
            msTypes.Font = new Font("Microsoft YaHei UI", 10.5f);
            msTypes.ForeColor = Color.FromArgb(110, 118, 130);
            msTypes.AutoSize = true;
            multiSummary.Controls.Add(msTypes);

            msDelArm = new LblBtn("删除所选…", new Font("Microsoft YaHei UI", 9.5f), delegate { deleteArmed = true; UpdateMulti(); });
            msDelArm.Danger = true;
            multiSummary.Controls.Add(msDelArm);
            msDelNo = new LblBtn("取消", new Font("Microsoft YaHei UI", 9.5f), delegate { deleteArmed = false; UpdateMulti(); });
            multiSummary.Controls.Add(msDelNo);
            msDelYes = new LblBtn("确认删除", new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), delegate { deleteArmed = false; DoDelete(); });
            msDelYes.Danger = true;
            multiSummary.Controls.Add(msDelYes);
        }

        void Relayout()
        {
            int W = ClientSize.Width, H = ClientSize.Height;
            if (W < 100 || H < 100) return;

            // 顶栏内部
            int topY = (topBarH - (int)(28 * S)) / 2;
            int cntW = countLbl.Width;
            int fieldL = brandSep.Right + (int)(10 * S);
            int fieldR = W - cntW - (int)(30 * S);
            searchField.Location = new Point(fieldL, topY);
            searchField.Width = Math.Max(80, fieldR - fieldL);

            int fx = (int)(10 * S);
            magIcon.Location = new Point(fx, (searchField.Height - magIcon.Height) / 2);
            fx = magIcon.Right + (int)(6 * S);
            search.SetBounds(fx, (searchField.Height - search.PreferredHeight) / 2 - 1, Math.Max(20, searchField.Width - fx - (int)(26 * S)), search.PreferredHeight + 2);
            clearBtn.Visible = search.Text.Length > 0;
            clearBtn.Location = new Point(searchField.Width - (int)(22 * S), (searchField.Height - clearBtn.Height) / 2);

            countLbl.Location = new Point(W - cntW - (int)(18 * S), (topBarH - countLbl.Height) / 2);

            // 芯片行
            int cx = (int)(14 * S);
            int cy = (chipRowH - chipAll.Height) / 2;
            chipAll.Location = new Point(cx, cy); cx = chipAll.Right + (int)(6 * S);
            chipTxt.Location = new Point(cx, cy); cx = chipTxt.Right + (int)(6 * S);
            chipImg.Location = new Point(cx, cy); cx = chipImg.Right + (int)(6 * S);
            chipStar.Location = new Point(cx, cy);

            // 中部
            int top = topBarH + chipRowH;
            int midH = H - top - bottomBarH;
            int listW = (int)(Math.Min(350 * S, Math.Max(280 * S, W * 0.42)));
            list.SetBounds(0, top, listW, midH);
            listDivider.SetBounds(listW, top, Math.Max(1, (int)S), midH);
            detail.SetBounds(listW + Math.Max(1, (int)S), top, W - listW - Math.Max(1, (int)S), midH);

            int cw2 = list.ClientSize.Width - 4;
            if (list.Columns[0].Width != cw2) list.Columns[0].Width = cw2;

            // 详情头部：居中徽标 + 尺寸
            int dh = (int)(36 * S);
            int hy = (dh - typeBadge.Height) / 2;
            int center = (detail.Width - (typeBadge.Width + (int)(8 * S) + sizeLbl.Width)) / 2;
            typeBadge.Location = new Point(Math.Max((int)(8 * S), center), hy);
            sizeLbl.Location = new Point(typeBadge.Right + (int)(8 * S), (dh - sizeLbl.Height) / 2);

            // 操作按钮条
            int abH = (int)(48 * S);
            actionBarWrap.SetBounds(0, dh, detail.Width, abH);
            actionBar.Location = new Point((int)(16 * S), Math.Max(0, (abH - actionBar.Height) / 2));

            // 内容区
            int bodyTop = dh + abH;
            contentWrap.SetBounds(0, bodyTop, detail.Width, detail.Height - bodyTop);
            int pad = (int)(16 * S);
            pvText.SetBounds(pad, pad, Math.Max(10, contentWrap.Width - pad * 2), Math.Max(10, contentWrap.Height - pad * 2));
            pvCanvas.SetBounds(pad, pad, Math.Max(10, contentWrap.Width - pad * 2), Math.Max(10, contentWrap.Height - pad * 2));
            editor.SetBounds(pad, pad, Math.Max(10, contentWrap.Width - pad * 2), Math.Max(10, contentWrap.Height - pad * 2));
            pvEmpty.Location = new Point((contentWrap.Width - pvEmpty.PreferredWidth) / 2, Math.Max(0, contentWrap.Height / 2 - 10));

            multiSummary.SetBounds(pad, pad, Math.Max(10, contentWrap.Width - pad * 2), Math.Max(10, contentWrap.Height - pad * 2));
            msCount.Location = new Point(0, 0);
            msTypes.Location = new Point(0, msCount.Bottom + (int)(10 * S));
            if (deleteArmed)
            {
                msDelArm.Visible = false;
                msDelNo.Visible = true; msDelYes.Visible = true;
                msDelYes.Location = new Point(0, msTypes.Bottom + (int)(16 * S));
                msDelNo.Location = new Point(msDelYes.Right + (int)(8 * S), msTypes.Bottom + (int)(16 * S));
            }
            else
            {
                msDelArm.Visible = true;
                msDelNo.Visible = false; msDelYes.Visible = false;
                msDelArm.Location = new Point(0, msTypes.Bottom + (int)(16 * S));
            }

            // 底栏
            int by = (bottomBarH - navUp.Height) / 2;
            int px = (int)(14 * S);
            navDown.Location = new Point(px, by); px = navDown.Right + (int)(4 * S);
            navUp.Location = new Point(px, by); px = navUp.Right + (int)(10 * S);
            contextLbl.Location = new Point(px, (bottomBarH - contextLbl.Height) / 2);
        }

        // ---------- 显示 ----------
        public void ShowPopup(IntPtr target)
        {
            app.TargetWindow = target;
            CancelEdit();
            deleteArmed = false;
            search.Text = "";
            ApplyFilter();
            // Buffer：默认选中第一条未置顶项
            int sel = 0;
            for (int i = 0; i < list.Items.Count; i++)
                if (!((ClipItem)list.Items[i].Tag).p) { sel = i; break; }
            if (list.Items.Count > 0)
            {
                list.Items[sel].Selected = true;
                list.Items[sel].Focused = true;
                list.Items[sel].EnsureVisible();
            }
            var scr = Screen.FromPoint(Cursor.Position);
            var wa = scr.WorkingArea;
            int w = Math.Min(Size.Width, (int)(wa.Width * 0.92));
            int h = Math.Min(Size.Height, (int)(wa.Height * 0.92));
            Size = new Size(w, h);
            Location = new Point(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2);
            shownAt = DateTime.Now;
            Show();
            Activate();
            try { Native.SetForegroundWindow(Handle); } catch { }
            search.Focus();
            shownAt = DateTime.Now;
        }

        public void OnDataChanged()
        {
            if (Visible) ApplyFilter();
        }
        public void RefreshData()
        {
            CancelEdit();
            ApplyFilter();
        }
        public ListView.ListViewItemCollection VisibleListItems() { return list.Items; }

        void ApplyFilter()
        {
            string filter = (search.Text ?? "").Trim();

            refreshing = true;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var it in store.Items)
            {
                if (kindFilter == "txt" && it.t != "txt") continue;
                if (kindFilter == "img" && it.t != "img") continue;
                if (kindFilter == "star" && !it.b) continue;
                if (filter.Length > 0)
                {
                    if (it.t != "txt") continue;
                    if (it.x == null || it.x.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                }
                ListViewItem lvi = new ListViewItem("");
                lvi.Tag = it;
                lvi.SubItems.Add("");
                list.Items.Add(lvi);
            }
            list.EndUpdate();
            refreshing = false;
            countLbl.Text = list.Items.Count + " 条";
            hoverIdx = -1;
            Relayout();
            UpdateDetail();
            UpdateContext();
        }

        void OnSearchChanged()
        {
            ApplyFilter();
            if (list.Items.Count > 0) { list.Items[0].Selected = true; list.Items[0].Focused = true; }
            Relayout();
        }

        void Search_KeyDown(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                if (ImeCheck.IsComposing(search)) return;
                if (list.SelectedItems.Count > 0) PickSelected(true);
                e.SuppressKeyPress = true;
            }
        }

        // ---------- 列表绘制（Buffer ClipboardItemRow：单行紧凑） ----------
        void List_DrawItem(object s, DrawListViewItemEventArgs e)
        {
            e.DrawDefault = false;
            var g = e.Graphics;
            var b = e.Bounds;
            var it = e.Item.Tag as ClipItem;
            if (it == null) return;

            bool sel = (e.State & ListViewItemStates.Selected) != 0;
            bool primary = e.Item.Focused;
            bool hov = e.ItemIndex == hoverIdx;

            var rowRect = new Rectangle(b.Left + (int)(6 * S), b.Top + (int)(2 * S), b.Width - (int)(12 * S), b.Height - (int)(4 * S));
            Color bg = Color.Empty;
            if (sel && primary) bg = Color.FromArgb(210, 226, 253);
            else if (sel) bg = Color.FromArgb(235, 226, 247);
            else if (hov) bg = Color.FromArgb(240, 241, 243);
            if (bg != Color.Empty)
                using (GraphicsPath p = Ui.Round(rowRect, 4))
                using (var br = new SolidBrush(bg)) g.FillPath(br, p);

            int iconS = (int)(20 * S * Math.Max(0.8f, zoom));
            var iconRect = new Rectangle(rowRect.Left + (int)(12 * S), b.Top + (b.Height - iconS) / 2, iconS, iconS);
            if (it.t == "img")
            {
                Bitmap tb = GetThumb(it.f, iconS);
                if (tb != null)
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath p = Ui.Round(iconRect, 2))
                    {
                        g.SetClip(p);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        double ratio = Math.Max((double)iconS / tb.Width, (double)iconS / tb.Height);
                        int dw = Math.Max(1, (int)(tb.Width * ratio)), dh = Math.Max(1, (int)(tb.Height * ratio));
                        g.DrawImage(tb, iconRect.Left - (dw - iconS) / 2, iconRect.Top - (dh - iconS) / 2, dw, dh);
                        g.ResetClip();
                    }
                }
                else
                    using (var br = new SolidBrush(Color.FromArgb(0, 0, 0, 40)))
                    using (var p = Ui.Round(iconRect, 2)) g.FillPath(br, p);
            }
            else
                TextRenderer.DrawText(g, "文", new Font("Microsoft YaHei UI", 9f * Math.Max(0.8f, zoom)), iconRect, Color.FromArgb(140, 146, 158),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            string preview = it.preview ?? "";
            int textL = iconRect.Right + (int)(10 * S);
            int textW = rowRect.Right - textL - RightDecorWidth(it);
            if (textW > 30)
            {
                var tRect = new Rectangle(textL, b.Top, textW, b.Height);
                TextRenderer.DrawText(g, preview, fRow, tRect, Color.FromArgb(31, 35, 41),
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            // 右侧装饰：置顶点、收藏星
            int rx = rowRect.Right - (int)(8 * S);
            if (it.p)
            {
                using (var br = new SolidBrush(Color.FromArgb(150, 142, 214)))
                    g.FillEllipse(br, rx - 5 * (int)S, b.Top + (b.Height - 5 * (int)S) / 2, 5 * (int)S, 5 * (int)S);
                rx -= 5 * (int)S + (int)(6 * S);
            }
            if (it.b)
            {
                var starR = new Rectangle(rx - (int)(13 * S), b.Top + (b.Height - (int)(13 * S)) / 2, (int)(13 * S), (int)(13 * S));
                Ui.DrawStar(g, starR, Color.FromArgb(240, 190, 40));
                rx = starR.Left - (int)(6 * S);
            }
        }

        int RightDecorWidth(ClipItem it)
        {
            int w = (int)(20 * S);
            if (it.p) w += 5 * (int)S + (int)(6 * S);
            if (it.b) w += (int)(13 * S) + (int)(6 * S);
            return w;
        }

        Bitmap GetThumb(string file, int box)
        {
            Bitmap tb;
            if (thumbCache.TryGetValue(file, out tb)) return tb;
            try
            {
                using (Image src = Ui.LoadNoLock(store.ImgPath(file)))
                {
                    double ratio = Math.Min(1.0, Math.Min((double)box * 2 / src.Width, (double)box * 2 / src.Height));
                    int w = Math.Max(1, (int)(src.Width * ratio)), h = Math.Max(1, (int)(src.Height * ratio));
                    tb = new Bitmap(w, h);
                    using (Graphics g = Graphics.FromImage(tb))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, 0, 0, w, h);
                    }
                }
            }
            catch { return null; }
            thumbCache[file] = tb;
            thumbOrder.Add(file);
            while (thumbOrder.Count > 80)
            {
                var old = thumbOrder[0]; thumbOrder.RemoveAt(0);
                Bitmap ob;
                if (thumbCache.TryGetValue(old, out ob)) { thumbCache.Remove(old); ob.Dispose(); }
            }
            return tb;
        }

        // ---------- 交互 ----------
        void List_MouseMove(object s, MouseEventArgs e)
        {
            var hit = list.HitTest(e.Location);
            int idx = hit.Item != null ? hit.Item.Index : -1;
            if (idx != hoverIdx)
            {
                int old = hoverIdx; hoverIdx = idx;
                if (old >= 0 && old < list.Items.Count) list.Invalidate(list.Items[old].Bounds);
                if (idx >= 0 && idx < list.Items.Count) list.Invalidate(list.Items[idx].Bounds);
            }
        }
        void List_DoubleClick(object s, EventArgs e)
        {
            var hit = list.HitTest(list.PointToClient(Cursor.Position));
            if (hit.Item != null) { hit.Item.Selected = true; hit.Item.Focused = true; PickSelected(true); }
        }
        void List_ItemSelectionChanged(object s, ListViewItemSelectionChangedEventArgs e)
        {
            if (refreshing) return;
            deleteArmed = false;
            UpdateDetail();
            UpdateContext();
        }

        void UpdateDetail()
        {
            int n = list.SelectedItems.Count;
            multiSummary.Visible = false;
            pvText.Visible = false;
            pvCanvas.Visible = false;
            editor.Visible = editing;
            pvEmpty.Visible = false;
            detailHead.Visible = true;

            if (n == 0)
            {
                cur = null;
                typeBadge.Text = "—";
                sizeLbl.Text = "";
                actionBarWrap.Visible = false;
                pvEmpty.Visible = true;
                Relayout();
                return;
            }
            if (n > 1)
            {
                cur = null;
                int txt = 0, img = 0;
                foreach (ListViewItem i in list.SelectedItems)
                {
                    var it = (ClipItem)i.Tag;
                    if (it.t == "txt") txt++; else img++;
                }
                typeBadge.Text = "多选";
                sizeLbl.Text = "";
                actionBarWrap.Visible = true;
                aEdit.Visible = false;
                aPin.Visible = false;
                aStar.Visible = false;
                aSave.Visible = false;
                msCount.Text = "已选 " + n + " 条";
                msTypes.Text = "文本 " + txt + " 条 · 图片 " + img + " 条\nEnter 一起粘贴（文本按换行拼接）";
                multiSummary.Visible = true;
                UpdateMulti();
                Relayout();
                return;
            }

            var one = (ClipItem)list.SelectedItems[0].Tag;
            cur = one;
            actionBarWrap.Visible = true;
            aEdit.Visible = true;
            aPin.Visible = true;
            aStar.Visible = true;
            aSave.Visible = true;
            if (one.t == "img")
            {
                typeBadge.Text = "图片";
                sizeLbl.Text = one.w + "×" + one.h + (one.bytes > 0 ? " · " + Ui.Kb(one.bytes) : "");
                if (!editing) { pvCanvas.SetImage(Ui.LoadNoLock(store.ImgPath(one.f))); pvCanvas.Visible = true; }
                aEdit.Visible = false;
            }
            else
            {
                typeBadge.Text = "文本";
                sizeLbl.Text = one.x.Length + " 字 · " + Ui.Kb(Encoding.UTF8.GetByteCount(one.x));
                if (!editing)
                {
                    pvText.ReadOnly = true;
                    pvText.Font = new Font("Consolas", 10f * zoom);
                    pvText.Text = one.x;
                    pvText.Visible = true;
                }
                else editor.Text = editTextInit(one);
            }
            aPin.Text = one.p ? "已置顶" : "置顶";
            aStar.Text = one.b ? "已收藏" : "收藏";
            Relayout();
        }

        string editTextInit(ClipItem it) { return it.x; }

        void UpdateMulti()
        {
            msDelArm.Visible = !deleteArmed;
            msDelNo.Visible = deleteArmed;
            msDelYes.Visible = deleteArmed;
            Relayout();
            UpdateContext();
        }

        void UpdateContext()
        {
            int n = list.SelectedItems.Count;
            if (editing) contextLbl.Text = "编辑中 · Esc 取消 · Ctrl+Enter 保存";
            else if (n > 1) contextLbl.Text = "已选 " + n + " 条 · Enter 一起粘贴 · Esc 取消多选";
            else contextLbl.Text = "";
        }

        ClipItem SelectedOne()
        {
            return list.SelectedItems.Count == 1 ? (ClipItem)list.SelectedItems[0].Tag : null;
        }

        void ActOnSelected(Action<ClipItem> act)
        {
            if (list.SelectedItems.Count == 0) return;
            var arr = new List<ClipItem>();
            foreach (ListViewItem i in list.SelectedItems) arr.Add((ClipItem)i.Tag);
            foreach (var it in arr) act(it);
            ApplyFilter();
            foreach (ListViewItem i in list.Items)
            {
                var it = (ClipItem)i.Tag;
                bool was = false;
                foreach (var a in arr) if (ReferenceEquals(a, it)) { was = true; break; }
                i.Selected = was;
                if (was) i.EnsureVisible();
            }
            UpdateDetail();
        }

        void PickSelected(bool alsoPaste)
        {
            if (editing) { CommitEdit(); return; }
            var arr = new List<ClipItem>();
            foreach (ListViewItem i in list.SelectedItems) arr.Add((ClipItem)i.Tag);
            if (arr.Count == 0) { Hide(); return; }
            app.RequestPaste(arr, alsoPaste);
        }

        void DeleteSelected()
        {
            if (list.SelectedItems.Count > 1)
            {
                deleteArmed = true; // Buffer：多选删除走详情区行内确认
                UpdateMulti();
                return;
            }
            DoDelete();
        }

        void DoDelete()
        {
            var arr = new List<ClipItem>();
            foreach (ListViewItem i in list.SelectedItems) arr.Add((ClipItem)i.Tag);
            if (arr.Count == 0) return;
            foreach (var it in arr)
            {
                if (it.t == "img") thumbCache.Remove(it.f);
                store.Delete(it);
            }
            deleteArmed = false;
            ApplyFilter();
            if (list.Items.Count > 0) list.Items[0].Selected = true;
        }

        void SaveItemToDisk()
        {
            var it = SelectedOne();
            if (it == null) return;
            if (it.t == "img")
            {
                using (var dlg = new SaveFileDialog())
                {
                    dlg.FileName = "快贴_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
                    dlg.Filter = "PNG 图片|*.png";
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        try { File.Copy(store.ImgPath(it.f), dlg.FileName, true); }
                        catch (Exception ex) { MessageBox.Show(this, "保存失败：" + ex.Message, "快贴"); }
                    }
                }
            }
            else
            {
                using (var dlg = new SaveFileDialog())
                {
                    dlg.FileName = "快贴_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
                    dlg.Filter = "文本文件|*.txt";
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        try { File.WriteAllText(dlg.FileName, it.x, Encoding.UTF8); }
                        catch (Exception ex) { MessageBox.Show(this, "保存失败：" + ex.Message, "快贴"); }
                    }
                }
            }
        }

        void StartEdit()
        {
            var it = SelectedOne();
            if (it == null || it.t != "txt") return;
            editing = true;
            editor.Text = it.x;
            pvText.Visible = false;
            editor.Visible = true;
            editor.Focus();
            UpdateDetail();
            UpdateContext();
        }
        void CancelEdit()
        {
            if (!editing) return;
            editing = false;
            editor.Visible = false;
            UpdateDetail();
            UpdateContext();
        }
        void CommitEdit()
        {
            var it = cur;
            if (it == null || !editing) return;
            editing = false;
            it.x = editor.Text;
            var sb = new StringBuilder();
            int n = 0;
            foreach (char c in it.x)
            {
                if (c == '\r' || c == '\n' || c == '\t') sb.Append(' '); else sb.Append(c);
                if (++n >= 160) { sb.Append("…"); break; }
            }
            it.preview = sb.ToString();
            store.Save();
            editor.Visible = false;
            app.SyncClipboardAfterEdit(it);
            UpdateDetail();
            UpdateContext();
        }

        void MoveSel(int delta, bool extend)
        {
            if (list.Items.Count == 0) return;
            int curI = list.FocusedItem != null ? list.FocusedItem.Index : (list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : 0);
            int next = Math.Max(0, Math.Min(list.Items.Count - 1, curI + delta));
            if (!extend)
                foreach (ListViewItem i in list.SelectedItems) i.Selected = false;
            list.Items[next].Selected = true;
            list.Items[next].Focused = true;
            list.Items[next].EnsureVisible();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                if (editing) { CancelEdit(); return true; }
                if (deleteArmed) { deleteArmed = false; UpdateMulti(); return true; }
                if (list.SelectedItems.Count > 1) // Buffer：Esc 先收起多选
                {
                    foreach (ListViewItem i in list.Items) i.Selected = false;
                    if (list.FocusedItem != null) list.FocusedItem.Selected = true;
                    else if (list.Items.Count > 0) list.Items[0].Selected = true;
                    return true;
                }
                Hide();
                return true;
            }
            bool shift = (keyData & Keys.Shift) != 0;
            Keys baseKey = keyData & Keys.KeyCode;

            if (search.Focused && ImeCheck.IsComposing(search) &&
                (baseKey == Keys.Enter || baseKey == Keys.Up || baseKey == Keys.Down))
                return base.ProcessCmdKey(ref msg, keyData);

            if (baseKey == Keys.Enter && !editing)
            {
                if (list.SelectedItems.Count > 0) { PickSelected(true); return true; }
            }
            if (baseKey == Keys.Up || baseKey == Keys.Down)
            {
                MoveSel(baseKey == Keys.Up ? -1 : 1, shift);
                return true;
            }
            if (keyData == (Keys.Control | Keys.A))
            {
                if (search.Focused && search.Text.Length > 0) return base.ProcessCmdKey(ref msg, keyData);
                foreach (ListViewItem i in list.Items) i.Selected = true;
                return true;
            }
            if (keyData == (Keys.Control | Keys.C)) { PickSelected(false); return true; }
            if (keyData == (Keys.Control | Keys.P)) { ActOnSelected(delegate(ClipItem it) { store.TogglePin(it); }); return true; }
            if (keyData == (Keys.Control | Keys.B)) { ActOnSelected(delegate(ClipItem it) { store.ToggleBookmark(it); }); return true; }
            if (keyData == (Keys.Control | Keys.E)) { StartEdit(); return true; }
            if (keyData == (Keys.Control | Keys.S)) { SaveItemToDisk(); return true; }
            if (keyData == (Keys.Control | Keys.Enter) && editing) { CommitEdit(); return true; }
            if (keyData == (Keys.Control | Keys.Back) || keyData == Keys.Delete) { DeleteSelected(); return true; }
            if (keyData == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
            if (keyData == (Keys.Control | Keys.Oemplus) || keyData == (Keys.Control | Keys.Add)) { ZoomBy(1.1f); return true; }
            if (keyData == (Keys.Control | Keys.OemMinus) || keyData == (Keys.Control | Keys.Subtract)) { ZoomBy(1f / 1.1f); return true; }
            if (keyData == (Keys.Control | Keys.D0) || keyData == (Keys.Control | Keys.NumPad0)) { ZoomBy(0); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void ZoomBy(float f)
        {
            if (f == 0) zoom = 1f;
            else zoom = Math.Max(0.8f, Math.Min(1.8f, zoom * f));
            ApplyRowHeight();
            Relayout();
            UpdateDetail();
            list.Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int v = 2; Native.DwmSetWindowAttribute(Handle, 33, ref v, 4); } catch { }
            try { Native.SendMessage(search.Handle, 0x1501, (IntPtr)1, "搜索、回车粘贴"); } catch { }
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) list.ContextMenuStrip.Close();
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!Visible) return;
            if ((DateTime.Now - shownAt).TotalMilliseconds < 350) return;
            foreach (Form f in OwnedForms) if (f.Visible) return;
            BeginInvoke((MethodInvoker)delegate { if (Visible) Hide(); });
        }
    }

    // ---------------- 应用主体 ----------------
    class AppCtx : ApplicationContext
    {
        public ClipStore store;
        public KuaiSettings settings;
        ListenerForm listener;
        PopupForm popup;
        NotifyIcon tray;
        System.Windows.Forms.Timer pasteTimer = new System.Windows.Forms.Timer();
        public IntPtr TargetWindow = IntPtr.Zero;
        bool pastePending = false;
        string hotkeyName = "";
        uint curMod, curVk;
        ToolStripMenuItem miAuto;

        static Icon appIcon;
        public static Icon AppIcon
        {
            get
            {
                if (appIcon == null)
                {
                    try
                    {
                        using (var fi = new Icon(System.Reflection.Assembly.GetExecutingAssembly().Location, 32, 32))
                            appIcon = (Icon)fi.Clone();
                    }
                    catch { }
                    if (appIcon == null) appIcon = MakeIcon(32);
                }
                return appIcon;
            }
        }

        public AppCtx()
        {
            settings = LoadSettings();
            store = new ClipStore(settings);
            popup = new PopupForm(this, store);
            listener = new ListenerForm();
            listener.OnHotKey += OpenPopup;
            listener.OnClipboardChange += CaptureClipboard;

            pasteTimer.Interval = 120;
            pasteTimer.Tick += delegate { pasteTimer.Stop(); DoPastePhase2(); };

            RegisterDefaultHotkey();
            MakeTray();

            string[] args = Environment.GetCommandLineArgs();
            foreach (string a in args)
                if (string.Equals(a, "/show", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "-show", StringComparison.OrdinalIgnoreCase))
                {
                    var t = new System.Windows.Forms.Timer();
                    t.Interval = 500;
                    t.Tick += delegate { t.Stop(); OpenPopup(); };
                    t.Start();
                }
        }

        KuaiSettings LoadSettings()
        {
            try
            {
                string p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "settings.json");
                if (File.Exists(p))
                {
                    var s = new JavaScriptSerializer().Deserialize<KuaiSettings>(File.ReadAllText(p, System.Text.Encoding.UTF8));
                    if (s != null) return s;
                }
            }
            catch { }
            return new KuaiSettings();
        }
        public void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data"));
                string p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "settings.json");
                File.WriteAllText(p, new JavaScriptSerializer().Serialize(settings), System.Text.Encoding.UTF8);
            }
            catch { }
        }

        void RegisterDefaultHotkey()
        {
            uint[][] tries = new uint[][] {
                new uint[] { settings.hkMod, settings.hkVk },
                new uint[] { 0, Native.VK_F1 },
                new uint[] { Native.MOD_CONTROL | Native.MOD_SHIFT, Native.VK_V },
                new uint[] { Native.MOD_ALT, Native.VK_V },
                new uint[] { 0, Native.VK_F9 },
            };
            for (int i = 0; i < tries.Length; i++)
            {
                if (i == 0 && settings.hkVk == 0) continue;
                if (i > 0 && tries[i][0] == settings.hkMod && tries[i][1] == settings.hkVk) continue;
                if (Native.RegisterHotKey(listener.Handle, 1, tries[i][0], tries[i][1]))
                {
                    curMod = tries[i][0]; curVk = tries[i][1];
                    hotkeyName = Native.KeyName(curMod, curVk);
                    settings.hkMod = curMod; settings.hkVk = curVk;
                    SaveSettings();
                    break;
                }
            }
            if (hotkeyName.Length == 0) hotkeyName = "（注册失败，检查快捷键冲突）";
        }

        public string ApplyHotkey()
        {
            if (settings.hkVk == 0) settings.hkVk = Native.VK_F1;
            Native.UnregisterHotKey(listener.Handle, 1);
            if (Native.RegisterHotKey(listener.Handle, 1, settings.hkMod, settings.hkVk))
            {
                curMod = settings.hkMod; curVk = settings.hkVk;
            }
            else
            {
                uint[][] tries = new uint[][] {
                    new uint[] { 0, Native.VK_F1 },
                    new uint[] { Native.MOD_CONTROL | Native.MOD_SHIFT, Native.VK_V },
                    new uint[] { Native.MOD_ALT, Native.VK_V },
                    new uint[] { 0, Native.VK_F9 },
                };
                bool ok = false;
                foreach (uint[] t in tries)
                    if (Native.RegisterHotKey(listener.Handle, 1, t[0], t[1]))
                    {
                        curMod = t[0]; curVk = t[1]; ok = true;
                        break;
                    }
                if (!ok) Native.RegisterHotKey(listener.Handle, 1, curMod, curVk);
            }
            hotkeyName = Native.KeyName(curMod, curVk);
            settings.hkMod = curMod; settings.hkVk = curVk;
            SaveSettings();
            UpdateTrayText();
            store.cfg = settings;
            store.Save();
            return hotkeyName;
        }

        void MakeTray()
        {
            tray = new NotifyIcon();
            tray.Icon = AppIcon;
            tray.Visible = true;
            tray.DoubleClick += delegate { OpenPopup(); };

            var menu = new ContextMenuStrip();
            menu.Items.Add("打开历史（" + hotkeyName + "）", null, delegate { OpenPopup(); });
            miAuto = new ToolStripMenuItem("开机自启");
            miAuto.Checked = IsAutoStart();
            miAuto.Click += delegate { ToggleAutoStart(); };
            menu.Items.Add(miAuto);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { ExitApp(); });
            tray.ContextMenuStrip = menu;

            tray.ShowBalloonTip(1800, "快贴已启动", "按 " + hotkeyName + " 查看剪贴板历史", ToolTipIcon.Info);
        }

        void UpdateTrayText()
        {
            tray.Text = "快贴 - 剪贴板历史（" + hotkeyName + "）";
            if (tray.ContextMenuStrip != null && tray.ContextMenuStrip.Items.Count > 0)
                tray.ContextMenuStrip.Items[0].Text = "打开历史（" + hotkeyName + "）";
        }

        public void OpenPopup()
        {
            popup.ShowPopup(Native.GetForegroundWindow());
        }

        void CaptureClipboard()
        {
            var it = store.Capture();
            if (it != null) popup.OnDataChanged();
        }

        public void RequestPaste(List<ClipItem> items, bool alsoPaste)
        {
            listener.SuppressOnce();
            var txts = items.FindAll(delegate(ClipItem i) { return i.t == "txt"; });
            if (txts.Count > 0)
            {
                var sb = new StringBuilder();
                foreach (ListViewItem lvi in popup.VisibleListItems())
                {
                    var it = lvi.Tag as ClipItem;
                    if (it == null || it.t != "txt") continue;
                    bool inSet = false;
                    foreach (var a in items) if (ReferenceEquals(a, it)) { inSet = true; break; }
                    if (!inSet) continue;
                    if (sb.Length > 0) sb.Append("\r\n");
                    sb.Append(it.x);
                }
                try { Clipboard.SetText(sb.ToString()); } catch { }
            }
            else if (items.Count > 0)
            {
                store.PutToClipboard(items[0]);
            }
            foreach (var it in items) store.BringToFront(it);
            popup.Hide();
            if (alsoPaste)
            {
                pastePending = true;
                pasteTimer.Start();
            }
        }

        public void SyncClipboardAfterEdit(ClipItem it)
        {
            listener.SuppressOnce();
            store.PutToClipboard(it);
        }

        void DoPastePhase2()
        {
            if (!pastePending) return;
            pastePending = false;
            IntPtr h = TargetWindow;
            if (h == IntPtr.Zero || h == popup.Handle || Native.IsIconic(h)) return;
            try
            {
                Native.SetForegroundWindow(h);
                Thread.Sleep(60);
                if (Native.GetForegroundWindow() == h) Native.SendCtrlV();
            }
            catch { }
        }

        public void PopupRefreshData() { popup.RefreshData(); }

        static bool IsAutoStart()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                return k != null && k.GetValue("KuaiTie") != null;
        }
        void ToggleAutoStart()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if (IsAutoStart()) k.DeleteValue("KuaiTie", false);
                else k.SetValue("KuaiTie", Application.ExecutablePath);
            }
            miAuto.Checked = IsAutoStart();
        }

        void ExitApp()
        {
            Native.UnregisterHotKey(listener.Handle, 1);
            tray.Visible = false;
            store.Save();
            Application.Exit();
        }

        static Icon MakeIcon(int size)
        {
            using (var bmp = new Bitmap(size, size))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    var r = new Rectangle(0, 0, size - 1, size - 1);
                    using (var p = Ui.Round(r, (int)(size * 0.3f)))
                    using (var br = new SolidBrush(Color.FromArgb(52, 120, 246)))
                        g.FillPath(br, p);
                    float cw = size * 0.54f, ch = size * 0.62f;
                    float cx = (size - cw) / 2f, cy = (size - ch) / 2f + size * 0.03f;
                    g.FillRectangle(Brushes.White, cx, cy, cw, ch);
                    using (var br = new SolidBrush(Color.FromArgb(52, 120, 246)))
                        g.FillRectangle(br, cx + cw * 0.3f, cy - size * 0.1f, cw * 0.4f, size * 0.16f);
                }
                Icon ic = Icon.FromHandle(bmp.GetHicon());
                return (Icon)ic.Clone();
            }
        }
    }

    static class Program
    {
        public static bool DebugMode;

        [STAThread]
        static void Main()
        {
            bool createdNew;
            var mutex = new Mutex(true, "KuaiTie_SingleInstance_Mutex", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("快贴已经在运行了，请看右下角托盘图标。", "快贴", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            foreach (string a in Environment.GetCommandLineArgs())
                if (string.Equals(a, "/show", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "-show", StringComparison.OrdinalIgnoreCase)) DebugMode = true;
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new AppCtx());
            GC.KeepAlive(mutex);
        }
    }
}
