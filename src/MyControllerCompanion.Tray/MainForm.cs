using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Tray
{
    public sealed class MainForm : Form
    {
        private readonly List<Profile> _profiles;
        private readonly string _storePath;
        private readonly MapperEngine _engine = new MapperEngine();
        private readonly NotifyIcon _tray = new NotifyIcon();
        private readonly ToolStripMenuItem _pauseItem = new ToolStripMenuItem("全局暂停注入");
        private readonly ToolStripMenuItem _autostartItem = new ToolStripMenuItem("开机自启动");
        private readonly ToolStripMenuItem _singleItem = new ToolStripMenuItem("单实例运行（防重复打开）");
        private readonly AppSettings _settings;
        private readonly ListView _list = new ListView();
        private readonly SplitContainer _split = new SplitContainer();
        private readonly SplitContainer _splitRight = new SplitContainer();
        private readonly MapVisual _visual = new MapVisual();
        private readonly ComboBox _cmbLayout = new NoWheelComboBox();
        private readonly TabControl _viewTabs = new TabControl();
        private readonly TabPage _configTab = new TabPage("配置");
        private readonly TabPage _mapTab = new TabPage("映射图");
        private readonly Panel _rightHost = new Panel();
        private Panel _configScroll;
        private readonly ComboBox _cmbMappingSource = new NoWheelComboBox();
        private readonly CheckBox _chkCaptureMode = new CheckBox();
        private readonly Dictionary<string, Control> _schemeControls = new Dictionary<string, Control>();
        private readonly Label _lblMappingSource = new Label();
        private Keys _capturePressedModifiers;
        private Button _btnSplitToggle;
        private Button _btnAddFullscreen;
        private Button _btnDelete;
        private TableLayoutPanel _configTable;
        private CheckBox _chkGlobalPause;
        private Label _pauseLight;
        private Label _padStatus;
        private CheckBox _chkAutostart;
        private readonly ToolTip _tips = new ToolTip();
        private bool _autostartSyncing;
        private bool _autostartHealing;
        private string _autostartError = "";
        // 自检可用 MYCONTROLLERCOMPANION_RUNVALUE 换一个注册表值名，避免测试动到真实自启项
        private readonly string _runValue = Environment.GetEnvironmentVariable("MYCONTROLLERCOMPANION_RUNVALUE") ?? "MyControllerCompanion";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private bool _silentStart;              // 由 --tray 启动（开机自启走这条）
        private static readonly int _wmTaskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
        private bool _mapCollapsed;
        private int _widthBeforeMapCollapse;
        private int _mapSplitBeforeCollapse;
        private int _mapWidthBeforeCollapse;
        private bool _singleWidthSaved;
        private int _widthBeforeSingle;
        private ColumnHeader _colName, _colMode, _colState;
        private bool _layoutDone;

        private readonly ListView _recentSwitches = new ListView();
        private Panel _bottomBar;
        private bool _recentColsBusy;
        private bool _recentColsUserResized;   // 用户拖过列宽：以后不再自动排布
        private bool _recentColsArmed;         // 首次自动排布完成后，列宽变化才算用户操作
        private readonly int[] _recentApplied = new[] { -1, -1, -1 };

        private readonly Queue<string[]> _switchHistory = new Queue<string[]>();
        private readonly object _switchHistoryLock = new object();
        private readonly TextBox _txtName = new TextBox();
        private readonly TextBox _txtProcess = new TextBox();
        private readonly TextBox _txtWindowTitle = new TextBox();
        private Button _btnPickWindow;
        private Button _btnLaunch;              // 「启动应用」：只在有 exe 路径且进程没在跑时出现
        private readonly TextBox _txtPauseCombo = new TextBox();   // 组合键：如 Start+Back@1
        private TextBox _txtExePath;            // 只读显示记住的程序路径
        private readonly ComboBox _cmbMatchMode = new NoWheelComboBox();
        private readonly CheckBox _chkEnabled = new CheckBox();
        private readonly CheckBox _chkNoInject = new CheckBox();
        private readonly Dictionary<string, TextBox> _btnBoxes = new Dictionary<string, TextBox>();
        // 每个键位框右边的单独捕获按钮（✋），以及框的视觉顺序（「捕获一个」自动跳下一个用）
        private readonly Dictionary<string, Button> _captureBtns = new Dictionary<string, Button>();
        private readonly List<KeyTextBox> _keyOrder = new List<KeyTextBox>();
        private KeyTextBox _armedBox;      // 单独捕获按下去的那个框
        private KeyTextBox _advanceFrom;   // 「捕获一个」刚填完的框，松开后跳到下一个
        private Keys _advanceKey;
        private SliderBox _slDeadzone;
        private readonly ComboBox _cmbLeftStick = new NoWheelComboBox();
        private readonly ComboBox _cmbRightStick = new NoWheelComboBox();
        private readonly ComboBox _cmbDpad = new NoWheelComboBox();
        private readonly ComboBox _cmbMouseMode = new NoWheelComboBox();
        private SliderBox _slMouseSpeed;
        private SliderBox _slWheelSpeed;
        private bool _loading;
        private bool _reallyExit;
        private TextBox _captureTarget;
        private Keys _captureModifiers;
        private System.Windows.Forms.Timer _captureTimer;
        // 捕获鼠标中键/侧键：低级鼠标钩子，只在「捕获按键」开启时安装
        private delegate IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam);
        private MouseHookProc _mouseHookProc;
        private IntPtr _mouseHook;
        [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int idHook, MouseHookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        private readonly float _scale = 1f;

        // 界面尺寸一律按 96 DPI 的逻辑像素写，这里统一乘上真实缩放比（200% 时 = 2）
        private int Sc(int v) { return (int)Math.Round(v * _scale, MidpointRounding.AwayFromZero); }
        private int Sc(float v) { return (int)Math.Round(v * _scale, MidpointRounding.AwayFromZero); }

        private readonly bool _startMapCollapsed;

        // 自身的完整性等级：Low 时键鼠注入会被系统丢掉（界面正常但按了没反应），必须开局就喊出来
        private static readonly string _integrity = Native.IntegrityLevel();

        public MainForm() : this(false) { }

        public MainForm(bool startMapCollapsed, AppSettings settings = null, bool silentStart = false)
        {
            _startMapCollapsed = startMapCollapsed;
            _silentStart = silentStart;
            _settings = settings ?? new AppSettings();
            // PerMonitorV2：进程按真实 DPI 渲染（文字清晰）。先建句柄让 DeviceDpi 拿到真值，
            // 后面的布局全部按 _scale 放大；不再让 WinForms 自动缩放（那只放大字体不放控件）。
            CreateHandle();
            _scale = DeviceDpi / 96f;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.None;
            Text = "MyControllerCompanion 手柄映射";
            Width = Sc(1000); Height = Sc(640);
            MinimumSize = new Size(Sc(820), Sc(420));
            AllowDrop = true;

            // 自检时可用 MYCONTROLLERCOMPANION_STORE 指向临时副本，避免改到真实配置
            _storePath = Environment.GetEnvironmentVariable("MYCONTROLLERCOMPANION_STORE") ?? ProfilesStore.DefaultFile();
            _profiles = ProfilesStore.Load(_storePath);
            // 首次运行/配置损坏时没有桌面配置：补一个桌面兜底，否则列表为空、桌面下完全不注入
            if (!_profiles.Exists(p => IsProfileMode(p, "Desktop")))
            {
                _profiles.Insert(0, new Profile
                {
                    Name = "桌面",
                    MatchMode = "Desktop",
                    ProcessName = "",
                    ExePath = "",
                    Enabled = true,
                    Map = DefaultDesktopMap()
                });
                try { ProfilesStore.Save(_storePath, _profiles); }
                catch (Exception ex) { Log("seed desktop save failed: " + ex.Message); }
                Log("first run: seeded default desktop profile -> " + _storePath);
            }
            NormalizeProfileOrder();
            // 老配置没有「摇杆作用」字段：按旧开关推导后回写旧字段，保证映射图/引擎一致
            foreach (var p in _profiles) StickRoles.SyncLegacy(p.Map);
            _engine.Profiles = _profiles;
            _engine.Log += s => AppendLog(s);
            // 手柄上的「暂停开关」改的是同一个 Paused：勾选框和红绿灯跟着变
            _engine.PausedChanged += on =>
            {
                try
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke(new Action(() =>
                    {
                        if (_chkGlobalPause != null && _chkGlobalPause.Checked != on) _chkGlobalPause.Checked = on;
                        UpdatePauseUi();
                        ShowPauseToast(on);
                    }));
                }
                catch { }
            };
            _engine.ProfileEnabledChanged += (pr, on) =>
            {
                // 引擎线程触发；切回 UI 线程保存并刷新列表里的启用状态
                try
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke(new Action(() => { Save(); RefreshListKeeping(pr); }));
                }
                catch { }
            };
            _engine.Start();
            Log("=== MyControllerCompanion start " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ver=" + AppVersion()
                + " build=" + BuildStampForLog()
                + " xinput=" + XInputLib.TryLoad() + " integrity=" + _integrity
                + " args=" + StartupArgsForLog() + " ===");
            BuildTray();
            EnsureTrayIconForShell();
            if (_silentStart) Log("autostart: 启动后最小化到任务栏");
            if (!string.Equals(_integrity, "Medium", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(_integrity, "High", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(_integrity, "System", StringComparison.OrdinalIgnoreCase))
            {
                WarnLowIntegrity();
            }
            BuildUi();
            RefreshList();
            RefreshSwitchHistory();
            Log("store=" + _storePath + " profiles=" + _profiles.Count);
            SelectedIndex = _profiles.Count > 0 ? 0 : -1;

            var timer = new System.Windows.Forms.Timer { Interval = 500 };
            timer.Tick += (s, e) => UpdateStatus();
            timer.Start();

            var runTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            runTimer.Tick += (s, e) => UpdateRunStates();
            runTimer.Start();
            UpdateRunStates();

            DragEnter += OnDragEnter;
            DragDrop += OnDragDrop;
            FormClosing += OnClosing;
            // 最小化启动（开机自启）时 OnShown 被跳过：等从任务栏还原、拿到正常尺寸再补布局
            Resize += (s, e) =>
            {
                if (!_layoutDone && WindowState != FormWindowState.Minimized) ApplyInitialLayout();
            };
        }

        // ---------- 托盘 ----------
        // 低完整性进程发出的 SendInput / SetCursorPos 会被 UIPI 直接丢弃：
        // 日志照常打印 inject key down，但游戏和桌面都收不到，症状是「看着在跑、实际没反应」。
        private void WarnLowIntegrity()
        {
            const string msg = "当前进程是低完整性（Low），键盘/鼠标注入会被 Windows 拦掉。"
                + "请以普通权限（非受限环境）重新运行本程序。";
            Log("WARN low integrity: " + msg);
            Log("WARN 当前完整性=" + _integrity);
            try
            {
                _tray.BalloonTipTitle = "MyControllerCompanion：注入会被系统拦截";
                _tray.BalloonTipText = msg;
                _tray.BalloonTipIcon = ToolTipIcon.Warning;
                _tray.ShowBalloonTip(15000);
            }
            catch { }
        }

        private void BuildTray()
        {
            _tray.Icon = SystemIcons.Application;
            _tray.Text = "MyControllerCompanion";
            _tray.Visible = true;
            _tray.DoubleClick += (s, e) => ShowForm();
            var menu = new ContextMenuStrip();
            var open = new ToolStripMenuItem("打开设置");
            open.Click += (s, e) => ShowForm();
            _pauseItem.Checked = false;
            _pauseItem.CheckOnClick = true;
            _pauseItem.Click += (s, e) => { _engine.SetPaused(_pauseItem.Checked, "托盘菜单"); UpdatePauseUi(); };
            var exit = new ToolStripMenuItem("退出");
            exit.Click += (s, e) => { _reallyExit = true; Close(); };
            menu.Items.Add(open);
            menu.Items.Add(_pauseItem);
            // 开机自启走 HKCU\...\Run，当前用户即可，不需要管理员权限
            _autostartItem.CheckOnClick = true;
            _autostartItem.Click += (s, e) => ApplyAutostart(_autostartItem.Checked, true);
            menu.Items.Add(_autostartItem);
            _singleItem.CheckOnClick = true;
            _singleItem.Checked = _settings.SingleInstance;
            _singleItem.ToolTipText = "勾选后重复启动会唤出已运行的窗口；修改在下次启动生效";
            _singleItem.Click += (s, e) =>
            {
                _settings.SingleInstance = _singleItem.Checked;
                SettingsStore.Save(SettingsStore.DefaultFile(), _settings);
            };
            menu.Items.Add(_singleItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exit);
            _tray.ContextMenuStrip = menu;
        }

        private static string AutostartCommand()
        {
            string exe = Environment.ProcessPath ?? Application.ExecutablePath;
            if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                var dll = System.Reflection.Assembly.GetEntryAssembly()?.Location;
                if (!string.IsNullOrEmpty(dll)) return "\"" + exe + "\"" + " \"" + dll + "\" --tray";
            }
            return "\"" + exe + "\" --tray";
        }

        // 版本号来自 Directory.Build.props 的 <Version>，日志和 --autostart-report 都读这一处
        internal static string AppVersion()
        {
            try
            {
                var v = typeof(MainForm).Assembly.GetName().Version;
                if (v == null) return "?";
                if (v.Build <= 0 && v.Revision <= 0) return v.Major + "." + v.Minor;
                return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);
            }
            catch { return "?"; }
        }

        // 启动行里带上 exe 的构建时间：一眼看出跑的是哪份产物（部署没生效时最容易踩这个）
        private static string BuildStampForLog()
        {
            try
            {
                string exe = Environment.ProcessPath ?? Application.ExecutablePath;
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return "?";
                return File.GetLastWriteTime(exe).ToString("MM-dd HH:mm");
            }
            catch { return "?"; }
        }

        private static string StartupArgsForLog()
        {
            try
            {
                var a = Environment.GetCommandLineArgs();
                if (a.Length <= 1) return "(none)";
                var parts = new string[a.Length - 1];
                Array.Copy(a, 1, parts, 0, parts.Length);
                return string.Join(" ", parts);
            }
            catch { return "?"; }
        }

        // 开机自启时 Explorer 的通知区往往比我们慢：图标挂上去会被吞掉，等于「启动了但看不到」。
        // 等 Shell_TrayWnd 出现后重挂一次，之后再靠 TaskbarCreated 广播兜住 Explorer 重启。
        private void EnsureTrayIconForShell()
        {
            var t = new System.Windows.Forms.Timer { Interval = 1000 };
            int tries = 0;
            t.Tick += (s, e) =>
            {
                tries++;
                bool shellReady = Native.FindWindow("Shell_TrayWnd", null) != IntPtr.Zero;
                if (shellReady)
                {
                    ReassertTrayIcon("shell ready (" + tries + "s)");
                    t.Stop(); t.Dispose();
                }
                else if (tries >= 30)
                {
                    Log("tray shell still missing after " + tries + "s");
                    t.Stop(); t.Dispose();
                }
            };
            t.Start();
        }

        private void ReassertTrayIcon(string why)
        {
            try
            {
                _tray.Visible = false;
                _tray.Visible = true;
                Log("tray icon re-added: " + why);
            }
            catch (Exception ex) { Log("tray icon re-add failed: " + ex.Message); }
        }

        protected override void WndProc(ref Message m)
        {
            // Explorer 重启（或开机时通知区重建）会广播 TaskbarCreated，收到就重挂图标
            if (m.Msg == _wmTaskbarCreated) ReassertTrayIcon("TaskbarCreated");
            base.WndProc(ref m);
        }

        // 开机自启体检（--autostart-report）：把「写没写进去、路径还对不对、有没有被系统禁用」一次列出来
        internal static string AutostartReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("version      = " + AppVersion());
            string exe = Environment.ProcessPath ?? Application.ExecutablePath;
            string expect = AutostartCommand();
            sb.AppendLine("exe          = " + exe);
            sb.AppendLine("expected cmd = " + expect);
            string value = null;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                    value = k?.GetValue("MyControllerCompanion") as string;
            }
            catch (Exception ex) { sb.AppendLine("run read     = FAILED " + ex.Message); }
            sb.AppendLine("run value    = " + (value ?? "(未写入)"));
            sb.AppendLine("run matches  = " + (value != null && string.Equals(value, expect, StringComparison.OrdinalIgnoreCase)));
            string target = ExeFromCommand(value ?? "");
            sb.AppendLine("target exe   = " + (target.Length > 0 ? target : "(空)"));
            sb.AppendLine("file exists  = " + (target.Length > 0 && File.Exists(target)));
            try
            {
                using (var sa = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", false))
                {
                    var raw = sa?.GetValue("MyControllerCompanion") as byte[];
                    sb.AppendLine("approved     = " + (raw == null ? "(无记录，系统视为启用)" : "flags=" + BitConverter.ToString(raw)));
                }
            }
            catch (Exception ex) { sb.AppendLine("approved     = 读取失败: " + ex.Message); }
            bool running = false;
            try
            {
                using (var m = new System.Threading.Mutex(false, "MyControllerCompanion.SingleInstance"))
                {
                    if (m.WaitOne(50)) { running = false; m.ReleaseMutex(); } else { running = true; }
                }
            }
            catch { }
            sb.AppendLine("instance     = " + (running ? "已有实例在跑" : "当前没有实例"));
            if (ShouldHealAutostart(value, out var why)) sb.AppendLine("heal         = 会改写（" + why + "）");
            else sb.AppendLine("heal         = 不改写（" + why + "）");
            sb.AppendLine("log          = " + Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MyControllerCompanion.log"));
            return sb.ToString().TrimEnd();
        }


        private string GetAutostartValue()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                    return k?.GetValue(_runValue) as string;
            }
            catch { return null; }
        }

        private bool IsAutostartEnabled()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                    return k != null && k.GetValue(_runValue) != null;
            }
            catch { return false; }
        }

        private void ApplyAutostart(bool on, bool showError)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey, true))
                {
                    if (on) k.SetValue(_runValue, AutostartCommand());
                    else k.DeleteValue(_runValue, false);
                }
            }
            catch (Exception ex)
            {
                _autostartError = ex.GetType().Name + ": " + ex.Message;
                if (showError) MessageBox.Show(this,
                    "写入开机自启动失败（HKCU\\...\\Run）：" + ex.Message
                    + "\n\n若标题栏提示「完整性=Low」，说明程序跑在受限环境里，请以普通权限重新运行。",
                    "MyControllerCompanion");
            }
            UpdateAutostartUi();
        }

        // 只在旧路径已经失效（程序被搬走 / 删了）时才改写，别因为「这次是另一份 exe 在跑」
        // 就把自启项劫持过去：开发目录里的副本是 Low 完整性，开机拉起它只会静默发不出键。
        // 判定抽出来，--autostart-report 也用同一套，报告里看到的就是真实会执行的决定。
        internal static bool ShouldHealAutostart(string cur, out string reason)
        {
            reason = "";
            if (string.IsNullOrEmpty(cur)) { reason = "没有自启项"; return false; }
            if (string.Equals(cur, AutostartCommand(), StringComparison.OrdinalIgnoreCase))
            {
                reason = "已经指向当前程序";
                return false;
            }
            string oldTarget = ExeFromCommand(cur);
            bool oldMissing = oldTarget.Length == 0 || !File.Exists(oldTarget);
            if (!oldMissing)
            {
                reason = "指向另一份仍存在的副本，保持不动";
                return false;
            }
            if (string.Equals(_integrity, "Low", StringComparison.OrdinalIgnoreCase))
            {
                reason = "旧副本已失效，但当前是 Low 完整性，不改写";
                return false;
            }
            reason = "旧副本已不存在，改写为当前路径";
            return true;
        }

        private void UpdateAutostartUi()
        {
            string cur = GetAutostartValue();
            if (cur != null && !_autostartHealing && ShouldHealAutostart(cur, out var why))
            {
                _autostartHealing = true;
                try { ApplyAutostart(true, false); }
                finally { _autostartHealing = false; }
                Log("autostart healed (" + why + ") -> " + AutostartCommand());
                return;
            }
            bool on = cur != null;
            _autostartSyncing = true;
            try
            {
                if (_chkAutostart != null && _chkAutostart.Checked != on) _chkAutostart.Checked = on;
                if (_autostartItem.Checked != on) _autostartItem.Checked = on;
            }
            finally { _autostartSyncing = false; }
        }

        // 从注册表命令行里抠出 exe 路径（带引号和不带引号两种写法）
        private static string ExeFromCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return "";
            string v = cmd.Trim();
            if (v.StartsWith("\"", StringComparison.Ordinal))
            {
                int end = v.IndexOf('"', 1);
                return end > 1 ? v.Substring(1, end - 1) : v.Trim('"');
            }
            return v.Split(' ')[0];
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            // 候选列表是独立顶层窗口：点它会让主窗先失活。此时不能立刻收起，
            // 否则鼠标还没抬起来列表就没了，点候选项等于没点。推迟一拍，焦点还在候选上就留着。
            try { BeginInvoke(new Action(KeyTextBox.DismissIfFocusElsewhere)); } catch { }
        }

        private void ShowForm()
        {
            Show();
            WindowState = FormWindowState.Normal;
            ShowInTaskbar = true;
            Activate();
        }

        // 重复启动时由 Program 的单实例监听线程调用，把已有窗口唤到前台
        internal void ShowFromOtherInstance()
        {
            Log("single-instance: 收到重复启动通知，唤出窗口");
            ShowForm();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // 最小化启动时 ClientSize 是 0，这时算出来的窗口位置/宽度是垃圾值，等还原再布局
            if (_layoutDone || WindowState == FormWindowState.Minimized) return;
            ApplyInitialLayout();
        }

        // 第一次真正以正常尺寸显示时算一次布局：分栏、列宽、窗口位置。
        // 最小化启动走 OnShown 会被跳过，所以在 Resize 里补一次，否则还原后列宽/分栏全是默认值。
        private void ApplyInitialLayout()
        {
            if (_layoutDone) return;
            _layoutDone = true;
            Log("layout: dpi=" + DeviceDpi + " scale=" + _scale + " client=" + ClientSize.Width + "x" + ClientSize.Height);
            try
            {
                // 屏幕放不下就缩到工作区大小（有些机器 100% 缩放的笔记本只有 1366x768）
                var wa = Screen.FromControl(this).WorkingArea;
                if (Width > wa.Width - 20 || Height > wa.Height - 40)
                {
                    Width = Math.Max(Math.Min(Width, wa.Width - 24), MinimumSize.Width);
                    Height = Math.Max(Math.Min(Height, wa.Height - 48), MinimumSize.Height);
                }

                // 高 DPI 下窗口按物理像素算得很宽，默认位置可能把右/下边挤出屏幕，居中放并保证整窗可见
                Location = new Point(
                    wa.Left + Math.Max(0, (wa.Width - Width) / 2),
                    wa.Top + Math.Max(0, (wa.Height - Height) / 2));
                Log("placed: " + Bounds + " in " + wa);

                // 主分栏宽度按实际像素分配：列表 | 右侧内容
                SetSplit(_split, Sc(240), Sc(500), (int)(_split.Width * 0.22f));
                SetSplit(_splitRight, Sc(380), Sc(380), (int)(_split.Panel2.Width * 0.52f));
                PlaceSplitToggle();

                // 列宽按可用宽度分配：「匹配」「状态」固定，剩下的都给名称
                int avail = _list.Width;
                _colMode.Width = Sc(50);
                _colState.Width = Sc(96);
                _colName.Width = Math.Max(Sc(96), avail - _colMode.Width - _colState.Width - Sc(28));

                FitRecentColumns();
                FitRecentHeight();
            }
            catch { }
            if (_startMapCollapsed) ToggleMap();
        }

        // 收起/展开右侧手柄映射图：收起时「收窄窗口」去掉映射图那一段宽度，编辑区不拉伸；
        // 展开时把宽度还回来、恢复分割位置
        private void SetMapCollapsed(bool collapse)
        {
            if (_cmbLayout.SelectedIndex == 1 || collapse == _mapCollapsed) return;
            if (collapse)
            {
                _mapSplitBeforeCollapse = _splitRight.SplitterDistance;
                _mapWidthBeforeCollapse = Math.Max(0, _splitRight.Width - _splitRight.SplitterDistance);
                _widthBeforeMapCollapse = Width;
                MinimumSize = new Size(Sc(700), Sc(420));
                // 收起后右侧只剩编辑区：先把主分栏右半的最小宽度放松，
                // 否则窗口缩到 700 时主分栏仍要求右半 ≥500，布局会被裁掉、把手也会跑到窗口外
                SetSplit(_split, Sc(240), Sc(260), _split.SplitterDistance);
                Width = Math.Max(MinimumSize.Width, Width - _mapWidthBeforeCollapse);
                _splitRight.Panel2Collapsed = true;
                _mapCollapsed = true;
            }
            else
            {
                // 展开时把并列视图的最小宽度也还回来，否则之后拖动窗口会卡在收起时的 700
                MinimumSize = new Size(Sc(820), Sc(420));
                // 按收起前的宽度还原（别用「当前宽度 + 映射图宽度」：窗口被最小宽度夹过时会越撑越宽）
                var wa = Screen.FromControl(this).WorkingArea;
                int target = Math.Max(_widthBeforeMapCollapse, MinimumSize.Width);
                Width = Math.Min(target, Math.Max(MinimumSize.Width, wa.Width - Sc(20)));
                SetSplit(_split, Sc(240), Sc(500), _split.SplitterDistance);
                _splitRight.Panel2Collapsed = false;
                _mapCollapsed = false;
                SetSplit(_splitRight, Sc(300), Sc(260), _mapSplitBeforeCollapse);
            }
            PlaceSplitToggle();
            // 窗口宽度/分栏位置是异步重排的，等这一轮布局跑完再摆一次把手
            try { BeginInvoke(new Action(PlaceSplitToggle)); } catch { }
        }

        // 并列模式的小把手：贴在分隔条中间，点一下收起/展开右侧映射图。
        // 收起后没有分隔条了，就贴在内容区右边缘，保证还能点回来。
        private void PlaceSplitToggle()
        {
            if (_btnSplitToggle == null || _splitRight == null || _rightHost == null) return;
            bool split = _cmbLayout.SelectedIndex != 1 && _splitRight.Visible;
            _btnSplitToggle.Visible = split;
            if (!split) return;
            int x = _splitRight.Panel2Collapsed || _splitRight.SplitterDistance <= 0
                ? _splitRight.ClientSize.Width
                : _splitRight.SplitterDistance;
            int y = (_splitRight.ClientSize.Height - _btnSplitToggle.Height) / 2;
            _btnSplitToggle.Text = _splitRight.Panel2Collapsed ? "◀" : "▶";
            try { _rightHost.Controls.SetChildIndex(_btnSplitToggle, 0); } catch { }
            int px = _splitRight.Left + x - _btnSplitToggle.Width / 2;
            // 收起时 x 正好是内容区右边缘，半个按钮会超出父容器被裁掉，往里收一下
            px = Math.Max(0, Math.Min(px, _rightHost.ClientSize.Width - _btnSplitToggle.Width));
            _btnSplitToggle.Location = new Point(px, _splitRight.Top + Math.Max(0, y));
        }

        // 只有并列模式有「收起/展开映射图」：入口是分隔条上的小把手。
        // 单视图靠顶部 Tab 切换配置/映射图，不需要额外按钮。
        private void ToggleMap()
        {
            if (_cmbLayout.SelectedIndex == 1) return;
            SetMapCollapsed(!_mapCollapsed);
            Log("map panel " + (_mapCollapsed ? "collapsed" : "expanded")
                + " form=" + Width + " splitRight=" + _splitRight.Width
                + " editor=" + _splitRight.Panel1.Width + " map=" + (_splitRight.Panel2Collapsed ? 0 : _splitRight.Panel2.Width));
        }

        // SplitContainer 的最小宽度和分割位置互相约束，宽度不够时先放宽最小宽度，避免抛异常
        private void SetSplit(SplitContainer sc, int min1, int min2, int want)
        {
            int w = sc.Width;
            if (w <= 0) return;
            int gap = Sc(30);
            if (w < min1 + min2 + gap)
            {
                min1 = Math.Max(Sc(60), (w - gap) / 3);
                min2 = Math.Max(Sc(60), (w - gap) / 3);
            }
            int lo = Math.Min(min1, w - gap);
            int hi = Math.Max(lo, w - min2 - Sc(4));
            int d = Math.Max(lo, Math.Min(hi, want));
            string err = "";
            try { sc.Panel1MinSize = lo; } catch (Exception e) { err += " p1min:" + e.Message; }
            try { sc.Panel2MinSize = Math.Max(Sc(25), Math.Min(min2, w - lo - Sc(4))); } catch (Exception e) { err += " p2min:" + e.Message; }
            try { sc.SplitterDistance = d; } catch (Exception e) { Log("setsplit failed: " + e.Message); }
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            // 记录是谁要关窗：没有这行时「程序自己没了」无法区分于「有人点了退出」
            Log("form closing: reallyExit=" + _reallyExit + " reason=" + e.CloseReason + " cancel=" + e.Cancel);
            UninstallMouseCaptureHook();
            if (_reallyExit)
            {
                _engine.Stop();
                _tray.Visible = false;
                return;
            }
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
        }

        // ---------- 界面 ----------
        private void BuildUi()
        {
            var split = _split;
            split.Dock = DockStyle.Fill;
            split.FixedPanel = FixedPanel.Panel1;
            Controls.Add(split);

            // 左侧列表
            var left = new Panel { Dock = DockStyle.Fill };
            var tip = new Label { Text = "拖 .exe 进来即添加配置", Dock = DockStyle.Top, Height = Sc(26), TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Sc(6), 0, 0, 0) };
            var btnBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Sc(96), FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(Sc(6)), WrapContents = true };
            var addBtn = new Button { Text = "添加程序…", AutoSize = true };
            addBtn.Click += (s, e) => OnAdd();
            _btnDelete = new Button { Text = "删除", AutoSize = true };
            _btnDelete.Click += (s, e) => OnDelete();
            _btnAddFullscreen = new Button { Text = "加全屏默认", AutoSize = true };
            _btnAddFullscreen.Click += (s, e) => OnAddFullscreen();
            btnBar.Controls.Add(addBtn);
            btnBar.Controls.Add(_btnDelete);
            btnBar.Controls.Add(_btnAddFullscreen);

            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.GridLines = false;
            _list.HideSelection = false;
            _list.MultiSelect = false;
            _colName = _list.Columns.Add("配置", Sc(150));
            _colMode = _list.Columns.Add("匹配", Sc(50));
            _colState = _list.Columns.Add("状态", Sc(96));
            _list.ItemSelectionChanged += (s, e) => { if (e.IsSelected) LoadSelected(); };

            // 先加列表（Fill 最后填充），再加 top/bottom，否则表头会被盖住
            left.Controls.Add(_list);
            left.Controls.Add(tip);
            left.Controls.Add(btnBar);
            split.Panel1.Controls.Add(left);

            // 右侧编辑区
            var right = new Panel { Dock = DockStyle.Fill };
            var topBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = Sc(40),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(Sc(8), Sc(4), Sc(4), Sc(2))
            };
            _cmbLayout.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbLayout.Width = Sc(130);
            _cmbLayout.Items.AddRange(new object[] { "并列显示", "单视图" });
            _cmbLayout.SelectedIndex = 0;
            topBar.Controls.Add(new Label { Text = "视图", AutoSize = true, Margin = new Padding(Sc(4), Sc(6), Sc(4), 0) });
            topBar.Controls.Add(_cmbLayout);
            _chkAutostart = new CheckBox { Text = "开机自启动", AutoSize = true, Margin = new Padding(Sc(14), Sc(8), 0, 0) };
            _tips.SetToolTip(_chkAutostart, "写入当前用户 HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run，不需要管理员权限");
            _chkAutostart.CheckedChanged += (s, e) =>
            {
                if (_autostartSyncing) return;
                ApplyAutostart(_chkAutostart.Checked, true);
            };
            topBar.Controls.Add(_chkAutostart);
            // 全局暂停 + 红绿灯（所有配置一起停，勾后面那个点是当前状态）
            _chkGlobalPause = new CheckBox { Text = "全局暂停注入", AutoSize = true, Margin = new Padding(Sc(18), Sc(8), 0, 0) };
            _pauseLight = new Label { Text = "●", AutoSize = true, Margin = new Padding(Sc(4), Sc(5), 0, 0) };
            _pauseLight.Font = new Font(Font.FontFamily, Math.Max(10f, Font.Size + 2f), FontStyle.Regular, GraphicsUnit.Point);
            _tips.SetToolTip(_chkGlobalPause, "所有配置一起停止注入（键盘 / 鼠标都不再输出）");
            _chkGlobalPause.CheckedChanged += (s, e) =>
            {
                _engine.SetPaused(_chkGlobalPause.Checked, "顶栏勾选");
                if (_pauseItem != null) _pauseItem.Checked = _chkGlobalPause.Checked;
                UpdatePauseUi();
            };
            topBar.Controls.Add(_chkGlobalPause);
            topBar.Controls.Add(_pauseLight);

            var table = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true, Padding = new Padding(Sc(8)) };
            _configTable = table;
            // 标签列按最长标签定宽，避免写死 132 时短标签右边留出一大块空白
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            int row = 0;
            _txtName.Width = Sc(300); _txtProcess.Width = Sc(300);
            AddRow(table, ref row, "显示名", _txtName);
            _cmbMatchMode.Items.AddRange(new object[] { "指定进程（游戏）", "指定窗口", "桌面", "任意全屏应用（兜底）" });
            _cmbMatchMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbMatchMode.Width = Sc(200);
            AddRow(table, ref row, "匹配方式", _cmbMatchMode);
            // 进程名：右边加「选窗口…」，直接从当前窗口里挑，省得去任务管理器找进程名
            var procRow = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Height = Sc(26) };
            _btnPickWindow = new Button { Text = "选窗口…", Dock = DockStyle.Right, Width = Sc(84) };
            _btnPickWindow.Click += (s, e) => OnPickWindow();
            _txtProcess.Dock = DockStyle.Fill;
            procRow.Controls.Add(_txtProcess);
            procRow.Controls.Add(_btnPickWindow);
            AddRow(table, ref row, "进程名(通配 *)", procRow);
            // 程序路径：进程跑起来时自动记下，右边「启动应用」在它没在跑时出现
            var pathRow = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Height = Sc(26) };
            _txtExePath = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, TabStop = false };
            _btnLaunch = new Button { Text = "启动应用", Dock = DockStyle.Right, Width = Sc(84), Visible = false };
            _btnLaunch.Click += (s, e) => OnLaunchApp();
            pathRow.Controls.Add(_txtExePath);
            pathRow.Controls.Add(_btnLaunch);
            AddRow(table, ref row, "程序路径", pathRow);
            // 可选：再用窗口名限定一层（同一个进程开多个窗口时用得上，留空就只看进程）
            _txtWindowTitle.Dock = DockStyle.Fill;
            var titleRow = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Height = Sc(26) };
            titleRow.Controls.Add(_txtWindowTitle);
            _tips.SetToolTip(_txtWindowTitle, "留空 = 只按进程匹配；填了就要窗口名也对上才生效。支持末尾 * 和多选（用 , ; | 分隔）");
            AddRow(table, ref row, "窗口名(可留空，通配 *)", titleRow);
            _chkEnabled.Text = "启用"; _chkEnabled.Checked = true;
            AddRow(table, ref row, "启用", _chkEnabled);
            _chkNoInject.Text = "游戏自带手柄，不注入";
            AddRow(table, ref row, "不注入", _chkNoInject);

            var schemeHeader = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                // 窗口变窄时让「拷贝键位…」换行而不是被面板边缘裁掉
                WrapContents = true,
                Margin = new Padding(0)
            };
            schemeHeader.Controls.Add(new Label { Text = "映射方案", AutoSize = true, Margin = new Padding(0, Sc(6), Sc(10), 0) });
            _cmbMappingSource.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbMappingSource.Width = Sc(230);
            _lblMappingSource.Text = "实时跟随";
            _lblMappingSource.AutoSize = true;
            _lblMappingSource.Margin = new Padding(0, Sc(6), Sc(4), 0);
            schemeHeader.Controls.Add(_lblMappingSource);
            schemeHeader.Controls.Add(_cmbMappingSource);
            var copyBtn = new Button { Text = "拷贝键位…", AutoSize = true, Margin = new Padding(Sc(8), 0, 0, 0) };
            copyBtn.Click += (s, e) => OnCopyMapping();
            schemeHeader.Controls.Add(copyBtn);
            AddRow(table, ref row, "方案来源", schemeHeader);
            _chkCaptureMode.Text = "捕获一个";
            _chkCaptureMode.AutoSize = true;
            var keyHeader = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                WrapContents = true,
                Margin = new Padding(0)
            };
            keyHeader.Controls.Add(_chkCaptureMode);
            var helpBtn = new Button { Text = "键位说明 ?", AutoSize = true, Margin = new Padding(Sc(10), 0, 0, 0) };
            helpBtn.Click += (s, e) => ShowKeyHelp();
            keyHeader.Controls.Add(helpBtn);
            AddRow(table, ref row, "键位录入", keyHeader);
            var suggestions = new List<string>();
            for (char c = 'A'; c <= 'Z'; c++) suggestions.Add(c.ToString());
            for (char c = '0'; c <= '9'; c++) suggestions.Add(c.ToString());
            suggestions.AddRange(new[]
            {
                "Esc", "Shift", "LShift", "RShift", "Space", "Tab", "Enter", "Ctrl", "Alt", "Backspace", "Menu",
                "Up", "Down", "ArrowLeft", "ArrowRight",
                "Num0", "Num1", "Num2", "Num3", "Num4", "Num5", "Num6", "Num7", "Num8", "Num9",
                "NumDot", "NumDiv", "NumMul", "NumSub", "NumAdd", "NumLock",
                "MouseLeft", "MouseRight", "MouseMiddle", "MouseX1", "MouseX2", "WheelUp", "WheelDown",
                "SetEnable", "SetDisable", "TriggerEnable", "TogglePause", "Pass"
            });
            KeyTextBox.SetSuggestions(suggestions);

            foreach (var bn in Mapping.ButtonNames)
            {
                if (IsDpadButton(bn)) continue;   // 十字键放到「十字键作用」下面
                var tb = AddKeyRow(table, ref row, bn);
                _schemeControls[bn] = tb;
            }

            // 组合键：绕开读不到的键（比如分享键）。两个键同时按住够时长才触发。
            _tips.SetToolTip(_txtPauseCombo,
                "两个按键名用 + 连接，@ 后面是按住秒数，例如 Start+Back@1（菜单键 + 视图键按住 1 秒）\r\n"
                + "触发的是全局开关：停掉 / 恢复全部映射注入。留空 = 关闭。");
            _schemeControls["PauseCombo"] = _txtPauseCombo;
            AddRow(table, ref row, "全局开关组合键\n（例：Start+Back@1）", _txtPauseCombo);

            // 十字键作用紧挨着四个方向的单独配置，方便对照
            _cmbDpad.Items.AddRange(new object[] { "无", "WASD", "方向键", "WASD + 方向键", "自定义（用下面四行）" });
            _cmbDpad.DropDownStyle = ComboBoxStyle.DropDownList;
            _schemeControls["Dpad"] = _cmbDpad;
            AddRow(table, ref row, "十字键作用", _cmbDpad);
            foreach (var bn in new[] { "DUp", "DDown", "DLeft", "DRight" })
            {
                var tb = AddKeyRow(table, ref row, bn);
                _schemeControls[bn] = tb;
            }

            _slDeadzone = new SliderBox(0, 0.6, 2, Sc(76), Sc(26));
            _schemeControls["Deadzone"] = _slDeadzone;
            AddRow(table, ref row, "死区（0–0.6）", _slDeadzone);
            // 每根摇杆只选一个作用，避免「开关 + 下拉」重复表达
            var stickRoles = new object[] { "无", "鼠标", "滚轮", "移动（WASD）", "移动（方向键）", "移动（WASD+方向键）" };
            _cmbLeftStick.Items.AddRange(stickRoles);
            _cmbLeftStick.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbRightStick.Items.AddRange(stickRoles);
            _cmbRightStick.DropDownStyle = ComboBoxStyle.DropDownList;
            _schemeControls["LeftStick"] = _cmbLeftStick;
            _schemeControls["RightStick"] = _cmbRightStick;
            AddRow(table, ref row, "左摇杆作用", _cmbLeftStick);
            AddRow(table, ref row, "右摇杆作用", _cmbRightStick);

            _cmbMouseMode.Items.AddRange(new object[] { "触摸板（相对移动）", "绝对定位（像手柄光标）" });
            _cmbMouseMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _schemeControls["Relative"] = _cmbMouseMode;
            _slMouseSpeed = new SliderBox(100, 3000, 0, Sc(76), Sc(26));
            _schemeControls["MouseSpeed"] = _slMouseSpeed;
            AddRow(table, ref row, "鼠标模式", _cmbMouseMode);
            AddRow(table, ref row, "鼠标速度（像素/秒）", _slMouseSpeed);

            _slWheelSpeed = new SliderBox(1, 20, 0, Sc(76), Sc(26));
            _schemeControls["WheelSpeed"] = _slWheelSpeed;
            AddRow(table, ref row, "滚轮速度（格/秒）", _slWheelSpeed);

            _configScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            _configScroll.Controls.Add(table);
            _visual.Dock = DockStyle.Fill;
            _viewTabs.Dock = DockStyle.Fill;
            _viewTabs.TabPages.Add(_configTab);
            _viewTabs.TabPages.Add(_mapTab);
            _rightHost.Dock = DockStyle.Fill;
            _rightHost.Controls.Add(_splitRight);
            _rightHost.Controls.Add(_viewTabs);
            right.Controls.Add(_rightHost);
            right.Controls.Add(topBar);

            // 底部：最近配置切换记录，固定只露三行，其余滚动
            _bottomBar = new Panel { Dock = DockStyle.Bottom, Height = Sc(98) };
            var bottom = _bottomBar;
            var recentLabel = new Label
            {
                Text = "最近状态变化（时间 / 配置切换或前台窗口变化）",
                Dock = DockStyle.Top,
                Height = Sc(24),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(Sc(8), 0, 0, 0)
            };
            _recentSwitches.Dock = DockStyle.Fill;
            _recentSwitches.View = View.Details;
            // 带列名，但点列头不排序；列宽可拖，拖完由 FitRecentColumns 平衡，保证不出横向滚动条
            _recentSwitches.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _recentSwitches.FullRowSelect = true;
            _recentSwitches.MultiSelect = false;
            _recentSwitches.HideSelection = false;
            _recentSwitches.Scrollable = true;
            _recentSwitches.Font = new Font(Font.FontFamily, Math.Max(8f, Font.Size - 1f), FontStyle.Regular, GraphicsUnit.Point);
            _recentSwitches.Columns.Add("时间", Sc(64));
            _recentSwitches.Columns.Add("变化", Sc(190));
            _recentSwitches.Columns.Add("窗口", Sc(240));
            _recentSwitches.ColumnWidthChanged += (s, e) =>
            {
                // 用户拖列头就记住，之后不再自动改列宽（想让「窗口」列更宽就随便拖）
                if (_recentColsArmed && _recentSwitches.Columns.Count == 3)
                {
                    bool ours = _recentSwitches.Columns[0].Width == _recentApplied[0]
                             && _recentSwitches.Columns[1].Width == _recentApplied[1]
                             && _recentSwitches.Columns[2].Width == _recentApplied[2];
                    if (!ours) _recentColsUserResized = true;
                }
                ScheduleRecentRefresh();
            };
            _recentSwitches.Resize += (s, e) => { FitRecentColumns(); FitRecentHeight(); };
            // 高度按「标签 + 列头 + 恰好 3 行」算；窗口显示后再按真实列头高度校正（FitRecentHeight）
            int rowH = _recentSwitches.Font.Height + Sc(6);
            bottom.Height = Sc(24) + rowH * 4 + Sc(4);
            // 手柄连接状态：底部常驻一个小灯，绿灯=已连接，灰灯=未连接
            _padStatus = new Label { Text = "● 手柄未连接", AutoSize = true, ForeColor = Color.Gray, Margin = Padding.Empty };
            var padHost = new Panel { Dock = DockStyle.Right };
            padHost.Controls.Add(_padStatus);
            padHost.Width = Sc(10) + _padStatus.PreferredSize.Width + Sc(8);
            padHost.Layout += (s, e) =>
            {
                padHost.SuspendLayout();
                _padStatus.Location = new Point(Sc(6), Math.Max(0, (padHost.ClientSize.Height - _padStatus.Height) / 2));
                padHost.ResumeLayout();
            };
            bottom.Controls.Add(_recentSwitches);
            bottom.Controls.Add(recentLabel);
            bottom.Controls.Add(padHost);
            Controls.Add(bottom);
            // 并列模式下「编辑区 | 映射图」；单视图时由 TabControl 承载两个页面。
            _splitRight.Dock = DockStyle.Fill;
            _splitRight.FixedPanel = FixedPanel.Panel1;
            _splitRight.Panel1.Controls.Add(_configScroll);
            _splitRight.Panel2.Controls.Add(_visual);
            _viewTabs.Visible = false;
            _splitRight.Visible = true;
            // 并列模式：收起/展开映射图做成分隔条上的小把手，底栏那个按钮只留给单视图
            _btnSplitToggle = new Button
            {
                Text = "▶",
                FlatStyle = FlatStyle.Flat,
                Width = Sc(15),
                Height = Sc(52),
                TabStop = false,
                Margin = Padding.Empty,
                Cursor = Cursors.Hand,
                Font = new Font(Font.FontFamily, Math.Max(7f, Font.Size - 2f), FontStyle.Regular, GraphicsUnit.Point),
                BackColor = Color.FromArgb(0xED, 0xF0, 0xF4)
            };
            _btnSplitToggle.FlatAppearance.BorderSize = 0;
            _btnSplitToggle.FlatAppearance.MouseOverBackColor = Color.FromArgb(0xDB, 0xE2, 0xEA);
            var splitTip = new ToolTip();
            _btnSplitToggle.Click += (s, e) => ToggleMap();
            _btnSplitToggle.MouseEnter += (s, e) =>
                splitTip.SetToolTip(_btnSplitToggle, _splitRight.Panel2Collapsed ? "展开映射图" : "收起映射图");
            _rightHost.Controls.Add(_btnSplitToggle);
            _splitRight.SplitterMoved += (s, e) => PlaceSplitToggle();
            _splitRight.SizeChanged += (s, e) => PlaceSplitToggle();
            split.Panel2.Controls.Add(right);
            RefreshMappingSources();
            UpdatePauseUi();
            UpdateAutostartUi();

            // 映射图兼当手柄检测器：定时读一次手柄，按下的键/摇杆位置实时画出来
            _padTimer = new System.Windows.Forms.Timer { Interval = 33 };
            _padTimer.Tick += (s, e) => PollPadForVisual();
            _padTimer.Start();

            WireEvents();
        }

        private static bool IsDpadButton(string bn) => bn == "DUp" || bn == "DDown" || bn == "DLeft" || bn == "DRight";

        // 默认模板：按作者当前在用的「桌面」「全屏」两套配置固化下来，
        // 首次运行、以及「加全屏默认」时都从这里起步。
        internal static Mapping DefaultDesktopMap() => new Mapping
        {
            MoveKeys = "arrows",
            DpadMove = true,
            StickMove = false,
            AimWithRightStick = true,
            MouseStick = "left",
            LeftStick = "mouse",
            RightStick = "wheel",
            RelativeMouse = true,
            MouseSpeed = 1200,
            WheelStick = "right",
            WheelSpeed = 8,
            Deadzone = 0.22,
            KeyRepeat = false,
            A = "Enter", B = "Esc", X = "MouseLeft", Y = "Menu",
            LB = "None", RB = "None",
            LT = "MouseRight", RT = "MouseLeft",
            Start = "Esc", Back = "Tab", L3 = "None", Guide = "Alt+Tab",
            DUp = "WheelUp", DDown = "WheelDown", DLeft = "None", DRight = "None"
        };

        internal static Mapping DefaultFullscreenMap() => new Mapping
        {
            MoveKeys = "both",
            DpadMove = true,
            StickMove = true,
            AimWithRightStick = true,
            MouseStick = "right",
            RelativeMouse = true,
            MouseSpeed = 900,
            WheelStick = "none",
            WheelSpeed = 8,
            KeyRepeat = true,
            A = "Space", B = "Enter", X = "MouseLeft", Y = "E",
            LB = "WheelUp", RB = "WheelDown", LT = "LShift", RT = "MouseRight",
            Start = "Esc", Back = "Tab", L3 = "None", R3 = "None", Guide = "None",
            DUp = "None", DDown = "None", DLeft = "None", DRight = "None"
        };

        // 一行键位：输入框铺满，右边一个 ✋ 单独捕获按钮（不占额外行）
        private KeyTextBox AddKeyRow(TableLayoutPanel table, ref int row, string bn)
        {
            var tb = new KeyTextBox { Tag = bn, Dock = DockStyle.Fill };
            var cb = new Button
            {
                Text = "✋",
                Dock = DockStyle.Right,
                Width = Sc(26),
                TabStop = false,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Margin = Padding.Empty,
                BackColor = Color.FromArgb(0xF1, 0xF3, 0xF6),
                Font = new Font(Font.FontFamily, Math.Max(8f, Font.Size - 1f), FontStyle.Regular, GraphicsUnit.Point)
            };
            cb.FlatAppearance.BorderSize = 0;
            cb.FlatAppearance.MouseOverBackColor = Color.FromArgb(0xDB, 0xE2, 0xEA);
            var host = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Height = Sc(26) };
            host.Controls.Add(tb);
            host.Controls.Add(cb);
            AddRow(table, ref row, ButtonLabel(bn), host);

            _btnBoxes[bn] = tb;
            _captureBtns[bn] = cb;
            _schemeControls[bn + "#cap"] = cb;   // 框被禁用时按钮跟着禁用
            _keyOrder.Add(tb);
            cb.Click += (s, e) => ToggleBoxCapture(tb);
            // 框失去焦点就把这个按钮弹起来；点按钮本身会把焦点还给框，所以延后一拍确认
            tb.LostFocus += (s, e) =>
            {
                if (_armedBox != tb) return;
                BeginInvoke(new Action(() =>
                {
                    if (_armedBox == tb && !tb.Focused && !tb.IsDisposed) DisarmBox(tb);
                }));
            };
            return tb;
        }

        private static bool AnyDpadButtonSet(Mapping map)
        {
            foreach (var id in new[] { "DUp", "DDown", "DLeft", "DRight" })
            {
                string v = map.GetButton(id);
                if (!string.IsNullOrEmpty(v) && !string.Equals(v, "None", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static string ButtonLabel(string bn)
        {
            switch (bn)
            {
                case "L3": return "按键 L3（左摇杆按下）";
                case "R3": return "按键 R3（右摇杆按下）";
                case "Guide": return "按键 Guide（Xbox 键）";
                case "LB": return "按键 LB（左肩键）";
                case "RB": return "按键 RB（右肩键）";
                case "LT": return "按键 LT（左扳机）";
                case "RT": return "按键 RT（右扳机）";
                case "DUp": return "按键 DUp（十字键上）";
                case "DDown": return "按键 DDown（十字键下）";
                case "DLeft": return "按键 DLeft（十字键左）";
                case "DRight": return "按键 DRight（十字键右）";
                case "Start": return "按键 Start（菜单）";
                case "Back": return "按键 Back（视图）";
                default: return "按键 " + bn;
            }
        }

        private void AddRow(TableLayoutPanel t, ref int row, string label, Control c)
        {
            t.RowCount = row + 1;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var l = new Label { Text = label, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Anchor = AnchorStyles.Left, Padding = new Padding(0, Sc(6), Sc(10), 0) };
            t.Controls.Add(l, 0, row);
            c.Margin = new Padding(0, Sc(3), 0, Sc(3));
            // 输入框铺满整格：高 DPI 下固定宽度会超出列宽，被面板边缘裁掉
            if (c is TextBox || c is ComboBox || c is SliderBox || c is Panel) c.Dock = DockStyle.Fill;
            else c.Anchor = AnchorStyles.Left;
            t.Controls.Add(c, 1, row);
            row++;
        }

        // 方案字段按是否不注入、是否跟随来源统一启用/禁用；来源选择本身始终可用。
        private bool CanEditMapping()
        {
            int i = SelectedIndex;
            // 桌面配置同样可以改按键；只有「不注入」或正在跟随来源时才锁定
            return i >= 0 && !_profiles[i].NoInject
                && string.IsNullOrEmpty(_profiles[i].MappingSource);
        }

        private void SetMappingControlsEnabled(bool on)
        {
            foreach (var c in _schemeControls.Values) c.Enabled = on;
        }

        private void UpdateMappingControlsEnabled()
        {
            int i = SelectedIndex;
            bool canEdit = CanEditMapping();
            SetMappingControlsEnabled(canEdit);
            UpdateDpadMoveUi();
            UpdateStickUi();
            _cmbMappingSource.Enabled = i >= 0;
            _lblMappingSource.Enabled = i >= 0;
            _lblMappingSource.Text = i >= 0 && !string.IsNullOrEmpty(_profiles[i].MappingSource)
                ? "实时跟随：" + _profiles[i].MappingSource + "（方案控件已锁定）"
                : "实时跟随";
            _chkCaptureMode.Enabled = canEdit;
            if (!canEdit && _chkCaptureMode.Checked) _chkCaptureMode.Checked = false;
        }

        private static readonly string[] RoleValues = { StickRoles.None, StickRoles.Mouse, StickRoles.Wheel, StickRoles.Wasd, StickRoles.Arrows, StickRoles.Both };
        private static string RoleValue(int index) => index >= 0 && index < RoleValues.Length ? RoleValues[index] : StickRoles.None;
        private static int RoleIndex(string role)
        {
            int i = Array.IndexOf(RoleValues, StickRoles.Normalize(role));
            return i < 0 ? 0 : i;
        }

        // 摇杆作用互斥：同为鼠标或同为滚轮时，后选的那根生效，另一根回到「无」
        private void ApplyStickRole(bool left, int index)
        {
            if (SelectedIndex < 0) return;
            var map = _profiles[SelectedIndex].Map;
            string l = StickRoles.Of(map, true);
            string r = StickRoles.Of(map, false);
            if (left) l = RoleValue(index); else r = RoleValue(index);
            if ((l == StickRoles.Mouse && r == StickRoles.Mouse) || (l == StickRoles.Wheel && r == StickRoles.Wheel))
            {
                if (left) r = StickRoles.None; else l = StickRoles.None;
            }
            map.LeftStick = l;
            map.RightStick = r;
            StickRoles.SyncLegacy(map);
            Save();
            LoadSelected();
        }

        private void UpdateStickUi()
        {
            if (SelectedIndex < 0) return;
            var map = _profiles[SelectedIndex].Map;
            bool mouse = StickRoles.Of(map, true) == StickRoles.Mouse || StickRoles.Of(map, false) == StickRoles.Mouse;
            bool wheel = StickRoles.Of(map, true) == StickRoles.Wheel || StickRoles.Of(map, false) == StickRoles.Wheel;
            bool canEdit = CanEditMapping();
            _cmbMouseMode.Enabled = canEdit && mouse;
            _slMouseSpeed.Enabled = canEdit && mouse;
            _slWheelSpeed.Enabled = canEdit && wheel;
        }

        private void UpdateDpadMoveUi()
        {
            bool custom = _cmbDpad != null && _cmbDpad.SelectedIndex == 4;
            bool canEdit = CanEditMapping();
            foreach (var id in new[] { "DUp", "DDown", "DLeft", "DRight" })
            {
                if (_btnBoxes.TryGetValue(id, out var tb)) tb.Enabled = canEdit && custom;
                if (_captureBtns.TryGetValue(id, out var cb)) cb.Enabled = canEdit && custom;
            }
        }

        private void RefreshMappingSources()
        {
            string selected = _cmbMappingSource.SelectedItem as string;
            _loading = true;
            _cmbMappingSource.Items.Clear();
            _cmbMappingSource.Items.Add("（独立方案）");
            int target = SelectedIndex;
            for (int i = 0; i < _profiles.Count; i++)
            {
                var p = _profiles[i];
                if (i == target || !string.IsNullOrEmpty(p.MappingSource)) continue;
                if (_cmbMappingSource.Items.Contains(p.Name)) continue;
                _cmbMappingSource.Items.Add(p.Name);
            }
            if (selected != null && _cmbMappingSource.Items.Contains(selected)) _cmbMappingSource.SelectedItem = selected;
            else _cmbMappingSource.SelectedIndex = 0;
            _loading = false;
        }

        private void WireEvents()
        {
            _cmbLayout.SelectedIndexChanged += (s, e) => ApplyLayoutMode();
            _txtName.TextChanged += (s, e) =>
            {
                if (_loading || SelectedIndex < 0) return;
                string oldName = _profiles[SelectedIndex].Name;
                string newName = _txtName.Text;
                if (string.IsNullOrWhiteSpace(newName))
                {
                    _loading = true;
                    _txtName.Text = oldName;
                    _loading = false;
                    return;
                }
                _profiles[SelectedIndex].Name = newName;
                bool isIndependent = string.IsNullOrEmpty(_profiles[SelectedIndex].MappingSource);
                if (isIndependent)
                {
                    foreach (var p in _profiles)
                        if (string.Equals(p.MappingSource, oldName, StringComparison.OrdinalIgnoreCase)) p.MappingSource = newName;
                }
                Save();
                RefreshMappingSources();
                UpdateMappingControlsEnabled();
            };
            _txtProcess.TextChanged += (s, e) => { if (_loading) return; if (SelectedIndex >= 0) { _profiles[SelectedIndex].ProcessName = _txtProcess.Text; Save(); UpdateLaunchButton(); } };
            _txtWindowTitle.TextChanged += (s, e) => { if (_loading) return; if (SelectedIndex >= 0) { _profiles[SelectedIndex].WindowTitle = _txtWindowTitle.Text; Save(); } };
            _cmbMatchMode.SelectedIndexChanged += (s, e) =>
            {
                if (_loading) return;
                if (SelectedIndex < 0) return;
                var p = _profiles[SelectedIndex];
                bool wasIndependent = string.IsNullOrEmpty(p.MappingSource);
                p.MatchMode = ModeFromIndex(_cmbMatchMode.SelectedIndex);
                if (string.Equals(p.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase))
                {
                    p.MappingSource = "";
                    _cmbMappingSource.SelectedItem = "（独立方案）";
                }
                else if (!wasIndependent)
                {
                    var desktop = _profiles.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
                    if (desktop != null) p.MappingSource = desktop.Name;
                }
                UpdateMatchModeUi(p.MatchMode);
                RefreshMappingSources();
                UpdateMappingControlsEnabled();
                // 切成桌面/全屏后要挪到列表顶部；按对象重新选中，避免索引错位选到别的配置
                NormalizeProfileOrder();
                RefreshListKeeping(p);
                Save();
            };
            _chkEnabled.CheckedChanged += (s, e) => { if (_loading) return; if (SelectedIndex >= 0) { _profiles[SelectedIndex].Enabled = _chkEnabled.Checked; Save(); } };
            _chkNoInject.CheckedChanged += (s, e) =>
            {
                if (_loading) return;
                if (SelectedIndex < 0) return;
                _profiles[SelectedIndex].NoInject = _chkNoInject.Checked;
                UpdateMappingControlsEnabled();
                Save();
            };
            foreach (var kv in _btnBoxes)
            {
                var bn = kv.Key;
                kv.Value.TextChanged += (s, e) => { if (_loading) return; if (SelectedIndex >= 0 && CanEditMapping()) { _profiles[SelectedIndex].Map.SetButton(bn, kv.Value.Text); Save(); } };
                kv.Value.KeyDown += OnMappingKeyDown;
                kv.Value.KeyUp += OnMappingKeyUp;
                kv.Value.LostFocus += (s, e) =>
                {
                    // 焦点在键位框之间移动不能取消捕获（「捕获一个」要挨个跳）；
                    // 真点到别的控件去了才收掉
                    if (!_chkCaptureMode.Checked || _armedBox != null) return;
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed || !_chkCaptureMode.Checked) return;
                        foreach (var b in _keyOrder)
                            if (b.Focused) return;
                        CancelCapture();
                    }));
                };
            }
            _cmbMappingSource.SelectedIndexChanged += (s, e) =>
            {
                if (_loading || SelectedIndex < 0) return;
                var p = _profiles[SelectedIndex];
                string source = _cmbMappingSource.SelectedItem as string;
                string next = string.Equals(source, "（独立方案）", StringComparison.Ordinal) ? "" : (source ?? "");
                if (string.Equals(p.MappingSource ?? "", next, StringComparison.OrdinalIgnoreCase)) return;
                if (next.Length > 0 && string.IsNullOrEmpty(p.MappingSource))
                    p.Map = ProfileMapping.EffectiveMap(p, _profiles).Clone();
                p.MappingSource = next;
                Save();
                LoadSelected();
            };
            _slDeadzone.ValueChanged += (s, e) => { if (_loading || !CanEditMapping() || SelectedIndex < 0) return; _profiles[SelectedIndex].Map.Deadzone = _slDeadzone.Value; Save(); };
            _txtPauseCombo.TextChanged += (s, e) =>
            {
                UpdatePauseComboHint();
                if (_loading || !CanEditMapping() || SelectedIndex < 0) return;
                _profiles[SelectedIndex].Map.PauseCombo = _txtPauseCombo.Text.Trim();
                Save();
            };
            _cmbLeftStick.SelectedIndexChanged += (s, e) => { if (_loading || !CanEditMapping()) return; ApplyStickRole(true, _cmbLeftStick.SelectedIndex); };
            _cmbRightStick.SelectedIndexChanged += (s, e) => { if (_loading || !CanEditMapping()) return; ApplyStickRole(false, _cmbRightStick.SelectedIndex); };
            _cmbDpad.SelectedIndexChanged += (s, e) =>
            {
                if (_loading || !CanEditMapping()) return;
                if (SelectedIndex < 0) return;
                var map = _profiles[SelectedIndex].Map;
                switch (_cmbDpad.SelectedIndex)
                {
                    case 1: map.DpadMove = true; map.MoveKeys = "wasd"; break;
                    case 2: map.DpadMove = true; map.MoveKeys = "arrows"; break;
                    case 3: map.DpadMove = true; map.MoveKeys = "both"; break;
                    default: map.DpadMove = false; break; // 无 / 自定义
                }
                Save();
                UpdateDpadMoveUi();
            };
            _cmbMouseMode.SelectedIndexChanged += (s, e) => { if (_loading || !CanEditMapping()) return; if (SelectedIndex >= 0) { _profiles[SelectedIndex].Map.RelativeMouse = _cmbMouseMode.SelectedIndex == 0; Save(); } };
            _slMouseSpeed.ValueChanged += (s, e) => { if (_loading || !CanEditMapping() || SelectedIndex < 0) return; _profiles[SelectedIndex].Map.MouseSpeed = _slMouseSpeed.Value; Save(); };
            _slWheelSpeed.ValueChanged += (s, e) => { if (_loading || !CanEditMapping() || SelectedIndex < 0) return; _profiles[SelectedIndex].Map.WheelSpeed = _slWheelSpeed.Value; Save(); };
            _chkCaptureMode.CheckedChanged += (s, e) =>
            {
                if (_chkCaptureMode.Checked)
                {
                    _captureTarget = null;
                    InstallMouseCaptureHook();
                    _chkCaptureMode.Text = "捕获中：按一个自动跳到下一个（Esc 退出）";
                }
                else CancelCapture();
            };
            foreach (var tb in _btnBoxes.Values)
                tb.Enter += (s, e) => { if (_chkCaptureMode.Checked && CanEditMapping()) { _captureTarget = tb; } };
            _chkCaptureMode.Text = "捕获一个";
        }

        private void ApplyLayoutMode()
        {
            bool single = _cmbLayout.SelectedIndex == 1;
            if (single)
            {
                if (_mapCollapsed)
                {
                    // 单视图不显示并列分栏，但回到并列时映射图还得有位置，先把收起时减掉的宽度还回来
                    MinimumSize = new Size(Sc(820), Sc(420));
                    Width += _mapWidthBeforeCollapse;
                    _splitRight.Panel2Collapsed = false;
                    _mapCollapsed = false;
                }
                _splitRight.Panel1.Controls.Remove(_configScroll);
                _splitRight.Panel2.Controls.Remove(_visual);
                _configTab.Controls.Add(_configScroll);
                _mapTab.Controls.Add(_visual);
                _rightHost.Controls.Add(_viewTabs);
                _viewTabs.SelectedIndex = 0;
                _viewTabs.Visible = true;
                _splitRight.Visible = false;
            }
            else
            {
                _configTab.Controls.Remove(_configScroll);
                _mapTab.Controls.Remove(_visual);
                _viewTabs.Visible = false;
                _rightHost.Controls.Remove(_viewTabs);
                _splitRight.Panel1.Controls.Add(_configScroll);
                _splitRight.Panel2.Controls.Add(_visual);
                _splitRight.Visible = true;
            }
            ApplyWidthForLayout(single);
            if (!single && !_mapCollapsed && _splitRight.Width > Sc(200))
                SetSplit(_splitRight, Sc(300), Sc(260), (int)(_splitRight.Width * 0.52f));
            PlaceSplitToggle();
        }

        // 单视图只显示一侧内容，窗口可以明显收窄，最小宽度也比并列视图小；
        // 切回并列时恢复原来的宽度，避免把映射图挤没。
        private void ApplyWidthForLayout(bool single)
        {
            var wa = Screen.FromControl(this).WorkingArea;
            if (single)
            {
                if (!_singleWidthSaved)
                {
                    _widthBeforeSingle = Width;
                    _singleWidthSaved = true;
                }
                MinimumSize = new Size(Sc(600), Sc(420));
                // 主分栏右半的最小宽度要一起放开，否则窗口缩到 600 时 SplitContainer 会把宽度顶回去
                SetSplit(_split, Sc(180), Sc(360), _split.SplitterDistance);
                // 单视图只放一侧内容，明显窄于默认并列窗口，切换时才有「换视图」的观感
                int target = Math.Max(MinimumSize.Width, Sc(750));
                target = Math.Min(target, Math.Max(MinimumSize.Width, wa.Width - Sc(40)));
                target = Math.Min(target, Math.Max(MinimumSize.Width, _widthBeforeSingle));
                if (Width > target) Width = target;
                Log("width single: form=" + Width + " min=" + MinimumSize.Width
                    + " left=" + _split.Panel1.Width + " right=" + _split.Panel2.Width);
            }
            else
            {
                MinimumSize = new Size(Sc(820), Sc(420));
                SetSplit(_split, Sc(240), Sc(500), _split.SplitterDistance);
                if (_singleWidthSaved)
                {
                    _singleWidthSaved = false;
                    int restored = Math.Max(MinimumSize.Width, _widthBeforeSingle);
                    if (Width < restored) Width = restored;
                }
                Log("width split: form=" + Width + " min=" + MinimumSize.Width);
            }
        }

        // 自检用：切换视图后同步跑完布局，让 --layout-test 能读到真实宽度
        internal void SetLayoutModeForTest(int index)
        {
            if (index < 0 || index > 1) throw new ArgumentOutOfRangeException(nameof(index));
            _cmbLayout.SelectedIndex = index;
            Application.DoEvents();
        }

        // 自检用：切换选中行并读删除按钮状态
        internal int ProfileCountForTest => _profiles.Count;
        internal string ProfileNameForTest(int i) => i >= 0 && i < _profiles.Count ? _profiles[i].Name : "";
        internal bool DeleteEnabledForTest => _btnDelete.Enabled;
        // 最小化启动自检：窗口状态 + 首次布局有没有在还原后补上
        internal string MinimizeStateForTest => "state=" + WindowState + " taskbar=" + ShowInTaskbar + " visible=" + Visible;
        internal bool LayoutDoneForTest => _layoutDone;
        internal string PauseLightForTest => _pauseLight.ForeColor.Name;
        internal bool PauseCheckedForTest => _chkGlobalPause.Checked;

        // 自检用：写一个按键框 → 触发 TextChanged 保存 → 再从磁盘读回，验证编辑链路
        internal bool MappingFieldEnabledForTest(string button) => _btnBoxes[button].Enabled;
        internal string MappingTextForTest(string button) => _btnBoxes[button].Text;
        internal void SetMappingTextForTest(string button, string text)
        {
            _btnBoxes[button].Text = text;
            Application.DoEvents();
        }
        internal string SavedDesktopAForTest()
        {
            var list = ProfilesStore.Load(_storePath);
            var d = list.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
            return d?.Map?.A;
        }
        internal void SetWheelStickForTest(int index)
        {
            // 沿用旧测试入口：2 = 右摇杆选「滚轮」，其他 = 右摇杆「无」
            _cmbRightStick.SelectedIndex = index == 2 ? 2 : 0;
            Application.DoEvents();
        }
        internal string SavedWheelForTest()
        {
            var list = ProfilesStore.Load(_storePath);
            var d = list.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
            return d == null ? "none" : d.Map.WheelStick + "/" + d.Map.WheelSpeed + "/repeat=" + d.Map.KeyRepeat;
        }
        internal bool AutostartEnabledForTest => IsAutostartEnabled();
        internal void SetAutostartForTest(bool on)
        {
            ApplyAutostart(on, false);
            Application.DoEvents();
        }
        internal string PadStatusTextForTest => _padStatus == null ? "" : _padStatus.Text;
        internal string AutostartErrorForTest => _autostartError;
        internal bool DpadFieldEnabledForTest(string button) => _btnBoxes[button].Enabled;
        internal void SetCaptureModeForTest(bool on)
        {
            _chkCaptureMode.Checked = on;
            Application.DoEvents();
        }
        internal bool MouseHookInstalledForTest => _mouseHook != IntPtr.Zero;
        internal string StickRolesForTest()
        {
            if (SelectedIndex < 0) return "";
            var map = _profiles[SelectedIndex].Map;
            return StickRoles.Of(map, true) + "/" + StickRoles.Of(map, false);
        }
        internal void ScrollConfigToBottomForTest()
        {
            if (_configScroll != null && _configTable != null)
                _configScroll.AutoScrollPosition = new Point(0, _configTable.Bottom);
            Application.DoEvents();
        }
        internal void SetDpadMoveForTest(bool on)
        {
            _cmbDpad.SelectedIndex = on ? 1 : 4;
            Application.DoEvents();
        }
        internal void SetPausedForTest(bool paused)
        {
            _chkGlobalPause.Checked = paused;
            Application.DoEvents();
        }
        internal void SelectProfileForTest(int index)        {
            if (index < 0 || index >= _profiles.Count) throw new ArgumentOutOfRangeException(nameof(index));
            SelectedIndex = index;
            Application.DoEvents();
        }
        internal KeyTextBox KeyBoxForTest(string button) => _btnBoxes.TryGetValue(button, out var tb) ? tb as KeyTextBox : null;

        // 自检用：单独捕获按钮 / 「捕获一个」的自动跳框
        internal int CaptureButtonCountForTest => _captureBtns.Count;
        internal int BoxCountForTest => _btnBoxes.Count;
        internal void ClickCaptureButtonForTest(string button)
        {
            if (_captureBtns.TryGetValue(button, out var cb)) cb.PerformClick();
            Application.DoEvents();
        }
        internal string CaptureStateForTest()
        {
            string armed = _armedBox == null ? "-" : (_armedBox.Tag as string ?? "?");
            string focused = "-";
            foreach (var kv in _keyOrder)
                if (kv.Focused) { focused = kv.Tag as string ?? "?"; break; }
            return "armed=" + armed + " focused=" + focused
                + " global=" + _chkCaptureMode.Checked + " text='" + _chkCaptureMode.Text + "'";
        }

        // 截图用：映射图控件在窗口客户区里的位置（用来单独裁一张映射图配图）
        internal System.Drawing.Rectangle MapBoundsInClient
        {
            get
            {
                if (_visual == null || _visual.IsDisposed || !_visual.Visible)
                    return System.Drawing.Rectangle.Empty;
                var scr = _visual.RectangleToScreen(_visual.ClientRectangle);
                return RectangleToClient(scr);
            }
        }

        // 自检用：塞几条假的切换记录，看「时间/变化/窗口」三列和【】截断效果
        internal void FeedHistoryForTest(params string[] lines)
        {
            foreach (var s in lines) AppendLog(s);
            Application.DoEvents();
        }

        internal string SlidersForTest =>
            "deadzone=" + _slDeadzone.Value.ToString("0.##") + " mouse=" + _slMouseSpeed.Value + " wheel=" + _slWheelSpeed.Value;
        internal void DragSliderForTest(string which, double v)
        {
            if (which == "deadzone") _slDeadzone.SetBarForTest(v);
            else if (which == "mouse") _slMouseSpeed.SetBarForTest(v);
            else if (which == "wheel") _slWheelSpeed.SetBarForTest(v);
            Application.DoEvents();
        }
        internal void TypeSliderForTest(string which, string text)
        {
            if (which == "deadzone") _slDeadzone.TypeForTest(text);
            else if (which == "mouse") _slMouseSpeed.TypeForTest(text);
            else if (which == "wheel") _slWheelSpeed.TypeForTest(text);
            Application.DoEvents();
        }
        // 从磁盘重读桌面配置的三个数值，确认滑块真的写进去了
        internal string SavedSliderValuesForTest()
        {
            var list = ProfilesStore.Load(_storePath);
            var d = list.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
            if (d == null) return "no-desktop";
            return "deadzone=" + d.Map.Deadzone.ToString("0.##") + " mouse=" + d.Map.MouseSpeed + " wheel=" + d.Map.WheelSpeed;
        }
        internal string SplitToggleForTest => _btnSplitToggle == null ? "null"
            : "visible=" + _btnSplitToggle.Visible + " text=" + _btnSplitToggle.Text
              + " bounds=" + _btnSplitToggle.Bounds + " mapCollapsed=" + _splitRight.Panel2Collapsed
              + " form=" + Width + " split=" + _splitRight.Width + " dist=" + _splitRight.SplitterDistance;
        internal void ClickSplitToggleForTest()
        {
            if (_btnSplitToggle != null) _btnSplitToggle.PerformClick();
            Application.DoEvents();
            // 收起/展开会改窗口宽度，布局要等下一次消息循环才落地
            System.Threading.Thread.Sleep(80);
            Application.DoEvents();
        }

        // 自检用：模拟用户拖动列头改列宽
        internal void DragRecentColumnForTest(int index, int width)
        {
            if (_recentSwitches.Columns.Count > index) _recentSwitches.Columns[index].Width = width;
            Application.DoEvents();
        }

        internal void SetMatchModeForTest(int index)
        {
            _cmbMatchMode.SelectedIndex = index;
            Application.DoEvents();
        }
        internal string MatchModeUiForTest
        {
            get
            {
                if (SelectedIndex < 0) return "no-selection";
                var p = _profiles[SelectedIndex];
                return "mode=" + p.MatchMode + " items=" + _cmbMatchMode.Items.Count
                    + " processEnabled=" + _txtProcess.Enabled + " titleEnabled=" + _txtWindowTitle.Enabled
                    + " pickEnabled=" + (_btnPickWindow != null && _btnPickWindow.Enabled);
            }
        }

        internal string ProcRowForTest => "row=" + (_txtProcess.Parent == null ? -1 : _txtProcess.Parent.Width)
            + " txt=" + _txtProcess.Bounds
            + " btn=" + (_btnPickWindow == null ? "null" : _btnPickWindow.Bounds.ToString() + " vis=" + _btnPickWindow.Visible + " en=" + _btnPickWindow.Enabled);

        // 启动按钮：可见 / 可点 / 记住的路径（自检读状态用，不真的开进程）
        internal string LaunchButtonForTest => _btnLaunch == null ? "null"
            : "visible=" + _btnLaunch.Visible + " enabled=" + _btnLaunch.Enabled + " text=" + _btnLaunch.Text
              + " bounds=" + _btnLaunch.Bounds
              + " shown='" + (_txtExePath == null ? "" : _txtExePath.Text) + "'"
              + " path='" + (SelectedIndex >= 0 && SelectedIndex < _profiles.Count ? (_profiles[SelectedIndex].ExePath ?? "") : "") + "'";
        internal string LaunchNowForTest() { int pid = OnLaunchApp(); return "pid=" + pid + " " + LaunchButtonForTest; }
        internal string RecentLayoutForTest => RecentLayoutText();
        private string RecentLayoutText()
        {
            int hdr = 0;
            IntPtr h = SendMessage(_recentSwitches.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero);
            if (h != IntPtr.Zero && Native.GetWindowRect(h, out var rc)) hdr = rc.Bottom - rc.Top;
            int bar = _bottomBar == null ? -1 : _bottomBar.Height;
            int rowH = RecentRowHeight();
            int rows = rowH > 0 ? Math.Max(0, (_recentSwitches.ClientSize.Height - hdr) / rowH) : 0;
            return "bar=" + bar + " list=" + _recentSwitches.Height + "w=" + _recentSwitches.Width
                + " header=" + hdr + " rowH=" + rowH + " rows=" + rows
                + " cols=" + _recentSwitches.Columns[0].Width + "/" + _recentSwitches.Columns[1].Width
                + "/" + _recentSwitches.Columns[2].Width;
        }


        // 键位说明：独立窗口 + 只读文本框，内容可以选中复制（MessageBox 复制不了）
        private const string KeyHelpText =
            "特殊动作（直接填在按键框里）\r\n" +
            "  SetEnable / SetDisable / TriggerEnable\r\n" +
            "  启用、禁用（禁用 = 手柄透传）或切换当前配置\r\n" +
            "  TogglePause（也可写 暂停）\r\n" +
            "  一键停掉 / 恢复全部映射注入，等同顶栏「全局暂停注入」；\r\n" +
            "  暂停期间仍能读手柄，所以这个键也能把注入按回来\r\n" +
            "  Pass / 透传   这个按钮不注入任何键，手柄原样给游戏（留空或 None 效果一样）\r\n" +
            "\r\n" +
            "鼠标动作\r\n" +
            "  MouseLeft / MouseRight / MouseMiddle（中键）\r\n" +
            "  MouseX1（后退）/ MouseX2（前进）\r\n" +
            "  WheelUp / WheelDown\r\n" +
            "\r\n" +
            "组合与节奏\r\n" +
            "  A+B              同时按（松开逆序）\r\n" +
            "  [seq]A+B         顺序按：按住 A、点按 B\r\n" +
            "  A(pulse:0)       按住 A 时长按连发\r\n" +
            "  A+B(pulse:3,2s)  按住 A，每 2 秒点按 B，共 3 次\r\n" +
            "\r\n" +
            "键名\r\n" +
            "  A-Z / 0-9 / Esc / Tab / Enter / Space / Backspace / Menu\r\n" +
            "  Up / Down / ArrowLeft / ArrowRight\r\n" +
            "  Num0-9 / NumDot / NumDiv / NumMul / NumSub / NumAdd / NumLock\r\n" +
            "  Menu = 右侧「菜单键」（右 Ctrl 右边，弹出右键菜单的那个键）\r\n" +
            "\r\n" +
            "捕获\r\n" +
            "  键位框右边的 ✋：只捕获这一个框，点到别处会自动弹起\r\n" +
            "  顶部「捕获一个」：填完一个键，松开后自动跳到下一个框\r\n" +
            "  捕获时中键 / 侧键也能直接写入\r\n";

        private void ShowKeyHelp()
        {
            using (var f = new Form
            {
                Text = "键位说明",
                Width = Sc(600),
                Height = Sc(560),
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                ShowIcon = false
            })
            {
                var tb = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    WordWrap = false,
                    ScrollBars = ScrollBars.Both,
                    Dock = DockStyle.Fill,
                    Font = new Font("Microsoft YaHei UI", 9f),
                    Text = KeyHelpText
                };
                var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
                var close = new Button { Text = "关闭", Dock = DockStyle.Right, Width = Sc(96), DialogResult = DialogResult.OK };
                var copy = new Button { Text = "复制全部", Dock = DockStyle.Right, Width = Sc(96) };
                copy.Click += (s, e) =>
                {
                    try { Clipboard.SetText(tb.Text); } catch { }
                };
                bar.Controls.Add(close);
                bar.Controls.Add(copy);
                f.Controls.Add(tb);
                f.Controls.Add(bar);
                f.AcceptButton = close;
                f.CancelButton = close;
                f.ShowDialog(this);
            }
        }

        // ---- 捕获：两种入口 ----        // 1) 每个键位框右边的 ✋：只截这一个框，框失焦就弹起；
        // 2) 顶部「捕获一个」：填完一个键，松开后自动跳到下一个框，一直走到底。
        private bool IsCapturing(TextBox tb) => tb != null && (_chkCaptureMode.Checked || tb == _armedBox);

        private void ToggleBoxCapture(KeyTextBox tb)
        {
            if (tb == null || tb.IsDisposed) return;
            if (_armedBox == tb) { DisarmBox(tb); return; }
            if (!CanEditMapping()) return;
            if (_armedBox != null) DisarmBox(_armedBox);
            _armedBox = tb;
            if (_captureBtns.TryGetValue(tb.Tag as string ?? "", out var cb))
            {
                cb.BackColor = Color.FromArgb(0xC8, 0xE0, 0xC8);
                cb.FlatAppearance.MouseOverBackColor = Color.FromArgb(0xC8, 0xE0, 0xC8);
            }
            _captureTarget = tb;
            tb.Focus();
            tb.SelectionStart = tb.TextLength;
        }

        private void DisarmBox(KeyTextBox tb)
        {
            if (_armedBox != tb) return;
            _armedBox = null;
            _captureTarget = null;
            if (tb != null && _captureBtns.TryGetValue(tb.Tag as string ?? "", out var cb))
            {
                cb.BackColor = Color.FromArgb(0xF1, 0xF3, 0xF6);
                cb.FlatAppearance.MouseOverBackColor = Color.FromArgb(0xDB, 0xE2, 0xEA);
            }
        }

        // 「捕获一个」填完一个键后，跳到下一个键位框继续（到底就停）
        private void AdvanceToNextBox(KeyTextBox from)
        {
            int i = from == null ? -1 : _keyOrder.IndexOf(from);
            if (i < 0 || i + 1 >= _keyOrder.Count)
            {
                SetCaptureMode(false);
                return;
            }
            var next = _keyOrder[i + 1];
            _captureTarget = next;
            next.Focus();
            next.SelectionStart = next.TextLength;
        }

        private void SetCaptureMode(bool on)
        {
            _chkCaptureMode.Checked = on;
            if (!on)
            {
                _captureTarget = null;
                _advanceFrom = null;
                _advanceKey = Keys.None;
            }
        }

        private void OnMappingKeyDown(object sender, KeyEventArgs e)
        {
            var tb = sender as TextBox;
            if (!IsCapturing(tb) || !CanEditMapping()) return;

            // 退格/删除在捕获模式下先当普通编辑用：框里有字就删字。
            // 框已经空了再按退格，不直接填值，而是在候选里给出「Backspace」让用户自己确认。
            if (e.KeyCode == Keys.Back)
            {
                if (tb.Text.Length == 0)
                {
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                    KeyTextBox.ShowChoices(tb as KeyTextBox, "Backspace");
                }
                return;
            }
            if (e.KeyCode == Keys.Delete) return;

            e.SuppressKeyPress = true;
            e.Handled = true;
            _captureTarget = tb;
            Keys modifier = ModifierFlag(e.KeyCode);
            if (modifier != Keys.None)
            {
                _capturePressedModifiers |= modifier;
                _captureModifiers = _capturePressedModifiers;
                StartModifierCaptureTimer();
                return;
            }
            if (e.KeyCode == Keys.Escape)
            {
                CancelCapture();
                return;
            }
            _captureModifiers = _capturePressedModifiers | (e.Modifiers & (Keys.Control | Keys.Shift | Keys.Alt));
            string key = KeyName(e.KeyCode);
            if (!string.IsNullOrEmpty(key))
            {
                string chord = ModifierNames(_captureModifiers);
                if (chord.Length > 0) chord += "+";
                _captureTimer?.Stop();
                _captureTarget = null;
                _capturePressedModifiers = Keys.None;
                tb.Text = chord + key;
                _chkCaptureMode.Text = "捕获一个";
                if (_chkCaptureMode.Checked)
                {
                    // 全局模式：记住这一框和按下的键，松开后跳到下一个
                    _advanceFrom = tb as KeyTextBox;
                    _advanceKey = e.KeyCode;
                }
                else DisarmBox(tb as KeyTextBox);
            }
        }

        private void OnMappingKeyUp(object sender, KeyEventArgs e)
        {
            if (_advanceFrom != null && e.KeyCode == _advanceKey)
            {
                var from = _advanceFrom;
                _advanceFrom = null;
                _advanceKey = Keys.None;
                AdvanceToNextBox(from);
                return;
            }
            if (!_chkCaptureMode.Checked || _captureTarget == null) return;
            Keys modifier = ModifierFlag(e.KeyCode);
            if (modifier != Keys.None)
            {
                _capturePressedModifiers &= ~modifier;
                Keys physical = Control.ModifierKeys & (Keys.Control | Keys.Shift | Keys.Alt);
                _captureModifiers = _capturePressedModifiers | physical;
                if (_captureModifiers != Keys.None) StartModifierCaptureTimer();
            }
        }

        private void StartModifierCaptureTimer()
        {
            if (_captureTimer == null)
            {
                _captureTimer = new System.Windows.Forms.Timer { Interval = 700 };
                _captureTimer.Tick += (s, args) =>
                {
                    _captureTimer.Stop();
                    if (_captureTarget == null || !_chkCaptureMode.Checked) return;
                    TextBox target = _captureTarget;
                    string chord = ModifierNames(_captureModifiers);
                    if (chord.Length > 0)
                    {
                        _captureTarget = null;
                        _capturePressedModifiers = Keys.None;
                        target.Text = chord;
                        _chkCaptureMode.Text = "捕获一个";
                    }
                };
            }
            _captureTimer.Stop();
            _captureTimer.Start();
        }

        private static Keys ModifierFlag(Keys key)
        {
            switch (key)
            {
                case Keys.ControlKey:
                case Keys.LControlKey:
                case Keys.RControlKey: return Keys.Control;
                case Keys.ShiftKey:
                case Keys.LShiftKey:
                case Keys.RShiftKey: return Keys.Shift;
                case Keys.Menu:
                case Keys.LMenu:
                case Keys.RMenu: return Keys.Alt;
                default: return Keys.None;
            }
        }

        private static string ModifierNames(Keys modifiers)
        {
            var parts = new List<string>();
            if ((modifiers & Keys.Control) != 0) parts.Add("Ctrl");
            if ((modifiers & Keys.Alt) != 0) parts.Add("Alt");
            if ((modifiers & Keys.Shift) != 0) parts.Add("Shift");
            return string.Join("+", parts);
        }

        private static string KeyName(Keys key)
        {
            if (key >= Keys.A && key <= Keys.Z) return key.ToString();
            if (key >= Keys.D0 && key <= Keys.D9) return ((int)key - (int)Keys.D0).ToString();
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9) return "Num" + ((int)key - (int)Keys.NumPad0);
            switch (key)
            {
                case Keys.Decimal: return "NumDot";
                case Keys.Divide: return "NumDiv";
                case Keys.Multiply: return "NumMul";
                case Keys.Subtract: return "NumSub";
                case Keys.Add: return "NumAdd";
            }
            switch (key)
            {
                case Keys.Space: return "Space";
                case Keys.Enter: return "Enter";
                case Keys.Tab: return "Tab";
                case Keys.Back: return "Backspace";
                case Keys.Apps: return "Menu";
                case Keys.Escape: return "Esc";
                default: return null;
            }
        }

        private void InstallMouseCaptureHook()
        {
            if (_mouseHook != IntPtr.Zero) return;
            try
            {
                _mouseHookProc = OnMouseHook;
                _mouseHook = SetWindowsHookEx(14 /*WH_MOUSE_LL*/, _mouseHookProc, GetModuleHandle(null), 0);
            }
            catch { }
        }

        private void UninstallMouseCaptureHook()
        {
            if (_mouseHook == IntPtr.Zero) return;
            try { UnhookWindowsHookEx(_mouseHook); } catch { }
            _mouseHook = IntPtr.Zero;
        }

        // 只认中键与侧键：左/右键保留给正常点击，避免捕获时一点界面就被写掉
        private IntPtr OnMouseHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && (_chkCaptureMode.Checked || _armedBox != null) && CanEditMapping())
                {
                    int msg = wParam.ToInt32();
                    string action = null;
                    if (msg == 0x0207 /*WM_MBUTTONDOWN*/) action = "MouseMiddle";
                    else if (msg == 0x020B /*WM_XBUTTONDOWN*/)
                    {
                        int data = Marshal.ReadInt32(lParam, 8);
                        action = ((data >> 16) & 0xFFFF) == 1 ? "MouseX1" : "MouseX2";
                    }
                    if (action != null)
                    {
                        TextBox target = _captureTarget;
                        if (target == null)
                        {
                            foreach (var kv in _btnBoxes)
                            {
                                if (kv.Value.Focused) { target = kv.Value; break; }
                            }
                        }
                        if (target != null && !target.IsDisposed)
                        {
                            target.Text = action;
                            _captureTimer?.Stop();
                            _captureTarget = null;
                            _chkCaptureMode.Text = "捕获一个";
                            // 鼠标没有「松开后」这一拍：填完直接跳到下一个框
                            if (_chkCaptureMode.Checked) AdvanceToNextBox(target as KeyTextBox);
                            else DisarmBox(target as KeyTextBox);
                        }
                    }
                }
            }
            catch { }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private void CancelCapture()
        {
            _captureTimer?.Stop();
            _captureTarget = null;
            _captureModifiers = Keys.None;
            _capturePressedModifiers = Keys.None;
            _advanceFrom = null;
            _advanceKey = Keys.None;
            UninstallMouseCaptureHook();
            _chkCaptureMode.Text = "捕获一个";
            _chkCaptureMode.Checked = false;
            if (_armedBox != null) DisarmBox(_armedBox);
        }

        private int SelectedIndex
        {
            get { return _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : -1; }
            set
            {
                if (value >= 0 && value < _list.Items.Count)
                {
                    _list.SelectedIndices.Clear();
                    _list.Items[value].Selected = true;
                    _list.Items[value].Focused = true;
                    _list.EnsureVisible(value);
                }
                else
                {
                    _list.SelectedIndices.Clear();
                }
            }
        }

        private void RefreshList()
        {
            int keep = SelectedIndex;
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var p in _profiles)
            {
                var item = new ListViewItem(new[] { p.Name, ModeLabel(p.MatchMode), ModeStatus(p) });
                if (!p.Enabled) item.ForeColor = System.Drawing.Color.Gray;
                _list.Items.Add(item);
            }
            _list.EndUpdate();
            SelectedIndex = keep >= 0 ? Math.Min(keep, _profiles.Count - 1) : (_profiles.Count > 0 ? 0 : -1);
            // 已有全屏兜底配置时不再需要「加全屏默认」，直接隐藏按钮
            if (_btnAddFullscreen != null)
                _btnAddFullscreen.Visible = !_profiles.Exists(x => IsProfileMode(x, "Fullscreen"));
            UpdateDeleteEnabled();
            SyncVisual();
        }

        // 桌面是兜底配置，选中它时删除按钮直接禁用（不只是点击后弹窗）
        private void UpdateDeleteEnabled()
        {
            int i = SelectedIndex;
            if (_btnDelete == null) return;
            _btnDelete.Enabled = i >= 0 && i < _profiles.Count
                && !string.Equals(_profiles[i].MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsProfileMode(Profile p, string mode)
            => string.Equals(p.MatchMode, mode, StringComparison.OrdinalIgnoreCase);

        // 桌面、全屏是全局兜底配置，固定排在最前；其余配置保持原有顺序
        private void NormalizeProfileOrder()
        {
            if (_profiles.Count < 2) return;
            var ordered = new List<Profile>(_profiles.Count);
            foreach (var p in _profiles) if (IsProfileMode(p, "Desktop")) ordered.Add(p);
            foreach (var p in _profiles) if (IsProfileMode(p, "Fullscreen")) ordered.Add(p);
            foreach (var p in _profiles) if (!IsProfileMode(p, "Desktop") && !IsProfileMode(p, "Fullscreen")) ordered.Add(p);
            bool same = true;
            for (int i = 0; i < ordered.Count; i++)
                if (!ReferenceEquals(ordered[i], _profiles[i])) { same = false; break; }
            if (same) return;
            _profiles.Clear();
            _profiles.AddRange(ordered);
        }

        // 重排后仍回到同一条配置，而不是按旧索引选到别的行
        private void RefreshListKeeping(Profile keep)
        {
            RefreshList();
            int idx = _profiles.IndexOf(keep);
            if (idx >= 0) SelectedIndex = idx;
        }

        private static string ModeLabel(string mode)
        {
            if (string.Equals(mode, "Desktop", StringComparison.OrdinalIgnoreCase)) return "桌面";
            if (string.Equals(mode, "Fullscreen", StringComparison.OrdinalIgnoreCase)) return "全屏";
            if (string.Equals(mode, "Window", StringComparison.OrdinalIgnoreCase)) return "窗口";
            return "进程";
        }

        private static string ModeStatus(Profile p)
        {
            if (string.Equals(p.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase)) return "—";
            if (string.Equals(p.MatchMode, "Fullscreen", StringComparison.OrdinalIgnoreCase)) return "—";
            return "…";
        }

        // 每秒刷新一次「是否正在运行」
        private void UpdateRunStates()
        {
            if (_list.Items.Count != _profiles.Count) return;
            var names = WindowTools.GetWindowedProcessNames();
            if (names.Count == 0) return;
            // 进程枚举受限时不要谎报「未运行」
            bool enumerable = names.Count > 3;

            for (int i = 0; i < _profiles.Count; i++)
            {
                var p = _profiles[i];
                bool current = !string.IsNullOrEmpty(_currentActive) && string.Equals(p.Name, _currentActive, StringComparison.Ordinal);
                bool previous = !current && !string.IsNullOrEmpty(_previousActive) && string.Equals(p.Name, _previousActive, StringComparison.Ordinal);
                string text;
                bool run = false;
                if (!p.Enabled)
                {
                    text = "已禁用";
                }
                else if (string.Equals(p.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(p.MatchMode, "Fullscreen", StringComparison.OrdinalIgnoreCase))
                {
                    text = "—";
                }
                else
                {
                    if (string.Equals(p.MatchMode, "Window", StringComparison.OrdinalIgnoreCase))
                    {
                        // 窗口模式：看有没有标题对上的窗口（进程名填了也要对上）
                        foreach (var w in WindowTools.GetWindows())
                        {
                            if (!ProcMatch.NameMatches(w.Title, p.WindowTitle)) continue;
                            if (!string.IsNullOrWhiteSpace(p.ProcessName) && !ProcMatch.NameMatches(w.Process, p.ProcessName)) continue;
                            run = true; break;
                        }
                    }
                    else
                    {
                        foreach (var n in names)
                        {
                            if (ProcMatch.NameMatches(n, p.ProcessName)) { run = true; break; }
                        }
                    }
                    text = !enumerable && !string.Equals(p.MatchMode, "Window", StringComparison.OrdinalIgnoreCase)
                        ? "?" : (run ? "● 运行中" : "○ 未运行");
                }

                // 顺手把路径记下来：进程正跑着、配置里还没有 exe 路径时抓一次写回去，
                // 这样下次它没启动时「启动应用」按钮才点得动
                if (run && string.IsNullOrEmpty(p.ExePath))
                {
                    string exe = FindExeForProfile(p);
                    if (exe.Length > 0) { p.ExePath = exe; Save(); if (i == SelectedIndex) UpdateLaunchButton(); }
                }

                var item = _list.Items[i];
                string shownName = (current ? "▶ " : previous ? "▷ " : "") + p.Name;
                if (item.SubItems[0].Text != shownName) item.SubItems[0].Text = shownName;
                if (item.SubItems.Count > 2 && item.SubItems[2].Text != text) item.SubItems[2].Text = text;
                item.ForeColor = p.Enabled ? System.Drawing.Color.Black : System.Drawing.Color.Gray;
            }
            UpdateLaunchButton();
        }

        // 按配置的匹配规则在当前可见窗口里找它对应的 exe 路径（进程权限不足时返回空）
        private static string FindExeForProfile(Profile p)
        {
            bool windowMode = string.Equals(p.MatchMode, "Window", StringComparison.OrdinalIgnoreCase);
            foreach (var w in WindowTools.GetWindows())
            {
                if (windowMode && !ProcMatch.NameMatches(w.Title, p.WindowTitle)) continue;
                if (windowMode && !string.IsNullOrWhiteSpace(p.ProcessName) && !ProcMatch.NameMatches(w.Process, p.ProcessName)) continue;
                if (!windowMode && !ProcMatch.NameMatches(w.Process, p.ProcessName)) continue;
                if (!string.IsNullOrEmpty(w.ExePath)) return w.ExePath;
            }
            return "";
        }

        // 进程是否在跑；枚举受限（拿不到几个可见进程）时也算「不知道」，别把按钮点亮
        private static bool IsProfileRunning(Profile p)
        {
            var names = WindowTools.GetWindowedProcessNames();
            if (names.Count <= 3) return false;
            if (string.Equals(p.MatchMode, "Window", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var w in WindowTools.GetWindows())
                {
                    if (!ProcMatch.NameMatches(w.Title, p.WindowTitle)) continue;
                    if (!string.IsNullOrWhiteSpace(p.ProcessName) && !ProcMatch.NameMatches(w.Process, p.ProcessName)) continue;
                    return true;
                }
                return false;
            }
            foreach (var n in names)
                if (ProcMatch.NameMatches(n, p.ProcessName)) return true;
            return false;
        }

        // 「启动应用」只在 进程/窗口 配置、记着 exe 路径、且进程没在运行时出现
        private void UpdateLaunchButton()
        {
            if (_btnLaunch == null) return;
            Profile p = SelectedIndex >= 0 && SelectedIndex < _profiles.Count ? _profiles[SelectedIndex] : null;
            bool procMode = p != null && (IsProfileMode(p, "Process") || IsProfileMode(p, "Window"));
            string path = p == null ? "" : (p.ExePath ?? "").Trim();
            bool hasPath = procMode && path.Length > 0;
            bool exists = hasPath && File.Exists(path);
            bool running = hasPath && IsProfileRunning(p);
            if (_txtExePath != null)
            {
                _txtExePath.Text = hasPath ? path : (procMode ? "（进程跑起来后自动记下）" : "");
                _tips.SetToolTip(_txtExePath, hasPath ? path : "进程启动一次，或点「选窗口…」选一次，就会把路径记在这");
            }
            _btnLaunch.Visible = hasPath && !running;
            _btnLaunch.Enabled = hasPath && exists && !running;
            _btnLaunch.Text = exists || !hasPath ? "启动应用" : "路径失效";
            if (hasPath)
                _tips.SetToolTip(_btnLaunch, exists ? "启动 " + path : "exe 不在这个位置了：" + path + "（重新「选窗口…」可以更新）");
        }

        private int OnLaunchApp()
        {
            int i = SelectedIndex;
            if (i < 0) return 0;
            var p = _profiles[i];
            string path = (p.ExePath ?? "").Trim();
            if (path.Length == 0) { UpdateLaunchButton(); return 0; }
            if (!File.Exists(path))
            {
                MessageBox.Show(this, "找不到这个 exe：\n" + path, "MyControllerCompanion");
                UpdateLaunchButton();
                return 0;
            }
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    WorkingDirectory = Path.GetDirectoryName(path) ?? "",
                    UseShellExecute = true
                };
                var proc = System.Diagnostics.Process.Start(psi);
                Log("launch " + path + " pid=" + (proc == null ? 0 : proc.Id));
                UpdateLaunchButton();
                return proc == null ? 0 : proc.Id;
            }
            catch (Exception ex)
            {
                Log("launch failed: " + ex.Message);
                MessageBox.Show(this, "启动失败：" + ex.Message, "MyControllerCompanion");
            }
            UpdateLaunchButton();
            return 0;
        }

        private void OnActivateTarget()
        {
            int i = SelectedIndex;
            if (i < 0) return;
            var p = _profiles[i];
            if (!string.Equals(p.MatchMode ?? "Process", "Process", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "这条是「" + ModeLabel(p.MatchMode) + "」配置，没有固定目标窗口。", "MyControllerCompanion");
                return;
            }
            string msg;
            bool ok = WindowTools.Activate(p.ProcessName, out msg);
            Log("activate " + p.ProcessName + " -> " + ok + " (" + msg + ")");
            if (!ok) MessageBox.Show(this, msg, "MyControllerCompanion");
        }

        private void LoadSelected()
        {
            int i = SelectedIndex;
            if (i < 0) return;
            var p = _profiles[i];
            if (p.NoInject && !string.IsNullOrEmpty(p.MappingSource))
            {
                _loading = true;
                p.MappingSource = "";
                _loading = false;
            }
            Mapping map = ProfileMapping.EffectiveMap(p, _profiles);
            _loading = true;
            _txtName.Text = p.Name;
            _cmbMatchMode.SelectedIndex = IndexFromMode(p.MatchMode);
            _txtProcess.Text = p.ProcessName;
            _txtWindowTitle.Text = p.WindowTitle ?? "";
            UpdateMatchModeUi(p.MatchMode ?? "Process");
            _chkEnabled.Checked = p.Enabled;
            _chkNoInject.Checked = p.NoInject;
            RefreshMappingSources();
            _cmbMappingSource.SelectedItem = string.IsNullOrEmpty(p.MappingSource) ? "（独立方案）" : p.MappingSource;
            foreach (var bn in Mapping.ButtonNames) _btnBoxes[bn].Text = map.GetButton(bn);
            _txtPauseCombo.Text = map.PauseCombo ?? "";
            UpdatePauseComboHint();
            _slDeadzone.Value = map.Deadzone;
            _cmbLeftStick.SelectedIndex = RoleIndex(StickRoles.Of(map, true));
            _cmbRightStick.SelectedIndex = RoleIndex(StickRoles.Of(map, false));
            int dpadIdx;
            if (map.DpadMove) dpadIdx = string.Equals(map.MoveKeys, "arrows", StringComparison.OrdinalIgnoreCase) ? 2
                : string.Equals(map.MoveKeys, "both", StringComparison.OrdinalIgnoreCase) ? 3 : 1;
            else dpadIdx = AnyDpadButtonSet(map) ? 4 : 0;
            _cmbDpad.SelectedIndex = dpadIdx;
            _cmbMouseMode.SelectedIndex = map.RelativeMouse ? 0 : 1;
            _slMouseSpeed.Value = map.MouseSpeed;
            _slWheelSpeed.Value = map.WheelSpeed;
            _loading = false;
            UpdateMappingControlsEnabled();
            UpdateDeleteEnabled();
            UpdateLaunchButton();
            Log("select: " + p.Name + " (source=" + (p.MappingSource ?? "independent") + " A=" + map.A + " move=" + map.MoveKeys + ")");
            SyncVisual();
        }

        // 把当前选中配置推给右侧映射图（改任何字段都会走 Save()，所以这里能实时刷新）
        private void SyncVisual()
        {
            int i = SelectedIndex;
            if (i < 0 || i >= _profiles.Count)
            {
                _visual.SetProfile(null, null, false);
                _visual.SetDim(false);
                return;
            }
            var p = _profiles[i];
            bool active = !string.IsNullOrEmpty(_engine.ActiveProfileName)
                && string.Equals(_engine.ActiveProfileName, p.Name, StringComparison.OrdinalIgnoreCase);
            _visual.SetProfile(p.Name, ProfileMapping.EffectiveMap(p, _profiles), active);
            _visual.SetDim(p.NoInject);
        }

        // ---------- 增删与拖放 ----------
        private void OnAdd()
        {
            using (var dlg = new OpenFileDialog { Filter = "可执行文件|*.exe", Title = "选择游戏 exe" })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) AddProfile(dlg.FileName);
            }
        }

        private void OnDelete()
        {
            int i = SelectedIndex;
            if (i < 0) return;
            Profile removed = _profiles[i];
            bool removedIndependent = string.IsNullOrEmpty(removed.MappingSource);
            if (string.Equals(removed.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "桌面配置不能删除；如需停用，请取消勾选“启用”。", "MyControllerCompanion");
                return;
            }
            var desktopProfile = _profiles.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
            if (desktopProfile == null)
            {
                MessageBox.Show(this, "配置数据中没有桌面配置，无法安全回退映射来源。请先恢复桌面配置。", "MyControllerCompanion");
                return;
            }
            _profiles.RemoveAt(i);
            NormalizeProfileOrder();
            string fallback = desktopProfile.Name;
            if (removedIndependent)
                foreach (var follower in _profiles)
                    if (string.Equals(follower.MappingSource, removed.Name, StringComparison.OrdinalIgnoreCase))
                        follower.MappingSource = fallback;
            Save();
            RefreshList();
            SelectedIndex = Math.Min(i, _profiles.Count - 1);
        }

        private void OnDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            foreach (var f in files)
            {
                if (f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) AddProfile(f);
            }
        }

        private static string ModeFromIndex(int i) => i == 2 ? "Desktop" : (i == 3 ? "Fullscreen" : (i == 1 ? "Window" : "Process"));
        private static int IndexFromMode(string mode)
        {
            if (string.Equals(mode, "Desktop", StringComparison.OrdinalIgnoreCase)) return 2;
            if (string.Equals(mode, "Fullscreen", StringComparison.OrdinalIgnoreCase)) return 3;
            if (string.Equals(mode, "Window", StringComparison.OrdinalIgnoreCase)) return 1;
            return 0;
        }

        // 进程名 / 窗口名两栏只在「按进程」「按窗口」模式下可编辑
        private void UpdateMatchModeUi(string mode)
        {
            bool match = string.Equals(mode ?? "", "Process", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mode ?? "", "Window", StringComparison.OrdinalIgnoreCase);
            _txtProcess.Enabled = match;
            _txtWindowTitle.Enabled = match;
            if (_btnPickWindow != null) _btnPickWindow.Enabled = match;
            UpdateLaunchButton();
        }


        private void OnAddFullscreen()
        {
            if (_profiles.Exists(x => string.Equals(x.MatchMode, "Fullscreen", StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, "已经有全屏默认配置了，选中它编辑即可。", "MyControllerCompanion");
                return;
            }
            var map = DefaultFullscreenMap();
            var p = new Profile { Name = "全屏默认应用", MatchMode = "Fullscreen", ProcessName = "", ExePath = "", NoInject = true, Map = map };
            _profiles.Add(p);
            NormalizeProfileOrder();
            Save(); RefreshList(); SelectedIndex = _profiles.IndexOf(p);
            Log("added fullscreen default profile");
        }

        // 从别的配置把映射方案拷到当前选中的配置（新游戏先拷一份最接近的，再改几个键）
        private void OnCopyMapping()
        {
            int i = SelectedIndex;
            if (i < 0)
            {
                MessageBox.Show(this, "先在左边选中要接收键位的那条配置。", "MyControllerCompanion");
                return;
            }
            var target = _profiles[i];
            var candidates = new List<Profile>();
            for (int k = 0; k < _profiles.Count; k++)
            {
                if (k != i) candidates.Add(_profiles[k]);
            }
            if (candidates.Count == 0)
            {
                MessageBox.Show(this, "只有这一条配置，没有可以拷贝的来源。", "MyControllerCompanion");
                return;
            }

            using (var dlg = new CopyMappingDialog(target.Name, candidates))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedProfile == null) return;
                var src = dlg.SelectedProfile;

                if (dlg.FullCopy)
                {
                    target.MappingSource = "";
                    target.Map = ProfileMapping.EffectiveMap(src, _profiles).Clone();
                }
                else
                {
                    target.MappingSource = "";
                    Mapping sourceMap = ProfileMapping.EffectiveMap(src, _profiles);
                    foreach (var bn in Mapping.ButtonNames) target.Map.SetButton(bn, sourceMap.GetButton(bn));
                }
                Save();
                LoadSelected();
                Log("copy mapping: " + src.Name + " -> " + target.Name + (dlg.FullCopy ? " (full)" : " (buttons only)"));
                MessageBox.Show(this, "已拷贝映射方案：" + src.Name + " → " + target.Name, "MyControllerCompanion");
            }
        }

        private void AddProfile(string exePath)
        {
            var name = Path.GetFileNameWithoutExtension(exePath);
            var desktop = _profiles.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
            var p = new Profile
            {
                Name = name,
                MatchMode = "Process",
                ProcessName = name + "*",
                ExePath = exePath,
                Map = new Mapping(),
                MappingSource = desktop != null ? desktop.Name : ""
            };
            _profiles.Add(p);
            NormalizeProfileOrder();
            Save();
            RefreshList();
            SelectedIndex = _profiles.IndexOf(p);
            Log("added profile: " + name + "  (" + exePath + ")");
        }

        // 「选窗口…」：拿当前桌面上某个窗口的进程名/路径填进这条配置
        private void OnPickWindow()
        {
            int i = SelectedIndex;
            if (i < 0) return;
            var p = _profiles[i];
            bool winMode = string.Equals(p.MatchMode ?? "", "Window", StringComparison.OrdinalIgnoreCase);
            if (!winMode && !string.Equals(p.MatchMode ?? "Process", "Process", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "只有「进程」「窗口」两种配置需要目标；桌面 / 全屏配置不看进程。", "MyControllerCompanion");
                return;
            }
            using (var dlg = new WindowPickerDialog())
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var w = dlg.Selected;
                if (string.IsNullOrEmpty(w.Process)) return;
                p.ProcessName = w.Process;
                if (winMode || dlg.FillTitle) p.WindowTitle = w.Title;
                if (string.IsNullOrEmpty(p.ExePath) && !string.IsNullOrEmpty(w.ExePath)) p.ExePath = w.ExePath;
                // 路径已经失效时，重新选一次窗口就以选的这个为准（按钮提示里也是这么写的）
                else if (!string.IsNullOrEmpty(w.ExePath) && !File.Exists(p.ExePath)) p.ExePath = w.ExePath;
                if (string.IsNullOrWhiteSpace(p.Name)) p.Name = w.Process;
                Save();
                LoadSelected();
                RefreshList();
                Log("pick window: " + w.Process + "  (" + w.Title + ")");
            }
        }

        // 组合键输入框的即时反馈：写法看不懂就标红，并把正确写法写在悬停说明里。
        // （这里只收「按键+按键@秒」，填动作名如 TogglePause 是没用的——引擎只需要知道哪两个键。）
        private void UpdatePauseComboHint()
        {
            string t = (_txtPauseCombo.Text ?? "").Trim();
            bool bad = t.Length > 0 && MapperEngine.ParseCombo(t).Mask == 0;
            _txtPauseCombo.ForeColor = bad ? Color.Firebrick : SystemColors.WindowText;
            _tips.SetToolTip(_txtPauseCombo, bad
                ? "写法看不懂：要「按键+按键@秒」，例如 Start+Back@1。\r\n只填动作名（如 TogglePause）不生效——动作名请填在对应的按键行里。"
                : "两个按键名用 + 连接，@ 后面是按住秒数，例如 Start+Back@1（菜单键 + 视图键按住 1 秒）。\r\n"
                    + "触发的是全局开关：停掉 / 恢复全部映射注入。只填在桌面配置里就对所有配置生效。留空 = 关闭。");
        }

        private void Save()
        {
            try { ProfilesStore.Save(_storePath, _profiles); }
            catch (Exception e) { Log("save failed: " + e.Message); }
            _engine.RefreshWatchConditions();
            SyncVisual();
        }

        private string _lastActive = "";
        private string _currentActive = "";
        private string _previousActive = "";
        // 红绿灯 = 全局注入状态：绿灯正常注入，红灯全局暂停
        private void UpdatePauseUi()
        {
            bool paused = _engine.Paused;
            if (_chkGlobalPause != null && _chkGlobalPause.Checked != paused) _chkGlobalPause.Checked = paused;
            if (_pauseItem != null && _pauseItem.Checked != paused) _pauseItem.Checked = paused;
            if (_pauseLight != null) _pauseLight.ForeColor = paused ? Color.Red : Color.ForestGreen;
        }

        // 自检用：配置表里到底建了哪些按键行（顺序即界面顺序）
        internal string ButtonRowNamesForTest { get { return string.Join(",", _btnBoxes.Keys); } }

        internal void SetPauseComboForTest(string s)
        {
            _txtPauseCombo.Text = s ?? "";
            Application.DoEvents();
        }

        internal string PauseComboForTest { get { return _txtPauseCombo.Text; } }

        // 全局开关的屏上提示：盖在所有窗口之上淡入淡出，不抢焦点、不拦点击。
        // 暂停用琥珀色、恢复用绿色，颜色本身就是状态：不用读字也知道现在是哪种。
        private void ShowPauseToast(bool paused)
        {
            try
            {
                OsdOverlay.ShowToast(
                    paused ? "映射已暂停" : "映射已恢复",
                    paused ? "全部按键与鼠标停止注入 · 再按一次恢复" : "按当前命中配置继续注入",
                    paused ? Color.FromArgb(255, 176, 32) : Color.FromArgb(74, 222, 128));
                Log("osd " + (paused ? "paused" : "resumed"));
            }
            catch (Exception ex) { Log("osd failed: " + ex.Message); }
        }

        // 映射图当手柄检测器：只读不注入，也不依赖引擎当前是否在工作
        private System.Windows.Forms.Timer _padTimer;

        private void PollPadForVisual()
        {
            if (_visual == null || _visual.IsDisposed || !_visual.Visible) return;
            var pi = new PadInput();
            XINPUT_STATE st;
            if (XInputLib.Get(0, out st) == 0)
            {
                pi.Connected = true;
                pi.Buttons = st.Gamepad.wButtons;
                if (XInputLib.HasGuideSupport)
                {
                    XINPUT_STATE ex;
                    if (XInputLib.GetEx(0, out ex) == 0) pi.Buttons |= ex.Gamepad.wButtons & 0x0400u;
                }
                pi.LeftTrigger = st.Gamepad.bLeftTrigger;
                pi.RightTrigger = st.Gamepad.bRightTrigger;
                pi.LeftX = st.Gamepad.sThumbLX;
                pi.LeftY = st.Gamepad.sThumbLY;
                pi.RightX = st.Gamepad.sThumbRX;
                pi.RightY = st.Gamepad.sThumbRY;
            }
            _visual.SetLive(pi);
        }

        // 自检用：停掉真实轮询，塞一份假输入画出来看效果
        internal void SetLiveForTest(ushort buttons, byte lt, byte rt, short lx, short ly, short rx, short ry)
        {
            if (_padTimer != null) _padTimer.Stop();
            _visual.SetLive(new PadInput
            {
                Connected = true,
                Buttons = buttons,
                LeftTrigger = lt,
                RightTrigger = rt,
                LeftX = lx,
                LeftY = ly,
                RightX = rx,
                RightY = ry
            });
            Application.DoEvents();
        }

        private void UpdateStatus()
        {
            // 手柄/前台/生效配置直接写进标题栏；底部不再单独留一行状态栏
            string disp = _engine.ActiveDisplayName ?? "";
            string fg = _engine.ForegroundProcess ?? "";
            string title = "MyControllerCompanion 手柄映射 — " + (string.IsNullOrEmpty(disp) ? "无" : disp)
                + " · 手柄" + (_engine.PadConnected ? "已连接" : "未连接")
                + (string.IsNullOrEmpty(fg) ? "" : " · 前台: " + fg)
                + (string.Equals(_integrity, "Medium", StringComparison.OrdinalIgnoreCase) ? "" : "  [完整性=" + _integrity + "，注入会被拦截]");
            if (Text != title) Text = title;

            if (_padStatus != null)
            {
                bool pad = _engine.PadConnected;
                _padStatus.Text = pad ? "● 手柄已连接" : "● 手柄未连接";
                _padStatus.ForeColor = pad ? Color.ForestGreen : Color.Gray;
            }

            string act = _engine.ActiveProfileName ?? "";
            if (act != _currentActive)
            {
                if (!string.IsNullOrEmpty(_currentActive)) _previousActive = _currentActive;
                _currentActive = act;
                if (!IsDisposed) UpdateRunStates();
            }
            if (act != _lastActive) { _lastActive = act; SyncVisual(); }
        }

        private void Log(string s)
        {
            var line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + Environment.NewLine;
            foreach (var dir in new[] { AppDomain.CurrentDomain.BaseDirectory, Path.GetDirectoryName(_storePath), Path.GetTempPath() })
            {
                try
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    File.AppendAllText(Path.Combine(dir, "MyControllerCompanion.log"), line, Encoding.UTF8);
                    return;
                }
                catch { }
            }
        }

        private void AppendLog(string s)
        {
            Log(s);
            if (string.IsNullOrEmpty(s) || !s.StartsWith("切换记录：", StringComparison.Ordinal)) return;
            string body = s.Substring("切换记录：".Length);
            string ts = DateTime.Now.ToString("HH:mm:ss");
            int mark = body.LastIndexOf("；sample=", StringComparison.Ordinal);
            if (mark >= 0)
            {
                string t = body.Substring(mark + "；sample=".Length);
                if (t.Length >= 8) ts = t.Substring(0, 8);
                body = body.Substring(0, mark);
            }

            var cfg = System.Text.RegularExpressions.Regex.Match(body, @"^配置 (.*?) → (.*?)；窗口「(.*?)」→「(.*?)」$");
            var win = System.Text.RegularExpressions.Regex.Match(body, @"^前台窗口「(.*?)」→「(.*?)」（配置仍为「(.*?)」）$");
            string[] record;
            if (cfg.Success)
                record = new[] { ts, "cfg", cfg.Groups[1].Value, cfg.Groups[2].Value, cfg.Groups[3].Value, cfg.Groups[4].Value };
            else if (win.Success)
                record = new[] { ts, "win", win.Groups[3].Value, "", win.Groups[1].Value, win.Groups[2].Value };
            else record = new[] { ts, "raw", body };

            lock (_switchHistoryLock)
            {
                _switchHistory.Enqueue(record);
                while (_switchHistory.Count > 10) _switchHistory.Dequeue();
            }
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                if (InvokeRequired) BeginInvoke(new Action(RefreshSwitchHistory));
                else RefreshSwitchHistory();
            }
            catch { }
        }

        // 历史记录里的名字：控制长度 + 用【】框住，方便一眼分清「源 → 目标」。
        // 截断按列宽像素算（不是按字数），所以把「窗口」列拖宽就能看到更长的窗口名。
        private static string ShortName(string s, int max)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return "—";
            return s.Length <= max ? s : s.Substring(0, Math.Max(1, max - 1)) + "…";
        }

        private string FitName(string s, int maxPx)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return "—";
            if (s.Length > 60) s = s.Substring(0, 60);
            var f = _recentSwitches.Font;
            if (TextRenderer.MeasureText(s, f).Width <= maxPx) return s;
            int lo = 1, hi = s.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (TextRenderer.MeasureText(s.Substring(0, mid) + "…", f).Width <= maxPx) lo = mid;
                else hi = mid - 1;
            }
            return s.Substring(0, lo) + "…";
        }

        private string NamePair(string a, string b, int perNamePx)
        {
            return "【" + FitName(a, perNamePx) + "】→【" + FitName(b, perNamePx) + "】";
        }

        private string[] FormatRecentRecord(string[] r)
        {
            int w1 = _recentSwitches.Columns.Count > 1 ? _recentSwitches.Columns[1].Width : Sc(190);
            int w2 = _recentSwitches.Columns.Count > 2 ? _recentSwitches.Columns[2].Width : Sc(240);
            int per1 = Math.Max(Sc(20), (w1 - Sc(56)) / 2);
            int per2 = Math.Max(Sc(20), (w2 - Sc(56)) / 2);
            string kind = r.Length > 1 ? r[1] : "raw";
            if (kind == "cfg" && r.Length >= 6)
                return new[] { r[0], NamePair(r[2], r[3], per1), NamePair(r[4], r[5], per2) };
            if (kind == "win" && r.Length >= 6)
                return new[] { r[0], "【" + FitName(r[2], per1) + "】", NamePair(r[4], r[5], per2) };
            return new[] { r[0], ShortName(r.Length > 2 ? r[2] : "", 60), "" };
        }

        private bool _recentRefreshQueued;
        private void ScheduleRecentRefresh()
        {
            if (_recentRefreshQueued || IsDisposed) return;
            _recentRefreshQueued = true;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    _recentRefreshQueued = false;
                    RefreshSwitchHistory();
                }));
            }
            catch { _recentRefreshQueued = false; }
        }

        // 自动排布只在「用户还没手动拖过列宽」时生效：时间/变化保持原宽度，最后一列吃剩下的。
        // 用户一旦拖过，就完全照他拖的来——包括拖到超出客户区、由列表自己出横向滚动条。
        private void FitRecentColumns()
        {
            if (_recentColsBusy || _recentColsUserResized) return;
            if (_recentSwitches.IsDisposed || !_recentSwitches.IsHandleCreated) return;
            if (_recentSwitches.Columns.Count != 3) return;
            _recentColsBusy = true;
            try
            {
                var c0 = _recentSwitches.Columns[0];
                var c1 = _recentSwitches.Columns[1];
                var c2 = _recentSwitches.Columns[2];
                int avail = _recentSwitches.ClientSize.Width - Sc(2);
                if (avail <= 0) return;
                int w0 = Math.Max(Sc(46), c0.Width);
                int w1 = Math.Max(Sc(70), c1.Width);
                int minLast = Sc(90);
                if (w0 + w1 + minLast > avail)
                {
                    w1 = Math.Max(Sc(60), avail - w0 - minLast);
                    if (w0 + w1 + minLast > avail) w0 = Math.Max(Sc(40), avail - w1 - minLast);
                }
                int w2 = Math.Max(0, avail - w0 - w1);
                // 先记账再改：设置宽度时 ListView 可能同步抛 ColumnWidthChanged，
                // 靠「已应用值」认出这次变化是自己干的，不是用户拖的
                _recentApplied[0] = w0;
                _recentApplied[1] = w1;
                _recentApplied[2] = w2;
                if (c0.Width != w0) c0.Width = w0;
                if (c1.Width != w1) c1.Width = w1;
                if (c2.Width != w2) c2.Width = w2;
                _recentColsArmed = true;
            }
            finally { _recentColsBusy = false; }
        }

        // 行高以列表实测为准（字体估算会多出小半行，看起来像 4 行）。
        // 列表在重排/清空的瞬间 GetItemRect 会抛（内层 index 校验拿到 0 项），
        // 所以量一次就缓存，量不到就回落字体估算——绝不能让这里抛出去（会弹 JIT 崩溃框）。
        private int _recentItemHeight;
        private bool _recentHeightBusy;

        private int RecentRowHeight()
        {
            if (_recentItemHeight > 0) return _recentItemHeight;
            try
            {
                if (_recentSwitches.Items.Count > 0)
                {
                    int h = _recentSwitches.GetItemRect(0).Height;
                    if (h > 0) { _recentItemHeight = h; return h; }
                }
            }
            catch { }
            return _recentSwitches.Font.Height + Sc(6);
        }

        // 底部条高度按「标题 + 真实列头高度 + 恰好 3 行」算。列头高度只能等窗口建好才量得到。
        private void FitRecentHeight()
        {
            if (_recentHeightBusy) return;
            if (_bottomBar == null || _recentSwitches.IsDisposed || !_recentSwitches.IsHandleCreated) return;
            _recentHeightBusy = true;
            try
            {
                int headerH = 0;
                IntPtr hdr = SendMessage(_recentSwitches.Handle, 0x101F /*LVM_GETHEADER*/, IntPtr.Zero, IntPtr.Zero);
                if (hdr != IntPtr.Zero && Native.GetWindowRect(hdr, out var rc)) headerH = rc.Bottom - rc.Top;
                int rowH = RecentRowHeight();
                // 列表有 2px 边框，不加进去会少露小半行
                int frameH = Math.Max(0, _recentSwitches.Height - _recentSwitches.ClientSize.Height);
                int h = Sc(24) + (headerH > 0 ? headerH : rowH) + rowH * 3 + frameH;
                if (_bottomBar.Height != h) _bottomBar.Height = h;
            }
            catch { }
            finally { _recentHeightBusy = false; }
        }

        private void RefreshSwitchHistory()
        {
            if (_recentSwitches.IsDisposed) return;
            string[][] rows;
            lock (_switchHistoryLock) rows = _switchHistory.ToArray();
            _recentSwitches.BeginUpdate();
            _recentSwitches.Items.Clear();
            foreach (var r in rows) _recentSwitches.Items.Add(new ListViewItem(FormatRecentRecord(r)));
            _recentSwitches.EndUpdate();
            // 行数变化会带出/收起竖向滚动条，客户区宽度跟着变，列宽要重算
            FitRecentColumns();
            FitRecentHeight();
            if (_recentSwitches.Items.Count > 0)
                _recentSwitches.EnsureVisible(_recentSwitches.Items.Count - 1);
        }
    }
}






















