using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PCClean
{
    internal sealed class Target
    {
        public string Name = "";
        public List<string> Paths = new List<string>();
        public bool NeedAdmin;
        public bool ThumbOnly;
        public long Size;
        public string Note = "";
        public int NoteKind = 0;   // 0 普通 1 次要灰 2 强调 3 成功 4 危险
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "/selftest") { MainForm.SelfTest(); return; }
            if (args.Length > 0 && args[0] == "/cleantest") { MainForm.CleanTest(); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            MainForm mf = new MainForm();
            if (args.Length > 1 && args[0] == "/uiprobe") mf.UiProbe = args[1];   // 验收用
            Application.Run(mf);
        }
    }

    internal static class BuildInfo
    {
        // Beta 阶段版本号按功能更新轮次递增；修订号用于同一轮内的修复。
        public const string Version = "v1.19.0";
        public const string ProductName = "PC Clean BETA";
        public static string Display { get { return ProductName + " " + Version; } }
    }

    internal static class OsInfo
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OSVERSIONINFOEX
        {
            public int dwOSVersionInfoSize;
            public int dwMajorVersion;
            public int dwMinorVersion;
            public int dwBuildNumber;
            public int dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szCSDVersion;
            public ushort wServicePackMajor;
            public ushort wServicePackMinor;
            public ushort wSuiteMask;
            public byte wProductType;
            public byte wReserved;
        }

        [DllImport("ntdll.dll")]
        private static extern int RtlGetVersion(ref OSVERSIONINFOEX info);

        public static readonly int Major;
        public static readonly int Build;
        public static readonly bool IsWindows10;
        public static readonly bool IsWindows11;
        public static readonly bool IsSupported;
        public static readonly string Display;

        static OsInfo()
        {
            try
            {
                OSVERSIONINFOEX info = new OSVERSIONINFOEX();
                info.dwOSVersionInfoSize = Marshal.SizeOf(typeof(OSVERSIONINFOEX));
                if (RtlGetVersion(ref info) == 0)
                {
                    Major = info.dwMajorVersion;
                    Build = info.dwBuildNumber;
                }
            }
            catch { }

            IsWindows11 = Major == 10 && Build >= 22000;
            IsWindows10 = Major == 10 && Build >= 10240 && Build < 22000;
            IsSupported = IsWindows10 || IsWindows11;

            string name = IsWindows11 ? "Windows 11" : (IsWindows10 ? "Windows 10" : "Windows");
            Display = name + " (Build " + (Build > 0 ? Build.ToString() : "未知") + ")"
                + (IsSupported ? " · 已适配" : " · 未纳入本轮适配");
        }
    }

    // ---------- 绘制工具：统一字体、抗锯齿圆角、文本 ----------
    internal static class Ui
    {
        public const string Family = "Microsoft YaHei UI";
        private static readonly Dictionary<string, Font> fontCache = new Dictionary<string, Font>();

        public static Font F(float size, bool bold = false)
        {
            // 全部换算并向上取整到整数像素：小数磅值（如 9.5pt=12.7px）在内存层叠位图上
            // 无法对齐像素网格，是文字发虚/彩边/颗粒感的主要来源。
            int px = (int)Math.Ceiling(size * 96f / 72f);
            if (px < 9) px = 9;
            string key = "p" + px + (bold ? "b" : "r");
            Font f;
            if (fontCache.TryGetValue(key, out f)) return f;
            f = new Font(Family, px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            fontCache[key] = f;
            return f;
        }

        public static Font Glyph(float size)
        {
            int px = (int)Math.Ceiling(size * 96f / 72f);
            string key = "gp" + px;
            Font f;
            if (fontCache.TryGetValue(key, out f)) return f;
            f = new Font("Segoe MDL2 Assets", px, FontStyle.Regular, GraphicsUnit.Pixel);
            fontCache[key] = f;
            return f;
        }

        public static void Prepare(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.Half;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(rad * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180f, 90f);
            p.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            p.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            if (c.A == 0 || r.Width <= 0 || r.Height <= 0) return;
            using (GraphicsPath p = Round(r, rad))
            using (SolidBrush b = new SolidBrush(c))
                g.FillPath(b, p);
        }

        public static void FillBorder(Graphics g, RectangleF r, float rad, Color fill, Color border, float bw)
        {
            using (GraphicsPath p = Round(r, rad))
            {
                if (fill.A > 0) using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                if (border.A > 0)
                {
                    using (Pen pen = new Pen(border, bw))
                    {
                        pen.Alignment = PenAlignment.Center;
                        g.DrawPath(pen, p);
                    }
                }
            }
        }

        public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float bw)
        {
            if (c.A == 0) return;
            using (GraphicsPath p = Round(r, rad))
            using (Pen pen = new Pen(c, bw))
                g.DrawPath(pen, p);
        }

        private static StringFormat Sf(StringAlignment h, StringAlignment v, bool ellipsis)
        {
            // GDI+ 在小高度矩形中使用 GenericTypographic 会把大行高整行裁掉；
            // 浅色灰度文本使用默认排版格式，仅替换渲染引擎，不改字体和坐标。
            StringFormat sf = new StringFormat();
            sf.Alignment = h;
            sf.LineAlignment = v;
            sf.HotkeyPrefix = System.Drawing.Text.HotkeyPrefix.None;
            sf.FormatFlags |= StringFormatFlags.NoWrap;
            if (ellipsis) sf.Trimming = StringTrimming.EllipsisCharacter;
            else sf.Trimming = StringTrimming.None;
            return sf;
        }

        public static void Text(Graphics g, string s, Font f, RectangleF r, Color c,
            StringAlignment h = StringAlignment.Near, bool ellipsis = false, StringAlignment v = StringAlignment.Center)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (!Palette.Dark)
            {
                using (StringFormat sf = Sf(h, v, ellipsis))
                using (SolidBrush b = new SolidBrush(c))
                    g.DrawString(s, f, b, r, sf);
                return;
            }
            TextFormatFlags fl = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            if (h == StringAlignment.Center) fl |= TextFormatFlags.HorizontalCenter;
            else if (h == StringAlignment.Far) fl |= TextFormatFlags.Right;
            if (v == StringAlignment.Center) fl |= TextFormatFlags.VerticalCenter;
            else if (v == StringAlignment.Far) fl |= TextFormatFlags.Bottom;
            if (ellipsis) fl |= TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, s, f, Rectangle.Round(r), c, fl);
        }

        public static void GlyphAt(Graphics g, string glyph, Font f, RectangleF r, Color c)
        {
            if (string.IsNullOrEmpty(glyph)) return;
            if (!Palette.Dark)
            {
                using (StringFormat sf = Sf(StringAlignment.Center, StringAlignment.Center, false))
                using (SolidBrush b = new SolidBrush(c))
                    g.DrawString(glyph, f, b, r, sf);
                return;
            }
            TextFormatFlags fl = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine
                | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(g, glyph, f, Rectangle.Round(r), c, fl);
        }

        public static float Measure(Graphics g, string s, Font f)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            return TextRenderer.MeasureText(s, f, new Size(100000, 1000),
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
        }

        public static List<string> Wrap(Graphics g, string text, Font f, float maxW)
        {
            List<string> res = new List<string>();
            if (text == null) return res;
            if (text.Length == 0) { res.Add(""); return res; }
            TextFormatFlags fl = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            StringBuilder line = new StringBuilder();
            float w = 0f;
            foreach (char ch in text)
            {
                float cw = TextRenderer.MeasureText(ch.ToString(), f, new Size(100000, 1000), fl).Width;
                if (w + cw > maxW && line.Length > 0)
                {
                    res.Add(line.ToString());
                    line.Length = 0;
                    w = 0f;
                }
                line.Append(ch);
                w += cw;
            }
            res.Add(line.ToString());
            return res;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Color.FromArgb(a.A,
                (int)Math.Round(a.R * (1f - t) + b.R * t),
                (int)Math.Round(a.G * (1f - t) + b.G * t),
                (int)Math.Round(a.B * (1f - t) + b.B * t));
        }

        public static Color Shade(Color c, float f)
        {
            return Color.FromArgb(c.A,
                Math.Max(0, Math.Min(255, (int)Math.Round(c.R * f))),
                Math.Max(0, Math.Min(255, (int)Math.Round(c.G * f))),
                Math.Max(0, Math.Min(255, (int)Math.Round(c.B * f))));
        }
    }

    // ---------- 层叠画布窗：逐像素 32 位 Alpha → DWM 亚克力可以透出且不压淡内容 ----------
    public abstract class CanvasForm : Form
    {
        protected bool glass;
        private Bitmap buf;
        // 常驻 32 位 DIB：GDI+ 直接画在 DIB 内存上，UpdateLayeredWindow 直接提交，
        // 不再每帧 GetHbitmap 拷贝整张位图（拖动/动画卡顿的主要来源之一）。
        private IntPtr dibDC = IntPtr.Zero, dibBmp = IntPtr.Zero, dibOld = IntPtr.Zero, dibBits = IntPtr.Zero;
        private int dibW, dibH;
        private Bitmap rawShot;          // 窗口背后内容的实时屏幕采样（不含本窗口）
        private Bitmap smallShot;        // 降采样小图（模糊在小图上做，速度快）
        private Bitmap blurShot;         // 放大回窗口尺寸的模糊背景
        private bool shotDirty = true;
        private System.Windows.Forms.Timer bgTimer;
        private System.Windows.Forms.Timer moveTimer;
        private bool sizeMove = false;
        private bool fastBackdrop = false;   // 最大化动画中：拉伸旧背景，不逐帧截屏模糊
        private Bitmap deskCache;            // 拖动/缩放开始时一次性生成的整屏模糊缓存
        private int deskVX, deskVY, deskDiv = 4;
        private byte ulwAlpha = 255;         // 整窗透明度（最小化淡出用）
        private System.Windows.Forms.Timer hideAnim;

        // 自绘“伪最大化”：用 Bounds 插值做最大化/还原动画（层叠无边框窗没有系统最大化动画）
        protected bool fakeMax = false;
        private Rectangle savedNormal;
        private System.Windows.Forms.Timer animTimer;
        private Rectangle animFrom, animTo;
        private int animStep, animSteps;
        private bool animToMax;

        protected sealed class Hot
        {
            public string Key;
            public RectangleF Rect;
            public Hot(string key, RectangleF rect) { Key = key; Rect = rect; }
        }

        protected readonly List<Hot> hots = new List<Hot>();
        private string hoverKey = "";
        private string pressedKey = "";
        private string dragKey = "";
        private Hot dragHot;

        protected string Hover { get { return hoverKey; } }
        public string UiProbe = "";

        [StructLayout(LayoutKind.Sequential)]
        protected struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        protected struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        protected struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll")]
        protected static extern bool UpdateLayeredWindow(IntPtr h, IntPtr hdcDst, ref POINT dst, ref SIZE size, IntPtr hdcSrc, ref POINT src, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("user32.dll")]
        protected static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")]
        protected static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")]
        protected static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")]
        protected static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")]
        protected static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]
        protected static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")]
        protected static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr bits, IntPtr hSection, uint offset);

        [StructLayout(LayoutKind.Sequential)]
        protected struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }
        [StructLayout(LayoutKind.Sequential)]
        protected struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }
        [DllImport("user32.dll")]
        protected static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        protected static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        protected static extern bool ShowWindowAsync(IntPtr hWnd, int cmd);

        protected const int WM_NCLBUTTONDOWN = 0xA1;
        protected const int HTCAPTION = 2;

        protected CanvasForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Black;
            SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = false;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00080000;   // WS_EX_LAYERED
                // 保留最小化/最大化窗口样式，让任务栏最小化动画与 DWM 过渡不被无边框样式吃掉
                cp.Style |= 0x00020000 | 0x00010000 | 0x00080000; // WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU
                return cp;
            }
        }

        protected virtual int WinRadius { get { return Palette.WRadius; } }

        // 已下线亚克力：自绘窗口保留，但始终使用不透明主题底色，不做屏幕采样和软件模糊。
        protected void SyncAcrylic()
        {
            if (!IsHandleCreated) return;
            Acrylic.Disable(Handle);
            AppSettings.AcrylicOn = false;
            glass = false;
            Palette.Apply(AppSettings.IsDark, false);
            shotDirty = true;
        }

        protected void UpdateShape()
        {
            if (!IsHandleCreated) return;
            // 圆角改为在位图里做透明裁剪（层叠窗的 Region 对 UpdateLayeredWindow 无效）；
            // 同时告诉 DWM 圆角偏好：还原=小圆角，最大化=不圆角。
            bool mx = IsMaxed;
            Region = null;
            // 圆角完全由层叠位图 Alpha 裁剪负责；Win11 额外关闭 DWM 系统圆角，Win10 不调用 Win11 专属属性。
            if (OsInfo.IsWindows11) BackdropFx.SetCornerPreference(Handle, 1);
        }

        // 真最大化（探针/兼容）或自绘动画最大化都算最大化状态
        protected bool IsMaxed
        {
            get { return fakeMax || WindowState == FormWindowState.Maximized; }
        }

        protected void ApplyAnimationPreference()
        {
            if (!IsHandleCreated) return;
            BackdropFx.SetTransitions(Handle, AppSettings.Animations);
        }

        // 最大化/还原：开启动画时用 ~170ms 缓动插值 Bounds，关闭时直接到位
        public void ToggleMax()
        {
            bool toMax = !IsMaxed;
            if (animTimer != null) { animTimer.Stop(); animTimer.Dispose(); animTimer = null; }
            // 兼容系统标题栏双击产生的“真最大化”：先回到普通状态，避免对最大化窗口做 Bounds 插值
            if (!toMax && WindowState == FormWindowState.Maximized)
            {
                WindowState = FormWindowState.Normal;
                fakeMax = false;
                if (!savedNormal.IsEmpty) Bounds = savedNormal;
                return;
            }
            // 层叠窗逐帧改 Bounds 会反复重建全屏位图，最大化/还原插值会卡顿；直接到位，最小化仍保留淡出。
            fastBackdrop = false;
            DisposeDeskCache();
            if (toMax) { savedNormal = Bounds; fakeMax = true; Bounds = Screen.FromControl(this).WorkingArea; }
            else { fakeMax = false; if (!savedNormal.IsEmpty) Bounds = savedNormal; }
            UpdateShape();
            return;

            if (!AppSettings.Animations)
            {
                fastBackdrop = false;
                DisposeDeskCache();
                if (toMax) { savedNormal = Bounds; fakeMax = true; Bounds = Screen.FromControl(this).WorkingArea; }
                else { fakeMax = false; if (!savedNormal.IsEmpty) Bounds = savedNormal; }
                return;
            }
            Rectangle target = toMax ? Screen.FromControl(this).WorkingArea
                                     : (savedNormal.IsEmpty ? Bounds : savedNormal);
            if (toMax) savedNormal = Bounds;
            animFrom = Bounds; animTo = target; animToMax = toMax;
            // 动画过程中从整屏缓存按新矩形裁剪，避免每帧截屏模糊
            fastBackdrop = true;
            if (glass) BuildDeskCache();
            // 动画一开始就切换圆角形态：最大化过程中方角，还原结束再恢复圆角
            fakeMax = toMax;
            animSteps = 5; animStep = 0;
            animTimer = new System.Windows.Forms.Timer();
            animTimer.Interval = 10;
            animTimer.Tick += delegate
            {
                animStep++;
                float t = animStep / (float)animSteps;
                if (t > 1f) t = 1f;
                float e = 1f - (1f - t) * (1f - t);   // ease-out quad
                int x = (int)Math.Round(animFrom.X + (animTo.X - animFrom.X) * e);
                int y = (int)Math.Round(animFrom.Y + (animTo.Y - animFrom.Y) * e);
                int w = (int)Math.Round(animFrom.Width + (animTo.Width - animFrom.Width) * e);
                int h = (int)Math.Round(animFrom.Height + (animTo.Height - animFrom.Height) * e);
                Bounds = new Rectangle(x, y, w, h);
                if (t >= 1f)
                {
                    animTimer.Stop(); animTimer.Dispose(); animTimer = null;
                    if (!animToMax) fakeMax = false;
                    fastBackdrop = false;
                    DisposeDeskCache();
                    UpdateShape();
                    shotDirty = true;
                    Redraw();
                }
            };
            animTimer.Start();
        }

        // 层叠窗没有系统最小化动画：用整窗 Alpha 快速淡出后再真正最小化；关闭动画时直接最小化
        public void StartMinimize()
        {
            if (WindowState == FormWindowState.Minimized) return;
            if (!AppSettings.Animations) { WindowState = FormWindowState.Minimized; return; }
            if (hideAnim != null) return;
            ulwAlpha = 255;
            int step = 0;
            const int steps = 7;
            hideAnim = new System.Windows.Forms.Timer();
            hideAnim.Interval = 12;
            hideAnim.Tick += delegate
            {
                step++;
                float t = step / (float)steps;
                if (t > 1f) t = 1f;
                float e = 1f - (1f - t) * (1f - t);
                ulwAlpha = (byte)Math.Round(255 * (1f - e));
                Push();
                if (t >= 1f)
                {
                    hideAnim.Stop();
                    hideAnim.Dispose();
                    hideAnim = null;
                    ulwAlpha = 255;
                    WindowState = FormWindowState.Minimized;
                }
            };
            hideAnim.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyAnimationPreference();
            if (bgTimer == null)
            {
                bgTimer = new System.Windows.Forms.Timer();
                bgTimer.Interval = 2500;
                bgTimer.Tick += delegate
                {
                    if (!IsHandleCreated || IsDisposed || WindowState == FormWindowState.Minimized) return;
                    if (!Visible || sizeMove) return;
                    shotDirty = true;
                    Redraw();
                };
            }
            bgTimer.Start();
            if (moveTimer == null)
            {
                // 拖动时背景只做约 12fps 的低分辨率采样：窗口本身由系统移动，
                // 不能让高成本截屏/模糊阻塞原生拖动消息循环。
                moveTimer = new System.Windows.Forms.Timer();
                moveTimer.Interval = 16;
                moveTimer.Tick += delegate
                {
                    if (!sizeMove || !glass || !IsHandleCreated) return;
                    shotDirty = true;
                    Redraw();
                };
            }
            SyncAcrylic();
            ApplyAnimationPreference();
            UpdateShape();
            Redraw();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized) return;   // 最小化时窗口矩形是 160×28，不能拿来重绘
            shotDirty = true;
            UpdateShape();
            Redraw();
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_ENTERSIZEMOVE = 0x0231;
            const int WM_EXITSIZEMOVE = 0x0232;
            base.WndProc(ref m);
            if (m.Msg == WM_ENTERSIZEMOVE)
            {
                sizeMove = true;
                // 整个拖动循环内持续把本窗排除出屏幕采样；只在开始时截一次整屏并模糊
                if (glass && IsHandleCreated)
                {
                    BackdropFx.SetExclude(Handle, true);
                    BuildDeskCache();
                }
                if (moveTimer != null) moveTimer.Start();
            }
            else if (m.Msg == WM_EXITSIZEMOVE)
            {
                sizeMove = false;
                if (moveTimer != null) moveTimer.Stop();
                if (IsHandleCreated) BackdropFx.SetExclude(Handle, false);
                DisposeDeskCache();
                shotDirty = true;
                Redraw();
            }
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            // 拖动中的背景刷新由 moveTimer 统一节流驱动，避免每个鼠标移动事件都截屏模糊
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            shotDirty = true;
            SyncAcrylic();
            ApplyAnimationPreference();
            UpdateShape();
            Redraw();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (bgTimer != null) { bgTimer.Stop(); bgTimer.Dispose(); bgTimer = null; }
            if (moveTimer != null) { moveTimer.Stop(); moveTimer.Dispose(); moveTimer = null; }
            if (animTimer != null) { animTimer.Stop(); animTimer.Dispose(); animTimer = null; }
            if (hideAnim != null) { hideAnim.Stop(); hideAnim.Dispose(); hideAnim = null; }
            DisposeDeskCache();
            if (rawShot != null) { rawShot.Dispose(); rawShot = null; }
            if (smallShot != null) { smallShot.Dispose(); smallShot = null; }
            if (blurShot != null) { blurShot.Dispose(); blurShot = null; }
            ReleaseDib();
            base.OnFormClosed(e);
        }

        // 高性能磨砂：先把屏幕采样缩到 1/4，在小图上盒式模糊，再双线性放大。
        // 小图上 3px 的模糊放大后等效约 12px 大半径高斯，拖动时每帧也只需极小计算量。
        private void BuildDeskCache()
        {
            DisposeDeskCache();
            if (!glass || !IsHandleCreated) return;
            try
            {
                Rectangle vs = SystemInformation.VirtualScreen;
                deskVX = vs.X; deskVY = vs.Y;
                using (Bitmap full = BackdropFx.Capture(Handle, vs, true))
                {
                    int sw = Math.Max(1, vs.Width / deskDiv);
                    int sh = Math.Max(1, vs.Height / deskDiv);
                    deskCache = new Bitmap(sw, sh, PixelFormat.Format32bppPArgb);
                    using (Graphics dg = Graphics.FromImage(deskCache))
                    {
                        dg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                        dg.DrawImage(full, 0, 0, sw, sh);
                    }
                }
                BackdropFx.BoxBlur(deskCache, 3);
            }
            catch { DisposeDeskCache(); }
        }

        private void DisposeDeskCache()
        {
            if (deskCache != null) { deskCache.Dispose(); deskCache = null; }
        }

        private void CropDeskCache(int w, int h)
        {
            if (blurShot == null || blurShot.Width != w || blurShot.Height != h)
            {
                if (blurShot != null) blurShot.Dispose();
                blurShot = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            }
            using (Graphics g = Graphics.FromImage(blurShot))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                g.Clear(Palette.WindowBg);
                float sx = (Left - deskVX) / (float)deskDiv;
                float sy = (Top - deskVY) / (float)deskDiv;
                float sw = w / (float)deskDiv;
                float sh = h / (float)deskDiv;
                RectangleF src = new RectangleF(sx, sy, sw, sh);
                g.DrawImage(deskCache, new RectangleF(0, 0, w, h), src, GraphicsUnit.Pixel);
            }
        }

        private void RefreshBackdrop(int w, int h)
        {
            if (blurShot != null && blurShot.Width == w && blurShot.Height == h && !shotDirty) return;

            // 拖动/最大化动画中：直接从一次性整屏模糊缓存里按当前窗口位置裁剪，
            // 不再截屏、不再模糊，单帧只剩一次贴图，因此可以跑到显示器刷新节奏。
            if ((sizeMove || fastBackdrop) && deskCache != null)
            {
                CropDeskCache(w, h);
                shotDirty = false;
                return;
            }

            // 最大化/还原动画中尺寸连续变化且没有整屏缓存时：拉伸上一帧模糊结果
            if (fastBackdrop && blurShot != null)
            {
                if (blurShot.Width != w || blurShot.Height != h)
                {
                    Bitmap nb = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                    using (Graphics ng = Graphics.FromImage(nb))
                    {
                        ng.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                        ng.DrawImage(blurShot, 0, 0, w, h);
                    }
                    blurShot.Dispose();
                    blurShot = nb;
                }
                shotDirty = false;
                return;
            }

            bool keepExclude = sizeMove;   // 拖动循环内捕获亲和性已持续开启，不要每帧恢复
            Bitmap full = BackdropFx.Capture(Handle, new Rectangle(Left, Top, w, h), keepExclude);
            try
            {
                // 拖动中进一步降分辨率、减小模糊半径，优先保证跟手；松手后再出清晰版
                int div = sizeMove ? 7 : 4;
                int blurR = sizeMove ? 2 : 3;
                int sw = Math.Max(1, w / div), sh = Math.Max(1, h / div);
                if (smallShot == null || smallShot.Width != sw || smallShot.Height != sh)
                {
                    if (smallShot != null) smallShot.Dispose();
                    smallShot = new Bitmap(sw, sh, PixelFormat.Format32bppPArgb);
                }
                using (Graphics sg = Graphics.FromImage(smallShot))
                {
                    sg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    sg.DrawImage(full, new Rectangle(0, 0, sw, sh));
                }
                BackdropFx.BoxBlur(smallShot, blurR);

                if (blurShot == null || blurShot.Width != w || blurShot.Height != h)
                {
                    if (blurShot != null) blurShot.Dispose();
                    blurShot = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                }
                using (Graphics bg = Graphics.FromImage(blurShot))
                {
                    bg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    bg.DrawImage(smallShot, new Rectangle(0, 0, w, h));
                }
                shotDirty = false;
            }
            finally
            {
                full.Dispose();
            }
        }

        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected abstract void Paint(Graphics g, int w, int h);

        public void Redraw()
        {
            if (!IsHandleCreated || IsDisposed) return;
            if (WindowState == FormWindowState.Minimized) return;   // 最小化时窗口矩形是 160×28，不能当画布尺寸
            // 用外框尺寸而非 ClientSize：Application.Run 首次建窗时 WinForms 会短暂带上边框样式
            // （ClientSize 少 6×29），若用 ClientSize 调 UpdateLayeredWindow 会把窗体一轮轮缩小。
            int w = Width, h = Height;
            if (w <= 0 || h <= 0) return;
            EnsureDib(w, h);
            hots.Clear();
            using (Graphics g = Graphics.FromImage(buf))
            {
                Ui.Prepare(g);
                g.Clear(Color.FromArgb(0, 0, 0, 0));
                if (glass)
                {
                    RefreshBackdrop(w, h);
                    if (blurShot != null) g.DrawImage(blurShot, 0, 0, w, h);
                }
                Paint(g, w, h);
            }
            // 背景/不透明底色已覆盖整个客户区，GDI 文字不会改 Alpha，无需每帧全量补 Alpha。
            // 圆角透明裁剪（抗锯齿）；最大化时方圆铺满
            float rad = IsMaxed ? 0f : WinRadius;
            if (rad > 0f) BackdropFx.MaskRoundedCorners(buf, rad);
            Push();
        }

        // 验收用：把当前层叠画布内容（真实显示内容，含 Alpha 圆角）保存为 PNG
        public void SaveSnapshot(string path)
        {
            if (buf == null) return;
            try
            {
                string dir = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                using (Bitmap outBmp = new Bitmap(buf.Width, buf.Height, PixelFormat.Format32bppArgb))
                {
                    using (Graphics gg = Graphics.FromImage(outBmp))
                    {
                        gg.CompositingMode = CompositingMode.SourceCopy;
                        gg.DrawImage(buf, 0, 0, buf.Width, buf.Height);
                    }
                    outBmp.Save(path, ImageFormat.Png);
                }
            }
            catch { }
        }

        private void EnsureDib(int w, int h)
        {
            if (buf != null && dibW == w && dibH == h) return;
            ReleaseDib();
            IntPtr screenDc = GetDC(IntPtr.Zero);
            try
            {
                BITMAPINFO bi = new BITMAPINFO();
                bi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bi.bmiHeader.biWidth = w;
                bi.bmiHeader.biHeight = -h;   // 自上而下
                bi.bmiHeader.biPlanes = 1;
                bi.bmiHeader.biBitCount = 32;
                bi.bmiHeader.biCompression = 0; // BI_RGB
                dibBmp = CreateDIBSection(screenDc, ref bi, 0, out dibBits, IntPtr.Zero, 0);
                dibDC = CreateCompatibleDC(screenDc);
                dibOld = SelectObject(dibDC, dibBmp);
            }
            finally { ReleaseDC(IntPtr.Zero, screenDc); }
            dibW = w; dibH = h;
            // GDI+ 直接包装 DIB 内存，绘制结果无需再拷贝即可交给 UpdateLayeredWindow
            buf = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, dibBits);
        }

        private void ReleaseDib()
        {
            if (buf != null) { buf.Dispose(); buf = null; }
            if (dibDC != IntPtr.Zero)
            {
                if (dibOld != IntPtr.Zero) { SelectObject(dibDC, dibOld); dibOld = IntPtr.Zero; }
                DeleteDC(dibDC);
                dibDC = IntPtr.Zero;
            }
            if (dibBmp != IntPtr.Zero) { DeleteObject(dibBmp); dibBmp = IntPtr.Zero; }
            dibBits = IntPtr.Zero; dibW = dibH = 0;
        }

        private void Push()
        {
            if (buf == null || dibDC == IntPtr.Zero || !IsHandleCreated) return;
            IntPtr screenDc = GetDC(IntPtr.Zero);
            POINT dst = new POINT(); dst.X = Left; dst.Y = Top;
            SIZE sz = new SIZE(); sz.cx = dibW; sz.cy = dibH;
            POINT src = new POINT(); src.X = 0; src.Y = 0;
            BLENDFUNCTION bf = new BLENDFUNCTION();
            bf.BlendOp = 0; bf.BlendFlags = 0; bf.SourceConstantAlpha = ulwAlpha; bf.AlphaFormat = 1;
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref sz, dibDC, ref src, 0, ref bf, 2);
            ReleaseDC(IntPtr.Zero, screenDc);
        }

        protected Hot AddHot(string key, RectangleF r)
        {
            Hot h = new Hot(key, r);
            hots.Add(h);
            return h;
        }

        protected bool IsHover(string key) { return hoverKey == key; }

        private Hot FindHot(Point p)
        {
            for (int i = hots.Count - 1; i >= 0; i--)
                if (hots[i].Rect.Contains(p.X, p.Y)) return hots[i];
            return null;
        }

        private Hot FindByKey(string key)
        {
            for (int i = 0; i < hots.Count; i++)
                if (hots[i].Key == key) return hots[i];
            return null;
        }

        protected virtual void OnHotClick(string key) { }
        protected virtual void OnHotDrag(string key, float ratio) { }
        protected virtual void OnHotDragEnd(string key) { }
        protected virtual void OnEsc() { }
        protected virtual void OnWheelAt(int delta, Point p) { }
        protected virtual bool DraggableArea(Point p) { return true; }
        protected virtual bool IsDragHot(string key) { return false; }

        protected void BeginWindowDrag()
        {
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Hot h = FindHot(e.Location);
            if (h != null)
            {
                if (IsDragHot(h.Key))
                {
                    dragKey = h.Key;
                    dragHot = h;
                    OnHotDrag(h.Key, Ratio(dragHot, e.Location));
                    return;
                }
                pressedKey = h.Key;
                return;
            }
            pressedKey = "";
            if (DraggableArea(e.Location)) BeginWindowDrag();
        }

        private static float Ratio(Hot h, Point p)
        {
            float w = h.Rect.Width;
            if (w <= 1f) return 0f;
            float v = (p.X - h.Rect.Left) / w;
            if (v < 0f) v = 0f;
            if (v > 1f) v = 1f;
            return v;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragKey.Length > 0 && dragHot != null)
            {
                OnHotDrag(dragKey, Ratio(dragHot, e.Location));
                return;
            }
            Hot h = FindHot(e.Location);
            string k = h == null ? "" : h.Key;
            if (k != hoverKey)
            {
                hoverKey = k;
                Cursor = k.Length > 0 ? Cursors.Hand : Cursors.Default;
                Redraw();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragKey.Length > 0)
            {
                string dk = dragKey;
                dragKey = "";
                dragHot = null;
                OnHotDragEnd(dk);
                return;
            }
            if (pressedKey.Length > 0)
            {
                Hot h = FindHot(e.Location);
                string k = pressedKey;
                pressedKey = "";
                if (h != null && h.Key == k) OnHotClick(k);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (dragKey.Length == 0 && hoverKey.Length > 0)
            {
                hoverKey = "";
                Cursor = Cursors.Default;
                Redraw();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            OnWheelAt(e.Delta, e.Location);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                OnEsc();
                e.Handled = true;
            }
        }
    }
