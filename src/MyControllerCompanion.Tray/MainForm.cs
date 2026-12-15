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
    public sealed partial class MainForm : Form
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

        private Button _btnHideToTray;

        private Button _btnExitApp;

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
            RepairLegacyKeyNames(_profiles);
            // 首次运行/配置损坏时没有兜底配置：桌面和全屏各补一条，缺哪条补哪条。
            // 两条都按作者在用的那套配置起步，否则列表为空、桌面下完全不注入。
            var seeded = new List<string>();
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
                seeded.Add("桌面");
            }
            if (!_profiles.Exists(p => IsProfileMode(p, "Fullscreen")))
            {
                _profiles.Insert(0, new Profile
                {
                    Name = "全屏默认应用",
                    MatchMode = "Fullscreen",
                    ProcessName = "",
                    ExePath = "",
                    // 全屏兜底默认不注入：游戏本来就有手柄支持时，多一层注入反而打架
                    NoInject = true,
                    Enabled = true,
                    Map = DefaultFullscreenMap()
                });
                seeded.Add("全屏默认应用");
            }
            if (seeded.Count > 0)
            {
                try { ProfilesStore.Save(_storePath, _profiles); }
                catch (Exception ex) { Log("seed default profiles save failed: " + ex.Message); }
                Log("seed default profiles: " + string.Join(" + ", seeded) + " -> " + _storePath);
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
            InstallWheelRouter();
            HookMapDrag();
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

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            // 记录是谁要关窗：没有这行时「程序自己没了」无法区分于「有人点了退出」
            Log("form closing: reallyExit=" + _reallyExit + " reason=" + e.CloseReason + " cancel=" + e.Cancel);
            UninstallMouseCaptureHook();
            UninstallWheelRouter();
            if (_reallyExit)
            {
                _engine.Stop();
                _tray.Visible = false;
                return;
            }
            e.Cancel = true;
            HideToTray();
        }

        // 关窗 ≠ 退出：收起窗口、从任务栏拿走，托盘图标和注入都在
        private void HideToTray()
        {
            Hide();
            ShowInTaskbar = false;
            Log("hidden to tray");
        }

        // 默认模板：按作者当前在用的「桌面」「全屏」两套配置固化下来，
        // 首次运行、以及「加全屏默认」时都从这里起步。桌面这套与实际在用的配置逐字段对齐。
        internal static Mapping DefaultDesktopMap() => new Mapping
        {
            MoveKeys = "arrows",
            DpadMove = true,
            StickMove = false,
            AimWithRightStick = true,
            // 左摇杆滚轮、右摇杆鼠标（对应的旧字段一起写，保证老代码与映射图口径一致）
            MouseStick = "right",
            LeftStick = "wheel",
            RightStick = "mouse",
            RelativeMouse = true,
            MouseSpeed = 1200,
            WheelStick = "left",
            WheelSpeed = 8,
            Deadzone = 0.21,
            KeyRepeat = false,
            PauseCombo = "Start+Back@1",
            A = "Enter", B = "Backspace", X = "MouseLeft", Y = "Menu",
            // Alt+Tab 用按住式：Alt 一直按住，按下先切一次，之后每按住 3 秒再切一次
            LB = "[seq]Alt+Tab@3", RB = "None",
            LT = "MouseRight", RT = "MouseLeft",
            Start = "Esc", Back = "Tab", L3 = "Ctrl", R3 = "MouseMiddle",
            Guide = "[seq]Alt+Tab@3",
            DUp = "WheelUp", DDown = "WheelDown", DLeft = "None", DRight = "None"
        };

        internal static Mapping DefaultFullscreenMap() => new Mapping
        {
            // 全屏这套同样逐字段对齐作者在用的配置：左摇杆发移动键（WASD+方向键都发），
            // 右摇杆控鼠标，滚轮交给十字键（DUp/DDown），LB/Guide 留空不映射。
            Deadzone = 0.22,
            MoveKeys = "arrows",
            DpadMove = true,
            StickMove = true,
            AimWithRightStick = true,
            MouseStick = "right",
            LeftStick = "both",
            RightStick = "mouse",
            RelativeMouse = true,
            MouseSpeed = 1200,
            WheelStick = "none",
            WheelSpeed = 8,
            KeyRepeat = false,
            A = "Enter", B = "Space", X = "Z", Y = "X+MouseLeft",
            LB = "", RB = "E",
            LT = "LShift", RT = "MouseRight",
            Start = "Enter", Back = "Esc", L3 = "None", R3 = "MouseMiddle",
            Guide = "",
            DUp = "WheelUp", DDown = "WheelDown", DLeft = "None", DRight = "None"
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

        private static readonly string[] RoleValues = { StickRoles.None, StickRoles.Mouse, StickRoles.Wheel, StickRoles.Wasd, StickRoles.Arrows, StickRoles.Both };

        internal bool AutostartEnabledForTest => IsAutostartEnabled();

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
            "  A+B@3            按住 A，立刻点一次 B，之后每 3 秒一次，松开停\r\n" +
            "  A+B(pulse:3,2s)  按住 A，每 2 秒点按 B，只来 3 次\r\n" +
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

        private string _lastActive = "";

        private string _currentActive = "";

        private string _previousActive = "";

        // 自检用：配置表里到底建了哪些按键行（顺序即界面顺序）
        internal string ButtonRowNamesForTest { get { return string.Join(",", _btnBoxes.Keys); } }

        internal string PauseComboForTest { get { return _txtPauseCombo.Text; } }

        // 映射图当手柄检测器：只读不注入，也不依赖引擎当前是否在工作
        private System.Windows.Forms.Timer _padTimer;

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

        // 行高以列表实测为准（字体估算会多出小半行，看起来像 4 行）。
        // 列表在重排/清空的瞬间 GetItemRect 会抛（内层 index 校验拿到 0 项），
        // 所以量一次就缓存，量不到就回落字体估算——绝不能让这里抛出去（会弹 JIT 崩溃框）。
        private int _recentItemHeight;

        private bool _recentHeightBusy;
    }
}
