using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Tray
{
    // 全局开关（暂停 / 恢复）的屏上提示：无边框、置顶、点击穿透、不抢焦点，淡入 → 停留 → 淡出。
    //
    // 不抢焦点是硬要求，不是礼貌问题：提示自己一旦成为前台窗口，引擎的匹配会走到
    // 「自己的窗口 → 桌面配置」那一支，正在玩游戏的人会突然开始用桌面配置控制游戏外的地方。
    // 所以 WS_EX_NOACTIVATE + ShowWithoutActivation 两个一起上，另外用 WS_EX_TOOLWINDOW
    // 把它挡在 Alt+Tab 之外。
    internal sealed class OsdOverlay : Form
    {
        private const int FadeInMs = 150;
        private const int HoldMs = 950;
        private const int FadeOutMs = 340;
        // 透明度自己用分层窗口属性控制（不用 WinForms 的 Opacity）：Opacity 在动画里会重建句柄，
        // 重建后的新窗口丢掉 WS_EX_TOPMOST，提示就被前台窗口压住了（实测 ex 从 0x…8 变回 0x…0）。
        // 峰值避开 255：满值就让窗口退出分层状态，同样会丢样式。
        private const byte PeakAlpha = 242;
        private const byte FloorAlpha = 6;

        private static OsdOverlay _live;

        private readonly string _title;
        private readonly string _hint;
        private readonly Color _accent;
        private static readonly Color BgColor = Color.FromArgb(20, 23, 28);
        private static readonly Color FgColor = Color.FromArgb(242, 245, 248);
        private static readonly Color FgDim = Color.FromArgb(158, 168, 180);

        private readonly Font _fTitle;
        private readonly Font _fHint;
        private readonly Stopwatch _clock = new Stopwatch();
        private readonly Timer _timer = new Timer();
        private readonly float _scale;
        private int _padX, _padY, _gap, _bar, _titleH, _hintH;
        private int _lastStep = -1;

        private OsdOverlay(string title, string hint, Color accent)
        {
            _title = title ?? "";
            _hint = hint ?? "";
            _accent = accent;
            // 先建句柄，让 DeviceDpi 拿到真实缩放比（和主窗同样的做法）
            CreateHandle();
            _scale = DeviceDpi / 96f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            Text = "MyControllerCompanion OSD";
            _fTitle = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Point);
            _fHint = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
            Measure();
            RoundCorners();
            ApplyAlpha(FloorAlpha);
            _timer.Interval = 15;
            _timer.Tick += (s, e) => Step();
        }

        // 点击穿透 + 不抢焦点 + 不进 Alt+Tab，并且一开始就是分层 + 置顶窗口：
        // 置顶写在这里而不是运行时 SetWindowPos，句柄重建也照样是置顶的。
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000008   // WS_EX_TOPMOST
                            | 0x00080000   // WS_EX_LAYERED
                            | 0x00000020   // WS_EX_TRANSPARENT
                            | 0x08000000   // WS_EX_NOACTIVATE
                            | 0x00000080;  // WS_EX_TOOLWINDOW
                cp.ExStyle &= ~0x00040000; // WS_EX_APPWINDOW
                return cp;
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint colorKey, byte alpha, uint flags);

        private byte _alpha = FloorAlpha;

        private void ApplyAlpha(byte a)
        {
            _alpha = a;
            try { SetLayeredWindowAttributes(Handle, 0, a, 0x00000002 /* LWA_ALPHA */); }
            catch { }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        private int Sc(int v) { return (int)Math.Round(v * _scale, MidpointRounding.AwayFromZero); }

        private void Measure()
        {
            _padX = Sc(30); _padY = Sc(20); _gap = Sc(8); _bar = Sc(4);
            var t = TextRenderer.MeasureText(_title, _fTitle, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            var h = TextRenderer.MeasureText(_hint, _fHint, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            _titleH = t.Height; _hintH = h.Height;
            int w = _padX * 2 + Math.Max(t.Width, h.Width);
            int hh = _padY * 2 + _titleH + _gap + _hintH;
            ClientSize = new Size(Math.Max(w, Sc(300)), hh);
        }

        // Win11 的 DWM 圆角；拿不到就让它是直角，两种情况都不会出现锯齿
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        private void RoundCorners()
        {
            try
            {
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(Handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref round, sizeof(int));
            }
            catch { }
        }

        // 放在「前台窗口所在那块屏」的上方中间：游戏一般跑在哪一块就在哪一块提示
        private static Rectangle TargetBounds()
        {
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                RECT r;
                if (fg != IntPtr.Zero && Native.GetWindowRect(fg, out r))
                {
                    var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                    // 最小化窗口的坐标是 -32000 那种，别拿它去挑屏幕
                    if (rect.Width >= 200 && rect.Height >= 200 && rect.Right > -10000 && rect.Bottom > -10000)
                        return Screen.FromRectangle(rect).Bounds;
                }
            }
            catch { }
            return Screen.PrimaryScreen.Bounds;
        }

        private void Place()
        {
            Rectangle b = TargetBounds();
            int x = b.Left + (b.Width - Width) / 2;
            int y = b.Top + Math.Max(Sc(56), (int)(b.Height * 0.075f));
            Location = new Point(x, y);
        }

        // 置顶必须显式设一次：TopMost 属性在句柄建好之前设下去不生效（实测扩展样式里没有 0x8），
        // 结果提示被前台窗口压住一半。SWP_NOACTIVATE 保证这一下不会把焦点抢过来。
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
        private static readonly IntPtr HwndTopMost = new IntPtr(-1);
        private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoActivate = 0x0010, SwpShowWindow = 0x0040;

        private void EnsureTopMost()
        {
            try
            {
                SetWindowPos(Handle, HwndTopMost, 0, 0, 0, 0,
                    SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
            }
            catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (var bg = new SolidBrush(BgColor)) g.FillRectangle(bg, ClientRectangle);
            using (var bar = new SolidBrush(_accent)) g.FillRectangle(bar, 0, 0, _bar, ClientSize.Height);
            int x = _padX;
            int w = ClientSize.Width - _padX * 2;
            int y = _padY;
            TextRenderer.DrawText(g, _title, _fTitle, new Rectangle(x, y, w, _titleH), FgColor,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            y += _titleH + _gap;
            TextRenderer.DrawText(g, _hint, _fHint, new Rectangle(x, y, w, _hintH), FgDim,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        private static float Smooth(float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return t * t * (3f - 2f * t);
        }

        private void SetAlpha(float k)
        {
            if (k < 0f) k = 0f;
            if (k > 1f) k = 1f;
            int a = (int)Math.Round(FloorAlpha + (PeakAlpha - FloorAlpha) * k);
            if (a < 1) a = 1;
            if (a > 255) a = 255;
            if (a == _alpha) return;
            ApplyAlpha((byte)a);
        }

        private void Step()
        {
            int ms = (int)_clock.ElapsedMilliseconds;
            int holdEnd = FadeInMs + HoldMs;
            if (ms > holdEnd + FadeOutMs + 60) { Retire(); return; }
            if (ms == _lastStep) return;
            _lastStep = ms;
            float k;
            if (ms < FadeInMs) k = Smooth(ms / (float)FadeInMs);
            else if (ms < holdEnd) k = 1f;
            else k = 1f - Smooth((ms - holdEnd) / (float)FadeOutMs);
            SetAlpha(k);
        }

        private void Retire()
        {
            try { _timer.Stop(); } catch { }
            if (ReferenceEquals(_live, this)) _live = null;
            try { Hide(); } catch { }
            try { Dispose(); } catch { }
        }

        // 换一条新提示：旧的立刻收掉，不叠层、不排队（连按两下开关只该看到一次最新的结果）
        internal static void ShowToast(string title, string hint, Color accent)
        {
            var old = _live;
            _live = null;
            try { old?.Retire(); } catch { }
            OsdOverlay f;
            try { f = new OsdOverlay(title, hint, accent); }
            catch { return; }
            _live = f;
            try
            {
                f.Place();
                f.Show();
                f.EnsureTopMost();
                f._clock.Start();
                f._timer.Start();
            }
            catch
            {
                try { f.Retire(); } catch { }
            }
        }

        internal static OsdOverlay CurrentForTest { get { return _live == null || _live.IsDisposed ? null : _live; } }
        internal byte AlphaForTest { get { return _alpha; } }
        internal string TitleForTest { get { return _title; } }
        internal string HintForTest { get { return _hint; } }
        internal void CloseForTest() { Retire(); }

        // 自检用：置顶到底有没有落下去，看调用前后扩展样式里有没有 0x8
        internal string TopMostProbeForTest()
        {
            long before = GetWindowLongPtr(Handle, -20).ToInt64();
            bool ok = SetWindowPos(Handle, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
            int err = Marshal.GetLastWin32Error();
            long after = GetWindowLongPtr(Handle, -20).ToInt64();
            return "before=0x" + before.ToString("X8") + " ok=" + ok + " err=" + err
                + " after=0x" + after.ToString("X8");
        }
    }
}