// ---------- 主窗口（全自绘层叠画布：786×697 @ (567,191)） ----------
    public sealed class MainForm : CanvasForm
    {
        private struct RepLine
        {
            public string Text; public int Kind;
            public RepLine(string t, int k) { Text = t; Kind = k; }
        }

        private List<Target> targets = new List<Target>();
        private long recycleSize;
        private long lastTotal;
        private bool busy;
        private bool scanning;
        private bool listPlaceholder;
        private string logFile = "";
        private string lastLogPath = "";
        private string freeText = "C盘可用 —";
        private string totalText = "";
        private string statusText = "准备就绪";
        private int listScroll;
        private int listVis = 12;
        private int reportScroll;
        private int reportVis = 8;
        private float marquee;
        private float? determinateProgress;
        private System.Windows.Forms.Timer marqueeTimer;
        private System.Windows.Forms.Timer recycleProgressTimer;
        private long recycleStartBytes;
        private long recycleStartItems;
        private readonly List<RepLine> rep = new List<RepLine>();
        private readonly List<RepLine> repWrapped = new List<RepLine>();
        private bool repDirty = true;
        private float repWrapW = -1f;
        private RectangleF rcListCache, rcRepCache;

        protected override bool ShowWithoutActivation { get { return true; } }

        public MainForm()
        {
            AppSettings.Load();
            Text = BuildInfo.ProductName;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(786, 697);
            Rectangle sb = Screen.PrimaryScreen.Bounds;
            Location = new Point((sb.Width - 786) / 2, (sb.Height - 697) / 2);   // 1920×1080 → (567,191)
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }
            Palette.Apply(AppSettings.IsDark, false);

            marqueeTimer = new System.Windows.Forms.Timer();
            marqueeTimer.Interval = 45;
            marqueeTimer.Tick += delegate
            {
                marquee += 0.035f;
                if (marquee > 1f) marquee -= 1f;
                if (busy) Redraw();
            };

            Load += delegate
            {
                StartScan();
                if (UiProbe == "settings") BeginInvoke((MethodInvoker)delegate { OpenSettings(0); });
                else if (UiProbe == "settings-clean") BeginInvoke((MethodInvoker)delegate { OpenSettings(1); });
                else if (UiProbe == "settings-sys") BeginInvoke((MethodInvoker)delegate { OpenSettings(2); });
                if (UiProbe == "themedark" || UiProbe == "themelight" || UiProbe == "accentred" || UiProbe == "max"
                    || UiProbe == "acrylicoff" || UiProbe == "customtea")
                {
                    System.Windows.Forms.Timer tq = new System.Windows.Forms.Timer();
                    tq.Interval = 8000;
                    tq.Tick += delegate
                    {
                        tq.Stop();
                        tq.Dispose();
                        if (UiProbe == "max") { fakeMax = true; Bounds = Screen.FromControl(this).WorkingArea; return; }
                        if (UiProbe == "themedark") AppSettings.ThemeMode = "dark";
                        else if (UiProbe == "themelight") AppSettings.ThemeMode = "light";
                        else if (UiProbe == "accentred") AppSettings.AccentName = "red";
                        else if (UiProbe == "acrylicoff") AppSettings.AcrylicOn = false;
                        else if (UiProbe == "customtea") { AppSettings.AccentName = "custom"; AppSettings.CustomAccent = "#0FA3A3"; }
                        AppSettings.Save();
                        ApplySettings();
                    };
                    tq.Start();
                }
                if (UiProbe.StartsWith("dump"))
                {
                    System.Windows.Forms.Timer td = new System.Windows.Forms.Timer();
                    td.Interval = 9000;
                    td.Tick += delegate { td.Stop(); td.Dispose(); RunDump(); };
                    td.Start();
                }
                if (UiProbe == "recycler" || UiProbe == "clean")
                {
                    System.Windows.Forms.Timer tp = new System.Windows.Forms.Timer();
                    tp.Interval = 8000;
                    tp.Tick += delegate
                    {
                        tp.Stop();
                        tp.Dispose();
                        if (UiProbe == "recycler") EmptyRecycleBin();
                        else StartClean();
                    };
                    tp.Start();
                }
            };
        }

        public void ApplySettings()
        {
            if (!IsHandleCreated)
            {
                Palette.Apply(AppSettings.IsDark, false);
                return;
            }
            SyncAcrylic();
            ApplyAnimationPreference();
            UpdateShape();
            Redraw();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (recycleProgressTimer != null)
            {
                recycleProgressTimer.Stop();
                recycleProgressTimer.Dispose();
                recycleProgressTimer = null;
            }
            base.OnFormClosed(e);
        }

        private void OpenSettings(int page)
        {
            SettingsDialog d = new SettingsDialog(this, page);
            if (UiProbe == "dumpset" || UiProbe == "dumpsetdark" || UiProbe == "dumppick")
            {
                // 验收：弹窗自己保存快照后关闭（不阻塞消息循环）
                string tag = AppSettings.IsDark ? "dark" : "light";
                d.DumpPath = System.IO.Path.Combine(DumpDir(), "settings_" + tag + ".png");
                if (UiProbe == "dumppick") ColorPickerDialog.NextDumpPath = System.IO.Path.Combine(DumpDir(), "picker_" + tag + ".png");
                d.FormClosed += delegate { d.Dispose(); };
                d.Show(this);
                return;
            }
            using (d)
            {
                d.ShowDialog(this);
            }
            ApplySettings();
        }

        private static string DumpDir()
        {
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCClean", "dump");
            try { System.IO.Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        // 验收探针：把真实层叠画布位图落盘成 PNG（不受桌面遮挡影响）
        private void RunDump()
        {
            string dir = DumpDir();
            string tag = "light";
            if (UiProbe == "dumpdark") { AppSettings.ThemeMode = "dark"; tag = "dark"; ApplySettings(); }
            if (UiProbe == "dumpcustom") { AppSettings.AccentName = "custom"; AppSettings.CustomAccent = "#0FA3A3"; tag = "custom"; ApplySettings(); }
            ApplySettings();
            SaveSnapshot(System.IO.Path.Combine(dir, "main_" + tag + ".png"));
            if (UiProbe == "dumpset") { OpenSettings(0); return; }
            if (UiProbe == "dumpsetdark") { AppSettings.ThemeMode = "dark"; ApplySettings(); OpenSettings(0); return; }
            if (UiProbe == "dumppick") { OpenSettings(0); return; }
            if (UiProbe == "dumpdlg")
            {
                AppDialog.NextDumpPath = System.IO.Path.Combine(dir, "dialog_" + tag + ".png");
                AppDialog.Confirm(this, "清空回收站", "确定要清空回收站吗？清空后文件不可恢复，需要你手动确认。", "清空回收站", "取消", true);
            }
        }

        private static Color KindColor(int k)
        {
            if (k == 1) return Palette.SubText;
            if (k == 2) return Palette.AccentInk;
            if (k == 3) return Palette.Success;
            if (k == 4) return Palette.Danger;
            return Palette.Text;
        }

        // ================= 绘制 =================
        private void WinBtn(Graphics g, string key, RectangleF r, string glyph, bool close)
        {
            bool hv = IsHover(key);
            // 平时无底色方框；悬停时恢复反馈色，关闭键保持红底白叉。
            if (hv)
            {
                Color hoverFill = close ? Palette.Danger : Palette.Sel;
                Ui.Fill(g, r, Palette.BtnRadius, hoverFill);
            }
            Color fore = (hv && close) ? Color.White : Palette.Text;
            Ui.GlyphAt(g, glyph, Ui.Glyph(9.5f), r, fore);
            AddHot(key, r);
        }

        private void ActBtn(Graphics g, string key, RectangleF r, string text, int style, bool enabled)
        {
            bool hv = enabled && IsHover(key);
            Color fill, border, fore;
            if (!enabled)
            {
                fill = Palette.Disabled; border = Palette.Line; fore = Palette.DisabledText;
            }
            else if (style == 1)
            {
                fill = hv ? Color.FromArgb(255, Palette.AccentHover) : Color.FromArgb(236, Palette.AccentFill);
                border = fill;
                fore = Palette.OnAccent;
            }
            else if (style == 2)
            {
                fill = hv ? Palette.DangerSoft : Palette.Soft;
                border = Palette.DangerLine;
                fore = Palette.Danger;
            }
            else
            {
                fill = hv ? Palette.Sel : Palette.Soft;
                border = hv ? Color.FromArgb((int)Math.Min(255, (int)Palette.Accent.A), (int)(Palette.Accent.R * 0.55 + Palette.Line.R * 0.45), (int)(Palette.Accent.G * 0.55 + Palette.Line.G * 0.45), (int)(Palette.Accent.B * 0.55 + Palette.Line.B * 0.45)) : Palette.Line;
                fore = Palette.Text;
            }
            Ui.FillBorder(g, r, Palette.BtnRadius, fill, border, 1f);
            Ui.Text(g, text, Ui.F(9.5f, style == 1 && !Palette.AccentUsesDarkText), r, fore, StringAlignment.Center, false, StringAlignment.Center);
            if (enabled) AddHot(key, r);
        }

        private void RebuildReport(float w)
        {
            repWrapped.Clear();
            Font f = Ui.F(9f);
            foreach (RepLine rl in rep)
            {
                List<string> parts = Ui.Wrap(null, rl.Text, f, w);
                for (int i = 0; i < parts.Count; i++) repWrapped.Add(new RepLine(parts[i], rl.Kind));
            }
            repDirty = false;
            repWrapW = w;
        }

        protected override void Paint(Graphics g, int W, int H)
        {
            bool mx = IsMaxed;
            float R = mx ? 0f : Palette.WRadius;

            // 窗口底：整块统一的亚克力底色 + 背景模糊，不做上下渐变条
            if (glass) Ui.Fill(g, new RectangleF(0, 0, W, H), R, Palette.Backdrop);
            else Ui.Fill(g, new RectangleF(0, 0, W, H), R, Palette.WindowBg);

            // 标题区
            Ui.Text(g, freeText, Ui.F(17.5f, true), new RectangleF(18, 5, W - 260, 30), Palette.AccentInk, StringAlignment.Near, false, StringAlignment.Center);
            Ui.Text(g, totalText, Ui.F(9.5f), new RectangleF(18, 35, W - 260, 20), Palette.SubText, StringAlignment.Near, true, StringAlignment.Center);

            // 窗口按钮（右起：关闭 / 最大化 / 最小化 / 设置）
            float bw = 40f, bh = 30f, by = 14f;
            float cx = W - 64f;
            RectangleF rClose = new RectangleF(cx, by, bw, bh);
            RectangleF rMax = new RectangleF(cx - 46f, by, bw, bh);
            RectangleF rMin = new RectangleF(cx - 92f, by, bw, bh);
            RectangleF rSet = new RectangleF(cx - 138f, by, bw, bh);
            WinBtn(g, "wclose", rClose, "\uE8BB", true);
            WinBtn(g, "wmax", rMax, mx ? "\uE923" : "\uE922", false);
            WinBtn(g, "wmin", rMin, "\uE921", false);
            WinBtn(g, "wset", rSet, "\uE713", false);

            float extra = Math.Max(0f, H - 697f);
            float cardX = 14f, cardW = W - 28f;
            float listY = 64f, listH = 316f + extra * 0.34f;
            float btY = listY + listH + 18f, btH = 34f;
            float capY = btY + btH + 6f;
            float repY = capY + 22f;
            float repBottom = H - 54f;

            // ---- 列表卡片 ----
            RectangleF rcList = new RectangleF(cardX, listY, cardW, listH);
            rcListCache = rcList;
            Ui.FillBorder(g, rcList, Palette.CardRadius, Palette.CardFill, Palette.CardLine, 1f);
            float sizeCol = rcList.X + cardW * 0.44f;
            float descCol = rcList.X + cardW * 0.607f;
            float hx = rcList.X + 16f;
            float hh = 28f, hy = rcList.Y + 2f;
            Ui.Text(g, "清理项目", Ui.F(9.2f), new RectangleF(hx, hy, sizeCol - hx - 8, hh), Palette.HeaderText, StringAlignment.Near, true, StringAlignment.Center);
            Ui.Text(g, "可清理", Ui.F(9.2f), new RectangleF(sizeCol, hy, descCol - sizeCol - 8, hh), Palette.HeaderText, StringAlignment.Near, true, StringAlignment.Center);
            Ui.Text(g, "说明", Ui.F(9.2f), new RectangleF(descCol, hy, rcList.Right - descCol - 16, hh), Palette.HeaderText, StringAlignment.Near, true, StringAlignment.Center);
            using (Pen hp = new Pen(Palette.CardLine, 1f)) g.DrawLine(hp, rcList.X + 12f, hy + hh, rcList.Right - 12f, hy + hh);

            float rowTop = hy + hh + 4f, rowH = 22.4f, rowBottom = rcList.Bottom - 6f;
            int visRows = Math.Max(1, (int)((rowBottom - rowTop) / rowH));
            listVis = visRows;
            Font fRow = Ui.F(9.5f);
            if (listPlaceholder)
            {
                Ui.Text(g, "（正在统计各项大小，请稍候…）", fRow, new RectangleF(hx, rowTop, rcList.Width - 32, rowH), Palette.SubText, StringAlignment.Near, true);
            }
            else
            {
                int totalRows = targets.Count + (recycleSize > 0 ? 1 : 0);
                int maxScroll = Math.Max(0, totalRows - visRows);
                if (listScroll > maxScroll) listScroll = maxScroll;
                if (listScroll < 0) listScroll = 0;
                for (int i = 0; i < visRows; i++)
                {
                    int idx = listScroll + i;
                    if (idx >= totalRows) break;
                    float ry = rowTop + i * rowH;
                    if (idx < targets.Count)
                    {
                        Target t = targets[idx];
                        Ui.Text(g, t.Name, fRow, new RectangleF(hx, ry, sizeCol - hx - 10, rowH), Palette.Text, StringAlignment.Near, true);
                        Ui.Text(g, Fmt(t.Size), fRow, new RectangleF(sizeCol, ry, descCol - sizeCol - 10, rowH), Palette.Text, StringAlignment.Near, true);
                        Ui.Text(g, t.Note, fRow, new RectangleF(descCol, ry, rcList.Right - descCol - 16, rowH), KindColor(t.NoteKind), StringAlignment.Near, true);
                    }
                    else
                    {
                        Ui.Text(g, "回收站（不自动清理）", fRow, new RectangleF(hx, ry, sizeCol - hx - 10, rowH), Palette.SubText, StringAlignment.Near, true);
                        Ui.Text(g, Fmt(recycleSize), fRow, new RectangleF(sizeCol, ry, descCol - sizeCol - 10, rowH), Palette.SubText, StringAlignment.Near, true);
                        Ui.Text(g, "删除后不可恢复，需你手动确认", fRow, new RectangleF(descCol, ry, rcList.Right - descCol - 16, rowH), Palette.SubText, StringAlignment.Near, true);
                    }
                }
                if (maxScroll > 0)
                {
                    float trackX = rcList.Right - 8f, trackY = rowTop, trackH = rowBottom - rowTop;
                    Ui.Fill(g, new RectangleF(trackX, trackY, 3f, trackH), 1.5f, Palette.Track);
                    float th = Math.Max(22f, trackH * visRows / (float)totalRows);
                    float ty = trackY + (trackH - th) * (listScroll / (float)maxScroll);
                    Ui.Fill(g, new RectangleF(trackX, ty, 3f, th), 1.5f, Palette.Line);
                }
            }

            // ---- 功能按钮 ----
            float bx = cardX;
            RectangleF rScan = new RectangleF(bx, btY, 120, btH); bx += 129f;
            RectangleF rClean = new RectangleF(bx, btY, 152, btH); bx += 161f;
            RectangleF rAdmin = new RectangleF(bx, btY, 148, btH); bx += 157f;
            RectangleF rRbOpen = new RectangleF(bx, btY, 124, btH); bx += 133f;
            RectangleF rRbEmpty = new RectangleF(bx, btY, 169, btH);
            ActBtn(g, "rescan", rScan, "重新扫描", 0, !busy);
            ActBtn(g, "clean", rClean, "开始清理", 1, !busy);
            ActBtn(g, "admin", rAdmin, "管理员模式重启", 0, !busy);
            ActBtn(g, "rbopen", rRbOpen, "打开回收站", 0, true);
            ActBtn(g, "rbempty", rRbEmpty, "清空回收站", 2, !busy);

            // ---- 报告区 ----
            Ui.Text(g, "清理报告", Ui.F(9.2f), new RectangleF(18, capY, 200, 18), Palette.SubText, StringAlignment.Near);
            RectangleF rcRep = new RectangleF(cardX, repY, cardW, Math.Max(40f, repBottom - repY));
            rcRepCache = rcRep;
            Ui.FillBorder(g, rcRep, Palette.CardRadius, Palette.CardFill, Palette.CardLine, 1f);
            float tw = rcRep.Width - 34f;
            if (repDirty || Math.Abs(repWrapW - tw) > 0.5f) RebuildReport(tw);
            Font fRep = Ui.F(9f);
            float lineH = 18f;
            float listTop = rcRep.Y + 9f;
            int vis = Math.Max(1, (int)((rcRep.Height - 14f) / lineH));
            reportVis = vis;
            if (repWrapped.Count == 0)
            {
                Ui.Text(g, "清理报告会显示在这里。", fRep, new RectangleF(rcRep.X + 14, listTop, tw, 20), Palette.SubText, StringAlignment.Near);
            }
            else
            {
                int maxScroll = Math.Max(0, repWrapped.Count - vis);
                if (reportScroll > maxScroll) reportScroll = maxScroll;
                if (reportScroll < 0) reportScroll = 0;
                for (int i = 0; i < vis; i++)
                {
                    int idx = reportScroll + i;
                    if (idx >= repWrapped.Count) break;
                    RepLine rl = repWrapped[idx];
                    Ui.Text(g, rl.Text, fRep, new RectangleF(rcRep.X + 14, listTop + i * lineH, tw, lineH), KindColor(rl.Kind), StringAlignment.Near, true, StringAlignment.Center);
                }
                if (maxScroll > 0)
                {
                    float trackX = rcRep.Right - 9f, trackY = rcRep.Y + 8f, trackH = rcRep.Height - 16f;
                    Ui.Fill(g, new RectangleF(trackX, trackY, 3f, trackH), 1.5f, Palette.Track);
                    float th = Math.Max(24f, trackH * vis / (float)repWrapped.Count);
                    float ty = trackY + (trackH - th) * (reportScroll / (float)maxScroll);
                    Ui.Fill(g, new RectangleF(trackX, ty, 3f, th), 1.5f, Palette.Line);
                }
            }

            // ---- 进度条 ----
            RectangleF rbBar = new RectangleF(14, H - 44f, W - 28f, 4f);
            Ui.Fill(g, rbBar, 2f, Palette.Track);
            if (busy)
            {
                if (determinateProgress.HasValue)
                {
                    float pv = Math.Max(0f, Math.Min(1f, determinateProgress.Value));
                    float fillW = rbBar.Width * pv;
                    if (fillW > 1f) Ui.Fill(g, new RectangleF(rbBar.X, rbBar.Y, fillW, rbBar.Height), 2f, Palette.Accent);
                }
                else
                {
                    float segW = Math.Min(200f, rbBar.Width * 0.26f);
                    float sx = rbBar.X + (rbBar.Width + segW) * marquee - segW;
                    float l = Math.Max(rbBar.X, sx), r = Math.Min(rbBar.Right, sx + segW);
                    if (r > l) Ui.Fill(g, new RectangleF(l, rbBar.Y, r - l, rbBar.Height), 2f, Palette.Accent);
                }
            }

            // ---- 状态栏 ----
            Ui.Text(g, statusText, Ui.F(9f), new RectangleF(16, H - 34f, W - 32f, 20f), Palette.SubText, StringAlignment.Near, true, StringAlignment.Center);
        }

        // ================= 输入 =================
        protected override bool DraggableArea(Point p)
        {
            return !IsMaxed && p.Y < 58;
        }

        protected override void OnHotClick(string key)
        {
            if (key == "wset") OpenSettings(0);
            else if (key == "wmin") StartMinimize();
            else if (key == "wmax") ToggleMax();
            else if (key == "wclose") Close();
            else if (key == "rescan") StartScan();
            else if (key == "clean") StartClean();
            else if (key == "admin") RestartAsAdmin();
            else if (key == "rbopen") OpenRecycleBin();
            else if (key == "rbempty") EmptyRecycleBin();
        }

        protected override void OnEsc() { }

        protected override void OnWheelAt(int delta, Point p)
        {
            int step = delta > 0 ? -3 : 3;
            if (rcListCache.Contains(p)) { listScroll += step; Redraw(); }
            else if (rcRepCache.Contains(p)) { reportScroll += step * 2; Redraw(); }
        }

        // ================= 扫描 =================
        private void EnsureMarquee(bool on)
        {
            if (on) { marquee = 0f; if (!marqueeTimer.Enabled) marqueeTimer.Start(); }
            else marqueeTimer.Stop();
        }

        private void StartScan()
        {
            if (busy) return;
            busy = true;
            scanning = true;
            statusText = "正在扫描可清理的空间…";
            totalText = "正在扫描…";
            EnsureMarquee(true);
            AppendLog("开始扫描（只读，不删除任何文件）", 1);
            listPlaceholder = true;
            Redraw();

            ThreadPool.QueueUserWorkItem(delegate
            {
                List<Target> found = BuildTargets();
                long total = 0;
                foreach (Target t in found)
                {
                    t.Size = Measure(t);
                    total += t.Size;
                }
                long rb = RecycleBinSize();
                long free = FreeSpace();
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        targets = found;
                        recycleSize = rb;
                        FillList(total);
                        freeText = "C盘可用 " + Fmt(free);
                        totalText = "可清理约 " + Fmt(total);
                        scanning = false;
                        if (lastLogPath.Length > 0) statusText = "清理完成 · 已刷新扫描 · 报告：" + lastLogPath;
                        else statusText = IsAdmin() ? "扫描完成 · 已具备管理员权限" : "扫描完成 · 当前普通权限，系统级项目将跳过（点“管理员模式重启”可全清）";
                        busy = false;
                        EnsureMarquee(false);
                        Redraw();
                    });
                }
                catch { }
            });
        }

        private void FillList(long total)
        {
            lastTotal = total;
            listPlaceholder = false;
            listScroll = 0;
            bool admin = IsAdmin();
            foreach (Target t in targets)
            {
                if (t.NeedAdmin && !admin) { t.Note = "需管理员权限（将跳过）"; t.NoteKind = 0; }
                else if (t.Size <= 0) { t.Note = "无需清理"; t.NoteKind = 0; }
                else { t.Note = "可清理"; t.NoteKind = 0; }
            }
        }

        // ================= 清理 =================
        private void ClearReport()
        {
            rep.Clear();
            repWrapped.Clear();
            repDirty = true;
            reportScroll = 0;
        }

        private void StartClean()
        {
            if (busy) return;
            long total = 0;
            foreach (Target t in targets) total += t.Size;
            if (total <= 0)
            {
                AppDialog.Info(this, "没有需要清理的内容", "当前没有可清理的缓存，过一会儿再试即可。");
                return;
            }
            busy = true;
            ClearReport();
            EnsureMarquee(true);
            AppendLog("=== 清理开始 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===", 0);
            bool admin = IsAdmin();
            long freeBefore = FreeSpace();
            Redraw();

            ThreadPool.QueueUserWorkItem(delegate
            {
                long freed = 0;
                StringBuilder report = new StringBuilder();
                report.AppendLine("=== PC Clean 清理报告 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");
                report.AppendLine("权限：" + (admin ? "管理员" : "普通用户"));

                foreach (Target t in targets)
                {
                    if (t.NeedAdmin && !admin)
                    {
                        PostRow(t, "已跳过（需管理员）", 1);
                        report.AppendLine(t.Name + "：跳过（需管理员权限）");
                        continue;
                    }
                    if (t.Size <= 0)
                    {
                        PostRow(t, "无需清理", 1);
                        continue;
                    }
                    PostRow(t, "清理中…", 2);
                    long f = CleanOne(t);
                    freed += f;
                    PostRow(t, "已释放 " + Fmt(f), 3);
                    string line = string.Format("{0}：释放 {1}", t.Name, Fmt(f));
                    AppendLog(line, f > 0 ? 3 : 1);
                    report.AppendLine(line);
                }

                long freeAfter = FreeSpace();
                string summary = string.Format("实际释放约 {0}（C盘可用 {1} → {2}）", Fmt(freed), Fmt(freeBefore), Fmt(freeAfter));
                report.AppendLine(summary);
                AppendLog("=== 清理完成：" + summary + " ===", 0);

                try
                {
                    if (AppSettings.SaveReport)
                    {
                        string dir = AppSettings.EffectiveReportDir;
                        Directory.CreateDirectory(dir);
                        logFile = Path.Combine(dir, "clean_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
                        File.WriteAllText(logFile, report.ToString(), Encoding.UTF8);
                    }
                    else
                    {
                        logFile = "";
                    }
                }
                catch { }

                lastLogPath = logFile;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        EnsureMarquee(false);
                        statusText = logFile.Length > 0
                            ? "清理完成 · 报告：" + logFile
                            : "清理完成 · 已在设置中关闭报告保存";
                        busy = false;
                        Redraw();
                        if (AppSettings.AutoRescan) StartScan();
                    });
                }
                catch { }
            });
        }

        private long CleanOne(Target t)
        {
            if (t.Name.StartsWith("Windows 更新缓存"))
            {
                return CleanWithService(t);
            }
            long sum = 0;
            foreach (string p in t.Paths)
            {
                if (!IsSafePath(p)) continue;
                if (t.ThumbOnly) sum += CleanThumbs(p);
                else sum += CleanPath(p);
            }
            return sum;
        }

        private long CleanWithService(Target t)
        {
            long sum = 0;
            bool wasRunning = false;
            ServiceController sc = null;
            try
            {
                sc = new ServiceController("wuauserv");
                wasRunning = (sc.Status == ServiceControllerStatus.Running);
                if (wasRunning)
                {
                    sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                }
            }
            catch { }
            try
            {
                foreach (string p in t.Paths)
                {
                    if (IsSafePath(p)) sum += CleanPath(p);
                }
            }
            finally
            {
                try { if (sc != null && wasRunning) sc.Start(); }
                catch { }
            }
            return sum;
        }

        private long CleanPath(string p)
        {
            try
            {
                if (File.Exists(p))
                {
                    long len = new FileInfo(p).Length;
                    try
                    {
                        File.SetAttributes(p, FileAttributes.Normal);
                        File.Delete(p);
                        return len;
                    }
                    catch { return 0; }
                }
                if (!Directory.Exists(p)) return 0;
                long before = DirSize(p);
                DeleteChildren(p);
                long after = DirSize(p);
                long d = before - after;
                return d > 0 ? d : 0;
            }
            catch { return 0; }
        }

        private long CleanThumbs(string dir)
        {
            if (!Directory.Exists(dir)) return 0;
            long sum = 0;
            try
            {
                string[] files = Directory.GetFiles(dir, "thumbcache_*");
                foreach (string f in files)
                {
                    try
                    {
                        long len = new FileInfo(f).Length;
                        File.SetAttributes(f, FileAttributes.Normal);
                        File.Delete(f);
                        sum += len;
                    }
                    catch { }
                }
            }
            catch { }
            return sum;
        }

        private static void DeleteChildren(string dir)
        {
            string[] files = null;
            string[] dirs = null;
            try { files = Directory.GetFiles(dir); }
            catch { }
            if (files != null)
            {
                foreach (string f in files)
                {
                    try
                    {
                        File.SetAttributes(f, FileAttributes.Normal);
                        File.Delete(f);
                    }
                    catch { }
                }
            }
            try { dirs = Directory.GetDirectories(dir); }
            catch { }
            if (dirs != null)
            {
                foreach (string d in dirs)
                {
                    try { Directory.Delete(d, true); }
                    catch
                    {
                        DeleteChildren(d);
                        try { Directory.Delete(d, false); }
                        catch { }
                    }
                }
            }
        }

        // ================= 统计（清理目标与安全校验：未改动） =================
        private static List<Target> BuildTargets()
        {
            List<Target> list = new List<Target>();
            Target t;

            t = new Target(); t.Name = "用户临时文件"; t.Paths.Add(Path.GetTempPath()); list.Add(t);
            t = new Target(); t.Name = "系统临时文件"; t.NeedAdmin = true; t.Paths.Add(@"C:\Windows\Temp"); list.Add(t);
            t = new Target(); t.Name = "Windows 更新缓存"; t.NeedAdmin = true; t.Paths.Add(@"C:\Windows\SoftwareDistribution\Download"); list.Add(t);

            t = new Target(); t.Name = "DirectX 着色器缓存"; t.Paths.Add(Path.Combine(LocalAppData(), @"D3DSCache")); list.Add(t);
        // 显卡厂商缓存只在对应硬件/驱动存在、或缓存目录确实生成过时列出，
        // 避免给 AMD/Intel 等没有 NVIDIA 显卡的电脑显示无关项目。
        string nvDx = Path.Combine(LocalAppData(), @"NVIDIA\DXCache");
        string nvGl = Path.Combine(LocalAppData(), @"NVIDIA\GLCache");
        if (GpuVendorPresent("nvidia") || DirectoryExistsAny(nvDx, nvGl))
        {
            t = new Target(); t.Name = "NVIDIA 着色器缓存";
            t.Paths.Add(nvDx);
            t.Paths.Add(nvGl);
            list.Add(t);
        }

            t = new Target(); t.Name = "缩略图缓存"; t.ThumbOnly = true;
            t.Paths.Add(Path.Combine(LocalAppData(), @"Microsoft\Windows\Explorer"));
            list.Add(t);

            t = new Target(); t.Name = "系统日志"; t.NeedAdmin = true; t.Paths.Add(@"C:\Windows\Logs"); list.Add(t);
            t = new Target(); t.Name = "错误报告（WER）"; t.NeedAdmin = true;
            t.Paths.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\WER"));
            list.Add(t);
            t = new Target(); t.Name = "蓝屏转储"; t.NeedAdmin = true;
            t.Paths.Add(@"C:\Windows\Minidump");
            t.Paths.Add(@"C:\Windows\MEMORY.DMP");
            list.Add(t);

            AddBrowser(list, Path.Combine(LocalAppData(), @"Google\Chrome\User Data"), "Chrome");
            AddBrowser(list, Path.Combine(LocalAppData(), @"Microsoft\Edge\User Data"), "Edge");
            return list;
        }

        private static void AddBrowser(List<Target> list, string userData, string brand)
        {
            if (!Directory.Exists(userData)) return;
            string[] profiles;
            try { profiles = Directory.GetDirectories(userData); }
            catch { return; }
            foreach (string prof in profiles)
            {
                string name = Path.GetFileName(prof);
                if (name != "Default" && !name.StartsWith("Profile ")) continue;
                string cache = Path.Combine(prof, "Cache");
                string code = Path.Combine(prof, "Code Cache");
                if (!Directory.Exists(cache) && !Directory.Exists(code)) continue;
                Target t = new Target();
                t.Name = brand + " 缓存（" + name + "）";
                t.Paths.Add(cache);
                t.Paths.Add(code);
                list.Add(t);
            }
        }

        private static string LocalAppData()
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        private static bool DirectoryExistsAny(params string[] paths)
        {
            if (paths == null) return false;
            foreach (string p in paths)
            {
                try { if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) return true; }
                catch { }
            }
            return false;
        }

        // 从显卡设备类注册表读取 DriverDesc / ProviderName，判断是否装过某厂商驱动。
        private static bool GpuVendorPresent(string keyword)
        {
            if (string.IsNullOrEmpty(keyword)) return false;
            try
            {
                const string gpuClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
                using (Microsoft.Win32.RegistryKey root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(gpuClass))
                {
                    if (root == null) return false;
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        try
                        {
                            using (Microsoft.Win32.RegistryKey k = root.OpenSubKey(sub))
                            {
                                if (k == null) continue;
                                string desc = k.GetValue("DriverDesc") as string;
                                string provider = k.GetValue("ProviderName") as string;
                                if ((desc != null && desc.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                    (provider != null && provider.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0))
                                    return true;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return false;
        }

        private static long Measure(Target t)
        {
            long sum = 0;
            foreach (string p in t.Paths)
            {
                if (t.ThumbOnly)
                {
                    try
                    {
                        foreach (string f in Directory.GetFiles(p, "thumbcache_*"))
                        {
                            try { sum += new FileInfo(f).Length; }
                            catch { }
                        }
                    }
                    catch { }
                }
                else
                {
                    sum += PathSize(p);
                }
            }
            return sum;
        }

        private static long PathSize(string p)
        {
            try
            {
                if (File.Exists(p)) return new FileInfo(p).Length;
                if (Directory.Exists(p)) return DirSize(p);
            }
            catch { }
            return 0;
        }

        private static long DirSize(string dir)
        {
            long sum = 0;
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    try { sum += new FileInfo(f).Length; }
                    catch { }
                }
                foreach (string d in Directory.GetDirectories(dir))
                {
                    sum += DirSize(d);
                }
            }
            catch { }
            return sum;
        }

        // ================= 安全校验：白名单之外一律不删（未改动） =================
        private static bool IsSafePath(string p)
        {
            if (string.IsNullOrEmpty(p)) return false;
            string full;
            try { full = Path.GetFullPath(p).TrimEnd('\\'); }
            catch { return false; }
            if (full.Length <= 3) return false;                 // 盘符根目录
            if (full.StartsWith(@"\\")) return false;           // 网络路径

            string profile = Norm(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            string appLocal = Norm(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\Local"));

            // 1) 个人目录：桌面/文档/图片/音乐/视频/下载/OneDrive 及其内部全部拒绝
            string[] personalDirs = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive"),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            foreach (string s in personalDirs)
            {
                if (string.IsNullOrEmpty(s)) continue;
                string pf = Norm(s);
                if (pf.Length == 0) continue;
                if (full.Equals(pf, StringComparison.OrdinalIgnoreCase)) return false;
                if (full.StartsWith(pf + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    // 唯一例外：用户自己目录下的 AppData\Local（缓存都在这）
                    if (appLocal.Length > 0 && full.StartsWith(appLocal + "\\", StringComparison.OrdinalIgnoreCase) && !full.Equals(appLocal, StringComparison.OrdinalIgnoreCase))
                        continue;
                    return false;
                }
            }

            // 2) 用户目录内，只允许 AppData\Local 之下的缓存目录
            if (profile.Length > 0 && full.StartsWith(profile + "\\", StringComparison.OrdinalIgnoreCase))
            {
                if (appLocal.Length == 0) return false;
                if (!full.StartsWith(appLocal + "\\", StringComparison.OrdinalIgnoreCase)) return false;
            }

            // 3) ProgramData 只允许放行（WER 等），但根目录本身不行
            string common = Norm(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            if (common.Length > 0 && full.Equals(common, StringComparison.OrdinalIgnoreCase)) return false;

            // 4) 系统目录里的黑名单
            if (full.StartsWith(@"C:\Windows\System32", StringComparison.OrdinalIgnoreCase)) return false;
            if (full.StartsWith(@"C:\Windows\WinSxS", StringComparison.OrdinalIgnoreCase)) return false;
            if (full.StartsWith(@"C:\Windows\Installer", StringComparison.OrdinalIgnoreCase)) return false;
            if (full.Equals(@"C:\Windows", StringComparison.OrdinalIgnoreCase)) return false;

            // 5) 盘符根 / 用户主目录 / AppData 根目录本身绝不能作为清理目标
            if (full.EndsWith(":\\", StringComparison.Ordinal)) return false;
            if (appLocal.Length > 0 && full.Equals(appLocal, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private static string Norm(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            try { return Path.GetFullPath(p).TrimEnd('\\'); }
            catch { return ""; }
        }

        // ================= 回收站 =================
        [StructLayout(LayoutKind.Sequential)]
        private struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("Shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("Shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        private static bool QueryRecycleBin(out long bytes, out long items)
        {
            bytes = 0;
            items = 0;
            bool got = false;

            try
            {
                SHQUERYRBINFO all = new SHQUERYRBINFO();
                all.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
                if (SHQueryRecycleBin(null, ref all) == 0 && (all.i64Size > 0 || all.i64NumItems > 0))
                {
                    bytes = all.i64Size;
                    items = all.i64NumItems;
                    return true;
                }
            }
            catch { }

            try
            {
                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                    SHQUERYRBINFO info = new SHQUERYRBINFO();
                    info.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
                    if (SHQueryRecycleBin(drive.RootDirectory.FullName, ref info) == 0)
                    {
                        bytes += info.i64Size;
                        items += info.i64NumItems;
                        got = true;
                    }
                }
            }
            catch { }
            return got;
        }

        private static long RecycleBinSize()
        {
            long bytes, items;
            QueryRecycleBin(out bytes, out items);
            return bytes;
        }

        private void EmptyRecycleBin()
        {
            if (busy) return;
            if (recycleSize <= 0)
            {
                AppDialog.Info(this, "回收站是空的", "回收站里没有内容，不用清空。");
                return;
            }
            if (!AppDialog.Confirm(this, "清空回收站？",
                "回收站里有 " + Fmt(recycleSize) + " 的内容，清空后无法恢复。", "清空", "取消", true))
                return;

            long startBytes, startItems;
            if (!QueryRecycleBin(out startBytes, out startItems) || startBytes <= 0) startBytes = recycleSize;
            recycleStartBytes = Math.Max(1, startBytes);
            recycleStartItems = Math.Max(0, startItems);

            busy = true;
            determinateProgress = 0.02f;
            statusText = "正在清空回收站… 0%";
            AppendLog("开始清空回收站，初始约 " + Fmt(startBytes), 1);
            Redraw();

            if (recycleProgressTimer == null)
            {
                recycleProgressTimer = new System.Windows.Forms.Timer();
                recycleProgressTimer.Interval = 120;
                recycleProgressTimer.Tick += UpdateRecycleProgress;
            }
            recycleProgressTimer.Start();

            Exception error = null;
            int hr = -1;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { hr = SHEmptyRecycleBin(IntPtr.Zero, null, 0x7); }
                catch (Exception ex) { error = ex; }

                try
                {
                    BeginInvoke((MethodInvoker)delegate { FinishRecycleBin(hr, startBytes, error); });
                }
                catch { }
            });
        }

        private void UpdateRecycleProgress(object sender, EventArgs e)
        {
            if (!busy || !determinateProgress.HasValue) return;

            long bytes, items;
            if (!QueryRecycleBin(out bytes, out items)) return;

            double byteRatio = recycleStartBytes > 0 ? 1.0 - (double)bytes / recycleStartBytes : 0.0;
            double itemRatio = recycleStartItems > 0 ? 1.0 - (double)items / recycleStartItems : 0.0;
            double ratio = Math.Max(byteRatio, itemRatio);
            if (double.IsNaN(ratio) || double.IsInfinity(ratio)) ratio = 0.0;
            ratio = Math.Max(0.0, Math.Min(0.96, ratio));

            float next = Math.Max(determinateProgress.Value, (float)(0.03 + ratio * 0.93));
            if (next > 0.96f) next = 0.96f;
            determinateProgress = next;
            statusText = "正在清空回收站… " + (int)Math.Round(next * 100f) + "%";
            Redraw();
        }

        private void FinishRecycleBin(int hr, long startBytes, Exception error)
        {
            if (IsDisposed) return;
            if (recycleProgressTimer != null) recycleProgressTimer.Stop();

            long freed = startBytes > 0 ? startBytes : recycleSize;
            if (error == null && hr == 0)
            {
                determinateProgress = 1f;
                statusText = "回收站清空完成 · 100%";
                recycleSize = 0;
                AppendLog("已清空回收站，释放约 " + Fmt(freed), 4);
                Redraw();

                System.Windows.Forms.Timer doneTimer = new System.Windows.Forms.Timer();
                doneTimer.Interval = 500;
                doneTimer.Tick += delegate
                {
                    doneTimer.Stop();
                    doneTimer.Dispose();
                    busy = false;
                    determinateProgress = null;
                    if (AppSettings.AutoRescan) StartScan();
                    else
                    {
                        statusText = "回收站已清空";
                        Redraw();
                    }
                };
                doneTimer.Start();
                return;
            }

            busy = false;
            determinateProgress = null;
            statusText = "清空回收站未完成";
            AppendLog("清空回收站失败，请稍后重试或用系统回收站手动清空。", 4);
            Redraw();

            string msg = error != null ? error.Message : ("系统返回错误码 0x" + hr.ToString("X8"));
            AppDialog.Info(this, "清空失败", msg);
        }

        private void OpenRecycleBin()
        {
            try { Process.Start("explorer.exe", "shell:RecycleBinFolder"); }
            catch { }
        }

        // ================= 权限 =================
        private static bool IsAdmin()
        {
            try
            {
                System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent();
                System.Security.Principal.WindowsPrincipal p = new System.Security.Principal.WindowsPrincipal(id);
                return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        private void RestartAsAdmin()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Application.ExecutablePath;
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                Process.Start(psi);
                Application.Exit();
            }
            catch
            {
                AppDialog.Info(this, "没能以管理员身份重启", "已取消或无法提权。也可以右键程序 → 以管理员身份运行。");
            }
        }

        // ================= 杂项 =================
        private static long FreeSpace()
        {
            try
            {
                string root = Path.GetPathRoot(Environment.SystemDirectory);
                DriveInfo d = new DriveInfo(root);
                return d.AvailableFreeSpace;
            }
            catch { return 0; }
        }

        private static string Fmt(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L) return string.Format("{0:0.0} GB", bytes / 1024.0 / 1024.0 / 1024.0);
            if (bytes >= 1024L * 1024L) return string.Format("{0:0.0} MB", bytes / 1024.0 / 1024.0);
            if (bytes >= 1024L) return string.Format("{0:0} KB", bytes / 1024.0);
            return bytes + " B";
        }

        private void AppendLog(string text, int kind)
        {
            try
            {
                if (InvokeRequired)
                {
                    BeginInvoke((MethodInvoker)delegate { AppendLog(text, kind); });
                    return;
                }
                rep.Add(new RepLine(text, kind));
                repDirty = true;
                reportScroll = 1000000;
                Redraw();
            }
            catch { }
        }

        private void PostRow(Target t, string state, int kind)
        {
            try
            {
                if (InvokeRequired)
                {
                    BeginInvoke((MethodInvoker)delegate { PostRow(t, state, kind); });
                    return;
                }
                t.Note = state;
                t.NoteKind = kind;
                Redraw();
            }
            catch { }
        }

        // ================= 删除逻辑自检（/cleantest，未改动） =================
        public static void CleanTest()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCClean");
            StringBuilder sb = new StringBuilder();
            try
            {
                Directory.CreateDirectory(dir);
                string sandbox = Path.Combine(Path.GetTempPath(), "doubao_cleantest_sandbox");
                try { if (Directory.Exists(sandbox)) Directory.Delete(sandbox, true); }
                catch { }
                Directory.CreateDirectory(Path.Combine(sandbox, "sub1", "sub2"));
                File.WriteAllText(Path.Combine(sandbox, "a.txt"), new string('x', 5000));
                File.WriteAllText(Path.Combine(sandbox, "sub1", "b.bin"), new string('y', 20000));
                File.WriteAllText(Path.Combine(sandbox, "sub1", "sub2", "c.bin"), new string('z', 30000));

                long before = DirSize(sandbox);
                DeleteChildren(sandbox);
                long after = DirSize(sandbox);
                sb.AppendLine("沙箱路径: " + sandbox);
                sb.AppendLine("删除前: " + before + " 字节 / 删除后: " + after + " 字节");
                sb.AppendLine("目录本身是否仍在: " + Directory.Exists(sandbox));
                sb.AppendLine("结果: " + ((after == 0 && Directory.Exists(sandbox)) ? "通过（内容清空，目录保留）" : "失败"));
                try { Directory.Delete(sandbox, true); }
                catch { }

                sb.AppendLine("");
                sb.AppendLine("多级子目录删除: " + (after == 0 ? "通过" : "未通过"));
                sb.AppendLine("");
                sb.AppendLine("=== 安全校验抽查（true=允许清理, false=拒绝） ===");
                string[] tests = new string[]
                {
                    Path.GetTempPath(),
                    @"C:\Windows\Temp",
                    @"C:\Windows\SoftwareDistribution\Download",
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    @"C:\",
                    @"C:\Windows\System32",
                    @"C:\Windows\WinSxS",
                    @"C:\Users\sqm87\Doubao\chats\2026-12-19\new-chat-22\DeadHorde\Source"
                };
                foreach (string t in tests)
                {
                    sb.AppendLine(string.Format("{0,-6} {1}", IsSafePath(t) ? "允许" : "拒绝", t));
                }

                sb.AppendLine("");
                sb.AppendLine("=== 实际清理目标是否全部通过安全校验 ===");
                int bad = 0;
                foreach (Target tg in BuildTargets())
                {
                    foreach (string p in tg.Paths)
                    {
                        bool ok = IsSafePath(p);
                        if (!ok) bad++;
                        sb.AppendLine(string.Format("{0,-6} {1}", ok ? "通过" : "被拦截", p));
                    }
                }
                sb.AppendLine("被拦截数量: " + bad);
                File.WriteAllText(Path.Combine(dir, "cleantest.txt"), sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                try
                {
                    sb.AppendLine("异常: " + ex.ToString());
                    File.WriteAllText(Path.Combine(dir, "cleantest.txt"), sb.ToString(), Encoding.UTF8);
                }
                catch { }
            }
        }

        // ================= 自检（/selftest，不清理任何东西，未改动） =================
        public static void SelfTest()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCClean");
            try
            {
                Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("selftest " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("admin=" + IsAdmin());
                sb.AppendLine("free=" + Fmt(FreeSpace()));
                sb.AppendLine("recycle=" + Fmt(RecycleBinSize()));
                long total = 0;
                foreach (Target t in BuildTargets())
                {
                    long s = Measure(t);
                    total += s;
                    sb.AppendLine(string.Format("{0} | {1} | admin={2} | {3}", t.Name, Fmt(s), t.NeedAdmin, string.Join(" ; ", t.Paths.ToArray())));
                }
                sb.AppendLine("total=" + Fmt(total));
                File.WriteAllText(Path.Combine(dir, "selftest.txt"), sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(dir, "selftest_error.txt"), ex.ToString(), Encoding.UTF8); }
                catch { }
            }
        }
    }

// ---------- 设置存储（%LOCALAPPDATA%\PCClean\settings.json，不联网、无账号） ----------
    internal static class AppSettings
    {
        public static string ThemeMode = "auto";     // auto / light / dark
        public static string AccentName = "blue";    // blue / red / green / purple / orange / custom
        public static string CustomAccent = "#7C5CFF"; // 自定义强调色（#RRGGBB，AccentName=="custom" 时生效）
        public static bool AcrylicOn = false;        // 亚克力已下线，字段仅兼容旧配置
        public const int BlurPct = 100;             // 固定强磨砂，不再提供强度调节
        public static bool Animations = true;       // 最小化/最大化过渡动画（低性能机器可关）
        public static bool AutoRescan = true;
        public static bool SaveReport = true;
        public static string ReportDir = "";

        public static string DefaultDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCClean"); }
        }

        public static string FilePath
        {
            get { return Path.Combine(DefaultDir, "settings.json"); }
        }

        public static string EffectiveReportDir
        {
            get { string dd = string.IsNullOrEmpty(ReportDir) ? DefaultDir : ReportDir; if (!dd.EndsWith("\\")) dd += "\\"; return dd; }
        }

        public static bool IsDark
        {
            get
            {
                if (ThemeMode == "dark") return true;
                if (ThemeMode == "light") return false;
                try
                {
                    using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    {
                        object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                        if (v is int) return (int)v == 0;
                    }
                }
                catch { }
                return false;
            }
        }

        public static void Reset()
        {
            ThemeMode = "auto";
            AccentName = "blue";
            CustomAccent = "#7C5CFF";
            AcrylicOn = false;
            Animations = true;
            AutoRescan = true;
            SaveReport = true;
            ReportDir = DefaultDir;
        }

        public static void Load()
        {
            try
            {
                if (!System.IO.File.Exists(FilePath)) { ReportDir = DefaultDir; return; }
                string t = System.IO.File.ReadAllText(FilePath, Encoding.UTF8);
                ThemeMode = GetStr(t, "theme", "auto");
                AccentName = GetStr(t, "accent", "blue");
                CustomAccent = GetStr(t, "accentCustom", "#7C5CFF");
                AcrylicOn = false; // 忽略旧配置，统一纯色实底
                Animations = GetBool(t, "animations", true);
                AutoRescan = GetBool(t, "autoRescan", true);
                SaveReport = GetBool(t, "saveReport", true);
                ReportDir = GetStr(t, "reportDir", DefaultDir);
                if (string.IsNullOrEmpty(ReportDir)) ReportDir = DefaultDir;
                if (ThemeMode != "light" && ThemeMode != "dark") ThemeMode = "auto";
                if (Array.IndexOf(Palette.AccentNames, AccentName) < 0 && AccentName != "custom") AccentName = "blue";
                Color _cc = Palette.ParseHex(CustomAccent, Color.FromArgb(255, 124, 92, 255));
                CustomAccent = Palette.ToHex(_cc);
            }
            catch
            {
                Reset();
            }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(DefaultDir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine("  \"theme\": \"" + ThemeMode + "\",");
                sb.AppendLine("  \"accent\": \"" + AccentName + "\",");
                sb.AppendLine("  \"accentCustom\": \"" + CustomAccent + "\",");
                sb.AppendLine("  \"animations\": " + (Animations ? "true" : "false") + ",");
                sb.AppendLine("  \"autoRescan\": " + (AutoRescan ? "true" : "false") + ",");
                sb.AppendLine("  \"saveReport\": " + (SaveReport ? "true" : "false") + ",");
                sb.AppendLine("  \"reportDir\": \"" + EffectiveReportDir.Replace("\\", "\\\\") + "\"");
                sb.AppendLine("}");
                System.IO.File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        private static string GetStr(string text, string key, string def)
        {
            try
            {
                int i = text.IndexOf("\"" + key + "\"");
                if (i < 0) return def;
                int c = text.IndexOf(':', i);
                if (c < 0) return def;
                int q1 = text.IndexOf('"', c + 1);
                if (q1 < 0) return def;
                StringBuilder sb = new StringBuilder();
                for (int p = q1 + 1; p < text.Length; p++)
                {
                    if (text[p] == '\\' && p + 1 < text.Length) { sb.Append(text[p + 1]); p++; continue; }
                    if (text[p] == '"') break;
                    sb.Append(text[p]);
                }
                return sb.ToString();
            }
            catch { return def; }
        }

        private static bool GetBool(string text, string key, bool def)
        {
            try
            {
                int i = text.IndexOf("\"" + key + "\"");
                if (i < 0) return def;
                int c = text.IndexOf(':', i);
                if (c < 0) return def;
                string rest = text.Substring(c + 1).TrimStart();
                if (rest.StartsWith("true")) return true;
                if (rest.StartsWith("false")) return false;
                return def;
            }
            catch { return def; }
        }

        private static int GetInt(string text, string key, int def)
        {
            try
            {
                int i = text.IndexOf("\"" + key + "\"");
                if (i < 0) return def;
                int c = text.IndexOf(':', i);
                if (c < 0) return def;
                string rest = text.Substring(c + 1).TrimStart();
                int n = 0;
                bool any = false;
                foreach (char ch in rest)
                {
                    if (ch >= '0' && ch <= '9') { n = n * 10 + (ch - '0'); any = true; }
                    else break;
                }
                return any ? n : def;
            }
            catch { return def; }
        }
    }

    // ---------- 配色（浅色 / 深色 × 透明玻璃 / 纯色回退，随设置即时切换） ----------
    internal static class Palette
    {
        public static bool Dark;
        public static bool Glass;

        public static Color WindowBg;       // 纯色回退时窗口底色
        public static Color Backdrop;       // 玻璃态整窗底色（带 alpha，透出背景模糊）
        public static Color Scrim;          // 直接压在背景上的文字区（标题区/状态栏/报告小标题）的柔和垫底
        public static Color WindowEdge;     // 玻璃态外描边
        public static Color Text;
        public static Color SubText;
        public static Color Line;
        public static Color CardFill;
        public static Color CardLine;
        public static Color DialogFill;
        public static Color SettingsFill;   // 设置窗：比确认框更透，让亚克力模糊透出来
        public static Color Accent;
        public static Color AccentHover;
        public static Color AccentPress;
        public static Color AccentInk;       // 浅色底上作为文字/图标使用的强调色（保证可读对比度）
        public static Color AccentFill;      // 承载 OnAccent 的强调色填充（必要时略加深）
        public static Color OnAccent;       // 强调色按钮上的文字/图标色（亮底自动用深色）
        public static bool AccentUsesDarkText;
        public static Color Danger;
        public static Color DangerLine;
        public static Color DangerSoft;
        public static Color Soft;
        public static Color Sel;
        public static Color Track;
        public static Color HeaderText;
        public static Color Disabled;
        public static Color DisabledText;
        public static Color Success;

        // 固定小圆角（窗口 14：层叠窗按像素 Alpha 裁剪，必须够大才看得出来）
        public static int WRadius = 14;
        public static int CardRadius = 10;
        public static int BtnRadius = 8;

        public static readonly string[] AccentNames = new string[] { "blue", "red", "green", "purple", "orange" };
        public static readonly string[] AccentLabels = new string[] { "蓝", "红", "绿", "紫", "橙" };

        private static readonly Color[] LightAccent = new Color[]
        {
            Color.FromArgb(100, 172, 255),
            Color.FromArgb(222, 56, 56),
            Color.FromArgb(18, 146, 92),
            Color.FromArgb(126, 82, 230),
            Color.FromArgb(228, 116, 20)
        };

        private static readonly Color[] DarkAccent = new Color[]
        {
            Color.FromArgb(100, 172, 255),
            Color.FromArgb(242, 92, 90),
            Color.FromArgb(62, 192, 132),
            Color.FromArgb(152, 114, 248),
            Color.FromArgb(247, 148, 54)
        };

public static Color SwatchColor(string name)
        {
            if (name == "custom") return ParseHex(AppSettings.CustomAccent, LightAccent[0]);
            int i = Array.IndexOf(AccentNames, name);
            if (i < 0) i = 0;
            return LightAccent[i];
        }

        // ---- 颜色工具：十六进制 / HSL（供自定义调色盘使用） ----
        public static Color ParseHex(string hex, Color def)
        {
            try
            {
                if (string.IsNullOrEmpty(hex)) return def;
                string h = hex.Trim();
                if (h.StartsWith("#")) h = h.Substring(1);
                if (h.Length != 6) return def;
                int v = Convert.ToInt32(h, 16);
                return Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
            }
            catch { return def; }
        }

        public static string ToHex(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        public static void RgbToHsl(Color c, out float h, out float s, out float l)
        {
            float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f;
            float mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
            l = (mx + mn) / 2f;
            if (mx - mn < 0.00001f) { h = 0f; s = 0f; return; }
            float d = mx - mn;
            s = l > 0.5f ? d / (2f - mx - mn) : d / (mx + mn);
            if (mx == r) h = ((g - b) / d + (g < b ? 6f : 0f)) * 60f;
            else if (mx == g) h = ((b - r) / d + 2f) * 60f;
            else h = ((r - g) / d + 4f) * 60f;
            if (h < 0f) h += 360f;
            if (h >= 360f) h -= 360f;
        }

        public static Color HslToRgb(float h, float s, float l)
        {
            h = h % 360f; if (h < 0f) h += 360f;
            if (s < 0f) s = 0f; if (s > 1f) s = 1f;
            if (l < 0f) l = 0f; if (l > 1f) l = 1f;
            float c = (1f - Math.Abs(2f * l - 1f)) * s;
            float hp = h / 60f;
            float x = c * (1f - Math.Abs(hp % 2f - 1f));
            float r = 0f, g = 0f, b = 0f;
            if (hp < 1f) { r = c; g = x; }
            else if (hp < 2f) { r = x; g = c; }
            else if (hp < 3f) { g = c; b = x; }
            else if (hp < 4f) { g = x; b = c; }
            else if (hp < 5f) { r = x; b = c; }
            else { r = c; b = x; }
            float m = l - c / 2f;
            return Color.FromArgb(255,
                (int)Math.Round(Math.Max(0f, Math.Min(1f, r + m)) * 255f),
                (int)Math.Round(Math.Max(0f, Math.Min(1f, g + m)) * 255f),
                (int)Math.Round(Math.Max(0f, Math.Min(1f, b + m)) * 255f));
        }

        private static readonly Color DarkInk = Color.FromArgb(255, 14, 23, 38);

        // WCAG 相对亮度与对比度：按实际可见对比度选择前景，不再只看 RGB 简单平均值。
        public static double Luminance(Color c)
        {
            return 0.2126 * LinearChannel(c.R) + 0.7152 * LinearChannel(c.G) + 0.0722 * LinearChannel(c.B);
        }

        private static double LinearChannel(int v)
        {
            double x = v / 255.0;
            return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }

        public static double Contrast(Color a, Color b)
        {
            double la = Luminance(a), lb = Luminance(b);
            if (la < lb) { double t = la; la = lb; lb = t; }
            return (la + 0.05) / (lb + 0.05);
        }

        // 强调色块上的图标/字形：选择白或深墨中对比度更高的一方。
        public static Color OnColor(Color c)
        {
            if (Dark) return LegacyDarkOnColor(c);
            return Contrast(c, DarkInk) > Contrast(c, Color.White) ? DarkInk : Color.White;
        }

        // 深色模式沿用原有白字规则，避免改变用户已认可的深色外观。
        private static Color LegacyDarkOnColor(Color c)
        {
            double l = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
            return l >= 0.72 ? Color.FromArgb(255, 24, 28, 36) : Color.White;
        }

        // 浅色背景上的强调色文字：保留色相与饱和度，仅降低明度直至达到正文可读对比度。
        private static Color ReadableAccent(Color c, Color bg)
        {
            const double target = 4.8;
            if (Contrast(c, bg) >= target) return c;
            float h, s, l;
            RgbToHsl(c, out h, out s, out l);
            float lo = 0f, hi = l;
            for (int i = 0; i < 24; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (Contrast(HslToRgb(h, s, mid), bg) >= target) lo = mid;
                else hi = mid;
            }
            return HslToRgb(h, s, lo);
        }

        // 白字按钮的底色若偏浅，轻量压暗到白字至少 4.5:1；深色字按钮保留原强调色。
        private static Color ButtonFill(Color c, Color fore)
        {
            if (fore.R < 100 || Contrast(c, Color.White) >= 4.6) return c;
            float lo = 0f, hi = 1f;
            for (int i = 0; i < 24; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (Contrast(Ui.Shade(c, mid), Color.White) >= 4.6) lo = mid;
                else hi = mid;
            }
            return Ui.Shade(c, lo);
        }

        public static void Apply(bool dark, bool glass)
        {
            Dark = dark;
            Glass = glass;

            Color acc;
            if (AppSettings.AccentName == "custom")
            {
                acc = ParseHex(AppSettings.CustomAccent, LightAccent[0]);
            }
            else
            {
                int idx = Array.IndexOf(AccentNames, AppSettings.AccentName);
                if (idx < 0) idx = 0;
                acc = dark ? DarkAccent[idx] : LightAccent[idx];
            }
            // 保留用户选择的强调色本身（包括白色），只自动决定按钮上的文字/图标颜色。
            Accent = Color.FromArgb(255, acc.R, acc.G, acc.B);
            AccentInk = Accent;
            AccentFill = Accent;
            OnAccent = dark ? LegacyDarkOnColor(Accent) : OnColor(Accent);
            AccentUsesDarkText = OnAccent.R < 100;
            AccentHover = dark ? Ui.Mix(acc, Color.White, 0.14f) : Ui.Shade(acc, 0.91f);
            AccentPress = Ui.Shade(acc, 0.84f);

            // 固定强磨砂：底色只保留极淡一层勾出边界，磨砂感全部来自背景高斯模糊
            int tintA = dark ? 40 : 28;
            Scrim = glass ? (dark ? Color.FromArgb(96, 12, 15, 22) : Color.FromArgb(110, 252, 253, 255)) : Color.FromArgb(0, 0, 0, 0);

            if (dark)
            {
                Text = Color.FromArgb(255, 244, 247, 252);
                SubText = Color.FromArgb(255, 196, 204, 218);
                Success = Color.FromArgb(255, 96, 220, 144);
                Danger = Color.FromArgb(255, 255, 132, 128);
                if (glass)
                {
                    WindowBg = Color.FromArgb(255, 20, 24, 31);
                    Backdrop = Color.FromArgb(tintA, 10, 13, 20);
                    WindowEdge = Color.FromArgb(110, 255, 255, 255);
                    CardFill = Color.FromArgb(166, 24, 29, 38);
                    CardLine = Color.FromArgb(150, 86, 98, 116);
                    DialogFill = Color.FromArgb(Math.Min(255, 214 + tintA / 2), 16, 20, 29);
                    SettingsFill = Color.FromArgb(150, 16, 20, 29);
                    Soft = Color.FromArgb(130, 46, 54, 68);
                    Line = Color.FromArgb(140, 68, 78, 94);
                    Track = Color.FromArgb(120, 56, 64, 78);
                    Sel = Color.FromArgb(255, Ui.Mix(acc, Color.FromArgb(26, 31, 40), 0.78f));
                    HeaderText = Color.FromArgb(255, 178, 188, 204);
                    Disabled = Color.FromArgb(110, 42, 48, 58);
                    DisabledText = Color.FromArgb(255, 152, 160, 174);
                    DangerLine = Color.FromArgb(210, 120, 66, 66);
                    DangerSoft = Color.FromArgb(210, 62, 36, 38);
                }
                else
                {
                    WindowBg = Color.FromArgb(255, 20, 24, 31);
                    Backdrop = WindowBg;
                    WindowEdge = Color.FromArgb(0, 0, 0, 0);
                    CardFill = Color.FromArgb(255, 30, 35, 43);
                    CardLine = Color.FromArgb(255, 52, 60, 72);
                    DialogFill = Color.FromArgb(255, 28, 33, 41);
                    SettingsFill = Color.FromArgb(255, 28, 33, 41);
                    Soft = Color.FromArgb(255, 38, 44, 54);
                    Line = Color.FromArgb(255, 46, 53, 64);
                    Track = Color.FromArgb(255, 44, 51, 62);
                    Sel = Color.FromArgb(255, Ui.Mix(acc, Color.FromArgb(38, 44, 54), 0.78f));
                    HeaderText = Color.FromArgb(255, 172, 182, 198);
                    Disabled = Color.FromArgb(255, 38, 43, 51);
                    DisabledText = Color.FromArgb(255, 136, 144, 158);
                    DangerLine = Color.FromArgb(255, 96, 52, 54);
                    DangerSoft = Color.FromArgb(255, 61, 34, 36);
                }
            }
            else
            {
                Text = Color.FromArgb(255, 31, 41, 55);
                SubText = Color.FromArgb(255, 71, 85, 105);
                Success = Color.FromArgb(255, 12, 122, 64);
                Danger = Color.FromArgb(255, 198, 36, 36);
                if (glass)
                {
                    WindowBg = Color.FromArgb(255, 244, 246, 250);
                    Backdrop = Color.FromArgb(tintA, 246, 248, 252);
                    WindowEdge = Color.FromArgb(170, 255, 255, 255);
                    CardFill = Color.FromArgb(172, 255, 255, 255);
                    CardLine = Color.FromArgb(150, 212, 220, 232);
                    DialogFill = Color.FromArgb(Math.Min(255, 206 + tintA / 2), 250, 251, 254);
                    SettingsFill = Color.FromArgb(132, 250, 251, 254);
                    Soft = Color.FromArgb(150, 255, 255, 255);
                    Line = Color.FromArgb(150, 206, 214, 228);
                    Track = Color.FromArgb(120, 196, 204, 218);
                    Sel = Color.FromArgb(255, Ui.Mix(acc, Color.White, 0.86f));
                    HeaderText = Color.FromArgb(255, 71, 85, 105);
                    Disabled = Color.FromArgb(140, 250, 251, 253);
                    DisabledText = Color.FromArgb(255, 96, 110, 130);
                    DangerLine = Color.FromArgb(220, 236, 186, 186);
                    DangerSoft = Color.FromArgb(225, 253, 240, 240);
                }
                else
                {
                    WindowBg = Color.FromArgb(255, 244, 246, 250);
                    Backdrop = WindowBg;
                    WindowEdge = Color.FromArgb(0, 0, 0, 0);
                    CardFill = Color.FromArgb(255, 242, 245, 250);
                    CardLine = Color.FromArgb(255, 225, 230, 239);
                    DialogFill = Color.FromArgb(255, 247, 249, 252);
                    SettingsFill = Color.FromArgb(255, 247, 249, 252);
                    Soft = Color.FromArgb(255, 246, 248, 252);
                    Line = Color.FromArgb(255, 228, 232, 240);
                    Track = Color.FromArgb(255, 224, 229, 238);
                    Sel = Color.FromArgb(255, Ui.Mix(acc, Color.White, 0.86f));
                    HeaderText = Color.FromArgb(255, 71, 85, 105);
                    Disabled = Color.FromArgb(255, 241, 243, 248);
                    DisabledText = Color.FromArgb(255, 96, 110, 130);
                    DangerLine = Color.FromArgb(255, 240, 200, 200);
                    DangerSoft = Color.FromArgb(255, 253, 240, 240);
                }
                AccentInk = ReadableAccent(Accent, WindowBg);
                OnAccent = OnColor(Accent);
                AccentUsesDarkText = OnAccent.R < 100;
                AccentFill = ButtonFill(Accent, OnAccent);
                AccentHover = Ui.Shade(AccentFill, 0.91f);
                AccentPress = Ui.Shade(AccentFill, 0.84f);
            }
        }
    }

    // ---------- 系统级亚克力（DWM 合成材质，非贴图；配合层叠窗逐像素 Alpha 使用） ----------
    internal static class Acrylic
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct ACCENTPOLICY { public int state; public int flags; public int color; public int anim; }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINCOMPATTRDATA { public int attr; public IntPtr data; public int size; }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr h, ref WINCOMPATTRDATA d);

        private static bool SetAccent(IntPtr h, int state, int color)
        {
            try
            {
                ACCENTPOLICY ap = new ACCENTPOLICY();
                ap.state = state;
                ap.flags = 2;
                ap.color = color;
                ap.anim = 0;
                WINCOMPATTRDATA d = new WINCOMPATTRDATA();
                d.attr = 19;
                d.size = Marshal.SizeOf(typeof(ACCENTPOLICY));
                d.data = Marshal.AllocHGlobal(d.size);
                Marshal.StructureToPtr(ap, d.data, false);
                int hr = SetWindowCompositionAttribute(h, ref d);
                Marshal.FreeHGlobal(d.data);
                return hr != 0;
            }
            catch { return false; }
        }

        // 亚克力模糊由 DWM 在窗口背后合成；色调与不透明度来自层叠位图本身的 Alpha，
        // 因此不透明文字/控件不会被压淡。
        public static bool Enable(IntPtr h)
        {
            if (!IsHandleCreatedSafe(h)) return false;
            if (SetAccent(h, 4, 0x00F0F0F0)) return true;   // ACCENT_ENABLE_ACRYLICBLURBEHIND
            if (SetAccent(h, 3, 0x00000000)) return true;   // 老系统 Aero 模糊兜底
            return false;
        }

        public static void Disable(IntPtr h)
        {
            if (!IsHandleCreatedSafe(h)) return;
            SetAccent(h, 0, 0);                             // ACCENT_DISABLED
        }

        private static bool IsHandleCreatedSafe(IntPtr h) { return h != IntPtr.Zero; }
    }

    // ---------- 自绘背景：实时采样 + 按百分比可变半径模糊 + 圆角透明裁剪（第 7 轮） ----------
    internal static class BackdropFx
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        // DWM 窗口圆角偏好（Win11）：1=DONOTROUND, 2=ROUND, 3=ROUNDSMALL
        public static void SetCornerPreference(IntPtr hwnd, int pref)
        {
            try
            {
                int v = pref;
                DwmSetWindowAttribute(hwnd, 33, ref v, 4);
            }
            catch { }
        }

        // DWM 过渡动画开关（attr=3 DWMWA_TRANSITIONS_FORCEDISABLED，1=禁用）
        public static void SetTransitions(IntPtr hwnd, bool enabled)
        {
            if (!OsInfo.IsSupported) return;
            try
            {
                int v = enabled ? 0 : 1;
                DwmSetWindowAttribute(hwnd, 3, ref v, 4);
            }
            catch { }
        }

        // 持续设置/解除“截屏排除本窗”。拖动循环内只设置一次，避免每帧切换。
        public static bool SetExclude(IntPtr hwnd, bool exclude)
        {
            try { return SetWindowDisplayAffinity(hwnd, exclude ? 0x11u : 0u); }
            catch { return false; }
        }

        // 采样窗口背后真实屏幕内容（不含本窗口）：临时把本窗口排除出截屏，采完立即恢复；
        // keepExcluded=true 时不恢复（用于连续拖动采样，由调用方在结束时统一解除）。
        public static Bitmap Capture(IntPtr hwnd, Rectangle rect, bool keepExcluded = false)
        {
            int w = Math.Max(1, rect.Width), h = Math.Max(1, rect.Height);
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            bool locked = false;
            try
            {
                locked = SetWindowDisplayAffinity(hwnd, 0x11);   // WDA_EXCLUDEFROMCAPTURE
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(rect.X, rect.Y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                }
                return bmp;
            }
            catch
            {
                using (Graphics g = Graphics.FromImage(bmp))
                    g.Clear(Color.FromArgb(255, 232, 236, 242));
                return bmp;
            }
            finally
            {
                if (locked && !keepExcluded) SetWindowDisplayAffinity(hwnd, 0);
            }
        }

        // 把位图所有像素的 Alpha 补成 255（GDI 文本绘制可能把 Alpha 清零，导致这些像素在层叠窗上透明）
        public static void ForceOpaqueAlpha(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height;
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            try
            {
                int[] px = new int[w];
                long baseAddr = bd.Scan0.ToInt64();
                for (int y = 0; y < h; y++)
                {
                    IntPtr rowPtr = new IntPtr(baseAddr + (long)y * bd.Stride);
                    Marshal.Copy(rowPtr, px, 0, w);
                    for (int x = 0; x < w; x++) px[x] |= unchecked((int)0xFF000000);
                    Marshal.Copy(px, 0, rowPtr, w);
                }
            }
            finally { bmp.UnlockBits(bd); }
        }

        // 盒式模糊：横向 + 纵向滑动窗口，重复 3 遍近似高斯；半径越大背景越糊
        public static void BoxBlur(Bitmap bmp, int radius)
        {
            if (radius <= 0) return;
            int w = bmp.Width, h = bmp.Height;
            if (w < 2 || h < 2) return;
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            try
            {
                int n = w * h;
                int[] px = new int[n];
                int[] tmp = new int[n];
                long baseAddr = bd.Scan0.ToInt64();
                for (int y = 0; y < h; y++)
                    Marshal.Copy(new IntPtr(baseAddr + (long)y * bd.Stride), px, y * w, w);
                for (int pass = 0; pass < 3; pass++)
                {
                    BlurH(px, tmp, w, h, radius);
                    BlurV(tmp, px, w, h, radius);
                }
                for (int y = 0; y < h; y++)
                    Marshal.Copy(px, y * w, new IntPtr(baseAddr + (long)y * bd.Stride), w);
            }
            finally { bmp.UnlockBits(bd); }
        }

        private static void BlurH(int[] src, int[] dst, int w, int h, int r)
        {
            int win = 2 * r + 1;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                int sb = 0, sg = 0, sr = 0;
                for (int k = -r; k <= r; k++)
                {
                    int xx = k < 0 ? 0 : (k >= w ? w - 1 : k);
                    int v = src[row + xx];
                    sb += v & 255; sg += (v >> 8) & 255; sr += (v >> 16) & 255;
                }
                for (int x = 0; x < w; x++)
                {
                    dst[row + x] = unchecked((int)0xFF000000) | ((sr / win) << 16) | ((sg / win) << 8) | (sb / win);
                    int xo = x - r; if (xo < 0) xo = 0;
                    int xi = x + r + 1; if (xi >= w) xi = w - 1;
                    int vo = src[row + xo], vi = src[row + xi];
                    sb += (vi & 255) - (vo & 255);
                    sg += ((vi >> 8) & 255) - ((vo >> 8) & 255);
                    sr += ((vi >> 16) & 255) - ((vo >> 16) & 255);
                }
            }
        }

        private static void BlurV(int[] src, int[] dst, int w, int h, int r)
        {
            int win = 2 * r + 1;
            for (int x = 0; x < w; x++)
            {
                int sb = 0, sg = 0, sr = 0;
                for (int k = -r; k <= r; k++)
                {
                    int yy = k < 0 ? 0 : (k >= h ? h - 1 : k);
                    int v = src[yy * w + x];
                    sb += v & 255; sg += (v >> 8) & 255; sr += (v >> 16) & 255;
                }
                for (int y = 0; y < h; y++)
                {
                    dst[y * w + x] = unchecked((int)0xFF000000) | ((sr / win) << 16) | ((sg / win) << 8) | (sb / win);
                    int yo = y - r; if (yo < 0) yo = 0;
                    int yi = y + r + 1; if (yi >= h) yi = h - 1;
                    int vo = src[yo * w + x], vi = src[yi * w + x];
                    sb += (vi & 255) - (vo & 255);
                    sg += ((vi >> 8) & 255) - ((vo >> 8) & 255);
                    sr += ((vi >> 16) & 255) - ((vo >> 16) & 255);
                }
            }
        }

        // 圆角透明裁剪：四角按圆心距离算覆盖率（抗锯齿），四个通道同乘覆盖率（预乘 Alpha 正确）
        public static void MaskRoundedCorners(Bitmap bmp, float radius)
        {
            int w = bmp.Width, h = bmp.Height;
            int rad = (int)Math.Ceiling(radius);
            int maxRad = Math.Min(w, h) / 2;
            if (rad < 1 || maxRad < 1) return;
            if (rad > maxRad) rad = maxRad;
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            try
            {
                long baseAddr = bd.Scan0.ToInt64();
                for (int cy = 0; cy < 2; cy++)
                {
                    for (int cx = 0; cx < 2; cx++)
                    {
                        float ccx = cx == 0 ? radius : w - radius;
                        float ccy = cy == 0 ? radius : h - radius;
                        int y0 = cy == 0 ? 0 : h - rad, y1 = cy == 0 ? rad : h;
                        int x0 = cx == 0 ? 0 : w - rad, x1 = cx == 0 ? rad : w;
                        int[] row = new int[w];
                        for (int y = y0; y < y1; y++)
                        {
                            IntPtr rowPtr = new IntPtr(baseAddr + (long)y * bd.Stride);
                            Marshal.Copy(rowPtr, row, 0, w);
                            float dy = y + 0.5f - ccy;
                            for (int x = x0; x < x1; x++)
                            {
                                float dx = x + 0.5f - ccx;
                                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                                float cov = radius - d + 0.5f;
                                if (cov >= 1f) continue;
                                if (cov < 0f) cov = 0f;
                                int v = row[x];
                                int a = (int)(((v >> 24) & 255) * cov);
                                int bl = (int)((v & 255) * cov);
                                int gr = (int)(((v >> 8) & 255) * cov);
                                int rd = (int)(((v >> 16) & 255) * cov);
                                row[x] = (a << 24) | (rd << 16) | (gr << 8) | bl;
                            }
                            Marshal.Copy(row, 0, rowPtr, w);
                        }
                    }
                }
            }
            finally { bmp.UnlockBits(bd); }
        }
    }

// ---------- 设置窗口（自绘层叠窗：左侧分类导航 + 右侧内容页） ----------
    internal sealed class SettingsDialog : CanvasForm
    {
        private readonly MainForm owner;
        private int page;                  // 0 主题 / 1 清理 / 2 系统
        private const int WindowW = 600, WindowH = 410;
        private const float ContentX = 176f;

        protected override int WinRadius { get { return 14; } }

        public SettingsDialog(MainForm owner, int page)
        {
            this.owner = owner;
            this.page = page;
            Text = "设置";
            ShowInTaskbar = false;
            Size = new Size(WindowW, WindowH);
            StartPosition = FormStartPosition.Manual;
            Rectangle ob = owner.Bounds;
            int x = ob.Left + (ob.Width - WindowW) / 2;
            int y = ob.Top + (ob.Height - WindowH) / 2;
            if (y < 0) y = 0;
            Location = new Point(x, y);
        }

        private float Right { get { return WindowW - 24f; } }

        // ---- 控件绘制 ----
        private void Seg(Graphics g, string prefix, float x, float y, float bw, float bh, string[] opts, int sel)
        {
            for (int i = 0; i < opts.Length; i++)
            {
                string key = prefix + ":" + i;
                bool on = i == sel;
                bool hv = IsHover(key);
                RectangleF r = new RectangleF(x + i * (bw + 6f), y, bw, bh);
                Color fill = on ? (hv ? Palette.AccentHover : Palette.AccentFill) : (hv ? Palette.Sel : Palette.Soft);
                Color border = on ? Palette.AccentFill : Palette.Line;
                Color fore = on ? Palette.OnAccent : (hv ? Palette.Text : Palette.SubText);
                Ui.FillBorder(g, r, Palette.BtnRadius, fill, border, 1f);
                Ui.Text(g, opts[i], Ui.F(9.5f, on && !Palette.AccentUsesDarkText), r, fore, StringAlignment.Center, false, StringAlignment.Center);
                AddHot(key, r);
            }
        }

        private void RowLabel(Graphics g, string text, float y, float h)
        {
            Ui.Text(g, text, Ui.F(9.8f), new RectangleF(ContentX, y, 240, h), Palette.Text, StringAlignment.Near, true, StringAlignment.Center);
        }

        private void FootBtn(Graphics g, string key, RectangleF r, string text, bool primary)
        {
            bool hv = IsHover(key);
            Color fill, border, fore;
            if (primary)
            {
                fill = hv ? Color.FromArgb(255, Palette.AccentHover) : Color.FromArgb(236, Palette.AccentFill);
                border = fill; fore = Palette.OnAccent;
            }
            else
            {
                fill = hv ? Palette.Sel : Palette.Soft;
                border = Palette.Line; fore = Palette.Text;
            }
            Ui.FillBorder(g, r, Palette.BtnRadius, fill, border, 1f);
            Ui.Text(g, text, Ui.F(9.5f, primary && !Palette.AccentUsesDarkText), r, fore, StringAlignment.Center, false, StringAlignment.Center);
            AddHot(key, r);
        }

        protected override void Paint(Graphics g, int W, int H)
        {
            float R = WinRadius;
            Ui.Fill(g, new RectangleF(0, 0, W, H), R, Palette.SettingsFill);

            // 标题
            Ui.Text(g, "设置", Ui.F(14f, true), new RectangleF(24, 14, 200, 32), Palette.Text, StringAlignment.Near, false, StringAlignment.Center);

            // 左侧导航
            string[] navText = new string[] { "主题", "清理", "系统" };
            string[] navGlyph = new string[] { "\uE790", "\uE74D", "\uE713" };
            float ny = 64f;
            for (int i = 0; i < 3; i++)
            {
                string key = "nav:" + i;
                bool on = i == page;
                bool hv = IsHover(key);
                RectangleF r = new RectangleF(16, ny + i * 46f, 136, 40);
                if (on) Ui.Fill(g, r, Palette.BtnRadius, Palette.Sel);
                else if (hv) Ui.Fill(g, r, Palette.BtnRadius, Palette.Soft);
                Color fore = on ? Palette.AccentInk : (hv ? Palette.Text : Palette.SubText);
                if (on) Ui.Fill(g, new RectangleF(r.X, r.Y + 10, 3, 20), 1.5f, Palette.Accent);
                Ui.GlyphAt(g, navGlyph[i], Ui.Glyph(10.5f), new RectangleF(r.X + 10, r.Y, 24, r.Height), fore);
                Ui.Text(g, navText[i], Ui.F(9.8f, on), new RectangleF(r.X + 38, r.Y, 80, r.Height), fore, StringAlignment.Near, false, StringAlignment.Center);
                AddHot(key, r);
            }

            // 右侧内容页
            if (page == 0) PaintTheme(g);
            else if (page == 1) PaintClean(g);
            else PaintSystem(g);

            // 底部
            using (Pen sp = new Pen(Palette.Line, 1f)) g.DrawLine(sp, 24, H - 86, W - 24, H - 86);
            Ui.Text(g, "设置保存在 %LOCALAPPDATA%\\PCClean\\settings.json", Ui.F(8.3f), new RectangleF(24, H - 82, 380, 18), Palette.SubText, StringAlignment.Near, true);
            FootBtn(g, "reset", new RectangleF(24, H - 56, 110, 38), "恢复默认", false);
            FootBtn(g, "close", new RectangleF(W - 24 - 110, H - 56, 110, 38), "关闭", true);
        }

        // 页 0：主题（仅外观：深浅主题 / 强调色 / 亚克力开关 / 模糊强度滑块）
        private void PaintTheme(Graphics g)
        {
            float y = 78f;
            float rh = 50f;

            RowLabel(g, "外观主题", y, 32);
            Seg(g, "theme", Right - 246f, y, 78f, 32f, new string[] { "跟随系统", "浅色", "深色" },
                AppSettings.ThemeMode == "light" ? 1 : (AppSettings.ThemeMode == "dark" ? 2 : 0));

            // 强调色色块：5 个首选色 + 第 6 个自定义调色盘入口
            y += rh;
            RowLabel(g, "主题强调色", y, 32);
            float sw = 30f, sgap = 8f;
            int nSw = Palette.AccentNames.Length + 1;     // 多 1 个自定义
            float sx = Right - (nSw * sw + (nSw - 1) * sgap);
            for (int i = 0; i < nSw; i++)
            {
                string name = i < Palette.AccentNames.Length ? Palette.AccentNames[i] : "custom";
                bool on = AppSettings.AccentName == name;
                string key = "acc:" + name;
                RectangleF r = new RectangleF(sx + i * (sw + sgap), y + 1f, sw, sw);
                Color sc = Palette.SwatchColor(name);
                using (SolidBrush b = new SolidBrush(sc)) g.FillEllipse(b, r);
                if (name == "custom")
                {
                    // 画笔图标随自定义底色自动切换深浅，白色色块上不再消失
                    Ui.GlyphAt(g, "\uE70F", Ui.Glyph(9.5f), r, Palette.OnColor(sc));
                }
                else if (on)
                {
                    Ui.GlyphAt(g, "\uE73E", Ui.Glyph(9.5f), r, Palette.OnColor(sc));
                }
                if (on)
                {
                    using (Pen pen = new Pen(Color.FromArgb(255, Palette.Text), 1.8f))
                        g.DrawEllipse(pen, RectangleF.Inflate(r, 3f, 3f));
                }
                else if (IsHover(key))
                {
                    using (Pen pen = new Pen(Color.FromArgb(190, Palette.SubText), 1.4f))
                        g.DrawEllipse(pen, RectangleF.Inflate(r, 3f, 3f));
                }
                AddHot(key, RectangleF.Inflate(r, 3f, 3f));
            }

            // 窗口动画开关（低性能机器可关闭最小化/最大化过渡）
            y += rh;
            RowLabel(g, "窗口动画", y, 32);
            Seg(g, "anim", Right - 162f, y, 78f, 32f, new string[] { "开", "关" }, AppSettings.Animations ? 0 : 1);

            y += rh + 8f;
            Ui.Text(g, "点最右侧带画笔的色块可自定义任意颜色（色相 / 饱和度 / 亮度）。", Ui.F(8.6f), new RectangleF(ContentX, y, Right - ContentX, 20), Palette.SubText, StringAlignment.Near, true, StringAlignment.Center);
        }

        // 页 1：清理（自动重扫 / 保存报告 / 报告目录）
        private void PaintClean(Graphics g)
        {
            float y = 78f;
            float rh = 50f;

            RowLabel(g, "清理后自动重新扫描", y, 32);
            Seg(g, "rescan", Right - 162f, y, 78f, 32f, new string[] { "开", "关" }, AppSettings.AutoRescan ? 0 : 1);

            y += rh;
            RowLabel(g, "保存清理报告 txt", y, 32);
            Seg(g, "save", Right - 162f, y, 78f, 32f, new string[] { "开", "关" }, AppSettings.SaveReport ? 0 : 1);

            y += rh + 6f;
            Ui.Text(g, "报告保存目录", Ui.F(9.8f), new RectangleF(ContentX, y, 240, 24), Palette.Text, StringAlignment.Near, true, StringAlignment.Center);
            RectangleF rOpen = new RectangleF(Right - 118f, y - 4f, 118f, 32f);
            bool hv = IsHover("opendir");
            Ui.FillBorder(g, rOpen, Palette.BtnRadius, hv ? Palette.Sel : Palette.Soft, Palette.Line, 1f);
            Ui.Text(g, "打开文件夹", Ui.F(9.2f), rOpen, Palette.Text, StringAlignment.Center, false, StringAlignment.Center);
            AddHot("opendir", rOpen);
            Ui.Text(g, AppSettings.EffectiveReportDir, Ui.F(8.6f), new RectangleF(ContentX, y + 26f, Right - ContentX, 20), Palette.SubText, StringAlignment.Near, true, StringAlignment.Center);

            y += 70f;
            Ui.Text(g, "· 回收站不会被自动清理，仍需手动确认。", Ui.F(8.6f), new RectangleF(ContentX, y, Right - ContentX, 20), Palette.SubText, StringAlignment.Near, true, StringAlignment.Center);
        }

        // 页 2：系统（版本 / 主题强调色 / 设置文件位置）
        private void PaintSystem(Graphics g)
        {
            float y = 78f;
            string accentState = AppSettings.AccentName == "custom"
                ? ("自定义 " + AppSettings.CustomAccent.ToUpperInvariant()) : AppSettings.AccentName;
            string[][] rows = new string[][]
            {
                new string[] { "程序版本", BuildInfo.Display },
                new string[] { "系统兼容", OsInfo.Display },
                new string[] { "主题强调色", accentState },
                new string[] { "设置文件", AppSettings.FilePath }
            };
            foreach (string[] row in rows)
            {
                Ui.Text(g, row[0], Ui.F(9.2f), new RectangleF(ContentX, y, 200, 22), Palette.SubText, StringAlignment.Near, false, StringAlignment.Center);
                Ui.Text(g, row[1], Ui.F(9.6f), new RectangleF(ContentX, y + 22f, Right - ContentX, 22), Palette.Text, StringAlignment.Near, true, StringAlignment.Center);
                y += 58f;
            }
        }

        // ---- 交互 ----
        protected override bool IsDragHot(string key) { return false; }

        protected override void OnHotClick(string key)
        {
            if (key == "close") { Close(); return; }
            if (key == "reset")
            {
                AppSettings.Reset();
                AppSettings.Save();
                Changed(false);
                return;
            }
            if (key.StartsWith("nav:"))
            {
                page = int.Parse(key.Substring(4));
                Redraw();
                return;
            }
            if (key.StartsWith("theme:"))
            {
                int i = int.Parse(key.Substring(6));
                AppSettings.ThemeMode = i == 1 ? "light" : (i == 2 ? "dark" : "auto");
                Changed(true);
                return;
            }
            if (key.StartsWith("acc:"))
            {
                string name = key.Substring(4);
                if (name == "custom")
                {
                    OpenColorPicker();
                    return;
                }
                AppSettings.AccentName = name;
                Changed(true);
                return;
            }
            if (key.StartsWith("anim:"))
            {
                AppSettings.Animations = key.EndsWith(":0");
                Changed(true);
                return;
            }
            if (key.StartsWith("rescan:"))
            {
                AppSettings.AutoRescan = key.EndsWith(":0");
                Changed(true);
                return;
            }
            if (key.StartsWith("save:"))
            {
                AppSettings.SaveReport = key.EndsWith(":0");
                Changed(true);
                return;
            }
            if (key == "opendir")
            {
                try
                {
                    Directory.CreateDirectory(AppSettings.EffectiveReportDir);
                    Process.Start("explorer.exe", AppSettings.EffectiveReportDir);
                }
                catch { }
                return;
            }
        }

        protected override void OnEsc() { Close(); }

        private bool pickerAccepted = false;   // 调色盘点了“确定”
        public string DumpPath = null;         // 验收探针用：保存快照后自动关闭

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (string.IsNullOrEmpty(DumpPath)) return;
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 1000;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                SaveSnapshot(DumpPath);
                if (!string.IsNullOrEmpty(ColorPickerDialog.NextDumpPath)) OpenColorPicker();
                Close();
            };
            t.Start();
        }

        public void AcceptCustom() { pickerAccepted = true; }

        // 打开完整调色盘：拖色相/饱和度/亮度实时预览并联动主窗与设置窗；取消则恢复进入前的颜色
        public ColorPickerDialog OpenColorPicker()
        {
            string oldName = AppSettings.AccentName, oldHex = AppSettings.CustomAccent;
            string startHex = oldName == "custom" ? oldHex : Palette.ToHex(Palette.SwatchColor(oldName));
            pickerAccepted = false;
            ColorPickerDialog picker = new ColorPickerDialog(this, this, startHex);
            picker.ShowDialog(this);
            if (pickerAccepted)
            {
                pickerAccepted = false;
                Changed(true);
            }
            else
            {
                AppSettings.AccentName = oldName;
                AppSettings.CustomAccent = oldHex;
                Changed(false);
            }
            return picker;
        }

        // 供调色盘实时预览调用：主窗 + 设置窗同步换色并重绘（不落盘）
        public void PreviewAccent()
        {
            owner.ApplySettings();
            SyncAcrylic();
            ApplyAnimationPreference();
            UpdateShape();
            Redraw();
        }

        private void Changed(bool save) { Changed(save, true); }

        private void Changed(bool save, bool updateOwner)
        {
            if (save) AppSettings.Save();
            AppSettings.AcrylicOn = false;
            glass = false;
            if (IsHandleCreated) Acrylic.Disable(Handle);
            Palette.Apply(AppSettings.IsDark, false);
            if (updateOwner) owner.ApplySettings();
            if (IsHandleCreated)
            {
                UpdateShape();
                Redraw();
            }
        }
    }

    // ---------- 自定义强调色调色盘：色相 / 饱和度 / 亮度（灰度） HSL 三维自由调色 ----------
    internal sealed class ColorPickerDialog : CanvasForm
    {
        private const int PW = 440, PH = 392;
        private readonly SettingsDialog settings;
        private float hh, ss, ll;              // 0-360, 0-1, 0-1
        private const float TrackX = 108f, TrackW = 250f, TrackH = 10f;
        public static string NextDumpPath = null;   // 验收探针：快照路径
        private string dumpPath = null;

        protected override int WinRadius { get { return 14; } }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (string.IsNullOrEmpty(dumpPath)) return;
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 1100;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                SaveSnapshot(dumpPath);
                Close();
            };
            t.Start();
        }

        public ColorPickerDialog(SettingsDialog settings, CanvasForm parent, string startHex)
        {
            this.settings = settings;
            dumpPath = NextDumpPath;
            NextDumpPath = null;
            Text = "自定义强调色";
            ShowInTaskbar = false;
            Size = new Size(PW, PH);
            Form of = parent as Form;
            Rectangle r = of != null ? of.Bounds : Screen.PrimaryScreen.Bounds;
            int fx = r.Left + (r.Width - PW) / 2;
            int fy = r.Top + (r.Height - PH) / 2;
            if (fx < 0) fx = 0;
            if (fy < 0) fy = 0;
            Location = new Point(fx, fy);
            Color c = Palette.ParseHex(startHex, Color.FromArgb(255, 124, 92, 255));
            Palette.RgbToHsl(c, out hh, out ss, out ll);
        }

        private Color Current()
        {
            return Palette.HslToRgb(hh, ss, ll);
        }

        private static float RowY(int i) { return 132f + i * 54f; }

        private void PaintTrack(Graphics g, float y, Color[] colors)
        {
            RectangleF tr = new RectangleF(TrackX, y - TrackH / 2f, TrackW, TrackH);
            RectangleF br = new RectangleF(TrackX, y - 10f, TrackW, 20f);   // 渐变刷范围（上下留余量）
            ColorBlend cb = new ColorBlend();
            int n = colors.Length;
            cb.Colors = colors;
            float[] pos = new float[n];
            for (int i = 0; i < n; i++) pos[i] = n == 1 ? 0f : (float)i / (n - 1);
            cb.Positions = pos;
            using (GraphicsPath p = Ui.Round(tr, TrackH / 2f))
            using (LinearGradientBrush lb = new LinearGradientBrush(br, colors[0], colors[n - 1], LinearGradientMode.Horizontal))
            {
                lb.InterpolationColors = cb;
                g.FillPath(lb, p);
            }
        }

        private void PaintSlider(Graphics g, string key, int i, string label, string valueText, float ratio, Color[] colors)
        {
            float y = RowY(i);
            Ui.Text(g, label, Ui.F(9.8f), new RectangleF(24, y - 16, 80, 32), Palette.Text, StringAlignment.Near, false, StringAlignment.Center);
            PaintTrack(g, y, colors);
            // 已选段淡描边，未选部分保持渐变原色
            float rx = TrackX + TrackW * Math.Max(0f, Math.Min(1f, ratio));
            RectangleF knob = new RectangleF(rx - 8f, y - 8f, 16f, 16f);
            using (SolidBrush kb = new SolidBrush(Color.FromArgb(255, 255, 255, 255))) g.FillEllipse(kb, knob);
            using (Pen kp = new Pen(Palette.Accent, 2f)) g.DrawEllipse(kp, knob);
            Ui.Text(g, valueText, Ui.F(9.5f, true), new RectangleF(TrackX + TrackW + 12f, y - 16, 50, 32), Palette.Text, StringAlignment.Near, false, StringAlignment.Center);
            AddHot(key, new RectangleF(TrackX - 10f, y - 16f, TrackW + 20f, 32f));
        }

        protected override void Paint(Graphics g, int W, int H)
        {
            float R = WinRadius;
            Ui.Fill(g, new RectangleF(0, 0, W, H), R, Palette.DialogFill);

            // 标题（强调色联动）
            Ui.Text(g, "自定义强调色", Ui.F(12.5f, true), new RectangleF(24, 16, 260, 30), Palette.AccentInk, StringAlignment.Near, false, StringAlignment.Center);

            Color cur = Current();
            // 预览色块 + 当前色值
            RectangleF sw = new RectangleF(24, 60, 84, 46);
            Ui.Fill(g, sw, 8f, cur);
            Ui.Stroke(g, sw, 8f, Palette.Line, 1f);
            Ui.Text(g, Palette.ToHex(cur), Ui.F(13f, true), new RectangleF(122, 58, 180, 26), Palette.Text, StringAlignment.Near, false, StringAlignment.Center);
            Ui.Text(g, "RGB " + cur.R + ", " + cur.G + ", " + cur.B, Ui.F(8.8f), new RectangleF(122, 84, 240, 20), Palette.SubText, StringAlignment.Near, false, StringAlignment.Center);

            // 色相 0-360°
            Color[] hueCols = new Color[]
            {
                Color.FromArgb(255, 255, 0, 0), Color.FromArgb(255, 255, 255, 0), Color.FromArgb(255, 0, 255, 0),
                Color.FromArgb(255, 0, 255, 255), Color.FromArgb(255, 0, 0, 255), Color.FromArgb(255, 255, 0, 255),
                Color.FromArgb(255, 255, 0, 0)
            };
            PaintSlider(g, "hue", 0, "色相", ((int)Math.Round(hh)) + "°", hh / 360f, hueCols);

            // 饱和度 0-100%
            Color[] satCols = new Color[] { Palette.HslToRgb(hh, 0f, ll), Palette.HslToRgb(hh, 1f, ll) };
            PaintSlider(g, "sat", 1, "饱和度", ((int)Math.Round(ss * 100f)) + "%", ss, satCols);

            // 亮度 / 灰度 0-100%
            Color[] lumCols = new Color[] { Color.FromArgb(255, 0, 0, 0), Palette.HslToRgb(hh, ss, 0.5f), Color.FromArgb(255, 255, 255, 255) };
            PaintSlider(g, "lum", 2, "亮度 / 灰度", ((int)Math.Round(ll * 100f)) + "%", ll, lumCols);

            Ui.Text(g, "拖动滑块实时预览：标题、激活按钮、导航、滑块等强调色同步变化。", Ui.F(8.5f), new RectangleF(24, 290, W - 48, 20), Palette.SubText, StringAlignment.Near, true, StringAlignment.Center);

            // 底部按钮
            float bh = 36f, bw = 96f, by = H - 22f - 36f;
            RectangleF rOk = new RectangleF(W - 24f - bw, by, bw, bh);
            bool okHover = IsHover("ok");
            Color okFill = okHover ? Color.FromArgb(255, Palette.AccentHover) : Color.FromArgb(236, Palette.AccentFill);
            Ui.FillBorder(g, rOk, Palette.BtnRadius, okFill, okFill, 1f);
            Ui.Text(g, "确定", Ui.F(9.5f, !Palette.AccentUsesDarkText), rOk, Palette.OnAccent, StringAlignment.Center, false, StringAlignment.Center);
            AddHot("ok", rOk);

            RectangleF rCancel = new RectangleF(rOk.X - 8f - bw, by, bw, bh);
            bool ch = IsHover("cancel");
            Ui.FillBorder(g, rCancel, Palette.BtnRadius, ch ? Palette.Sel : Palette.Soft, Palette.Line, 1f);
            Ui.Text(g, "取消", Ui.F(9.5f), rCancel, Palette.Text, StringAlignment.Center, false, StringAlignment.Center);
            AddHot("cancel", rCancel);
        }

        protected override bool IsDragHot(string key) { return key == "hue" || key == "sat" || key == "lum"; }

        protected override void OnHotDrag(string key, float ratio)
        {
            if (ratio < 0f) ratio = 0f;
            if (ratio > 1f) ratio = 1f;
            if (key == "hue") hh = ratio * 360f;
            else if (key == "sat") ss = ratio;
            else if (key == "lum") ll = ratio;
            else return;
            AppSettings.AccentName = "custom";
            AppSettings.CustomAccent = Palette.ToHex(Current());
            settings.PreviewAccent();
            Redraw();
        }

        protected override void OnHotClick(string key)
        {
            if (key == "ok")
            {
                settings.AcceptCustom();
                Close();
            }
            else if (key == "cancel")
            {
                Close();
            }
        }

        protected override void OnEsc() { Close(); }
    }

    // ---------- 自绘模态弹窗（替代 MessageBox，与主窗同一套圆角/亚克力风格） ----------
    internal sealed class AppDialog : CanvasForm
    {
        private string dlTitle = "", dlBody = "", okText = "知道了", cancelText = null;
        private bool danger;
        private int dlgW = 404, dlgH = 162;
        public static string NextDumpPath = null;   // 验收探针：快照路径
        private string dumpPath = null;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (string.IsNullOrEmpty(dumpPath)) return;
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 1100;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                SaveSnapshot(dumpPath);
                Close();
            };
            t.Start();
        }

        protected override int WinRadius { get { return 14; } }

        public static bool Confirm(IWin32Window owner, string title, string body, string okText, string cancelText, bool danger)
        {
            using (AppDialog d = Build(owner, title, body, okText, cancelText, danger))
                return d.ShowDialog(owner) == DialogResult.OK;
        }

        public static void Info(IWin32Window owner, string title, string body)
        {
            using (AppDialog d = Build(owner, title, body, "知道了", null, false))
                d.ShowDialog(owner);
        }

        private static AppDialog Build(IWin32Window owner, string title, string body, string okText, string cancelText, bool danger)
        {
            AppDialog d = new AppDialog();
            d.dumpPath = NextDumpPath;
            NextDumpPath = null;
            d.dlTitle = title;
            d.dlBody = body;
            d.okText = okText;
            d.cancelText = cancelText;
            d.danger = danger;
            int pad = 22, innerW = 360, btnH = 36;
            Size measured = TextRenderer.MeasureText(body, new Font(Ui.Family, 9.5f), new Size(innerW, 0), TextFormatFlags.WordBreak);
            int bodyH = Math.Max(26, measured.Height + 2);
            d.dlgW = innerW + pad * 2;
            d.dlgH = pad + 30 + 8 + bodyH + 18 + btnH + pad;
            d.Size = new Size(d.dlgW, d.dlgH);
            d.ShowInTaskbar = false;
            d.Text = title;
            d.StartPosition = FormStartPosition.Manual;
            Form of = owner as Form;
            Rectangle r = of != null ? of.Bounds : Screen.PrimaryScreen.Bounds;
            d.Location = new Point(r.Left + (r.Width - d.dlgW) / 2, r.Top + (r.Height - d.dlgH) / 2);
            return d;
        }

        protected override void Paint(Graphics g, int W, int H)
        {
            float R = WinRadius;
            Ui.Fill(g, new RectangleF(0, 0, W, H), R, Palette.DialogFill);

            Ui.Text(g, dlTitle, Ui.F(12.5f, true), new RectangleF(22, 20, W - 44, 30), Palette.Text, StringAlignment.Near, true, StringAlignment.Center);

            Font bf = Ui.F(9.5f);
            float ty = 58f;
            foreach (string line in Ui.Wrap(null, dlBody, bf, W - 44))
            {
                Ui.Text(g, line, bf, new RectangleF(22, ty, W - 44, 20), Palette.SubText, StringAlignment.Near, false, StringAlignment.Center);
                ty += 20f;
            }

            float bh = 36f, bw = 92f, by = H - 22f - 36f;
            RectangleF rOk = new RectangleF(W - 22f - bw, by, bw, bh);
            bool okHover = IsHover("ok");
            Color okFill, okBorder, okFore;
            if (danger)
            {
                okFill = okHover ? Palette.Danger : Palette.Soft;
                okBorder = Palette.DangerLine;
                okFore = okHover ? Color.White : Palette.Danger;
            }
            else
            {
                okFill = okHover ? Color.FromArgb(255, Palette.AccentHover) : Color.FromArgb(236, Palette.AccentFill);
                okBorder = okFill;
                okFore = Palette.OnAccent;
            }
            Ui.FillBorder(g, rOk, Palette.BtnRadius, okFill, okBorder, 1f);
            Ui.Text(g, okText, Ui.F(9.5f, danger || !Palette.AccentUsesDarkText), rOk, okFore, StringAlignment.Center, false, StringAlignment.Center);
            AddHot("ok", rOk);

            if (!string.IsNullOrEmpty(cancelText))
            {
                RectangleF rCancel = new RectangleF(rOk.X - 8f - bw, by, bw, bh);
                bool ch = IsHover("cancel");
                Ui.FillBorder(g, rCancel, Palette.BtnRadius, ch ? Palette.Sel : Palette.Soft, Palette.Line, 1f);
                Ui.Text(g, cancelText, Ui.F(9.5f), rCancel, Palette.Text, StringAlignment.Center, false, StringAlignment.Center);
                AddHot("cancel", rCancel);
            }
        }

        protected override void OnHotClick(string key)
        {
            if (key == "ok") { DialogResult = DialogResult.OK; Close(); }
            else if (key == "cancel") { DialogResult = DialogResult.Cancel; Close(); }
        }

        protected override void OnEsc()
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }
}
