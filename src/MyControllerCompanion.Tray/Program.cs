using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Tray
{
    public static class Program
    {
        // 自检用：控制台启动时进程不在前台，普通 Activate 生效不了，用 AttachThreadInput 强制置前
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern int GetCurrentThreadId();
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AttachThreadInput(int a, int b, bool attach);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        private static void ForceForeground(IntPtr hwnd)
        {
            IntPtr fg = GetForegroundWindow();
            int fgThread = (int)GetWindowThreadProcessId(fg, IntPtr.Zero);
            int self = GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != self && AttachThreadInput(self, fgThread, true);
            try { SetForegroundWindow(hwnd); }
            finally { if (attached) AttachThreadInput(self, fgThread, false); }
        }
        // 自检用：全局低级键盘钩子，统计真实注入到系统的 keydown 次数（不依赖前台焦点）
        private static class KeyProbe
        {
            public static int DownCount;
            public static readonly System.Collections.Generic.List<string> Events = new System.Collections.Generic.List<string>();
            private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
            private static HookProc _proc;
            private static IntPtr _hook;
            [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
            [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr h);
            [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr h, int nCode, IntPtr wParam, IntPtr lParam);
            [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandle(string name);

            public static IntPtr HookHandle => _hook;

            public static void Install()
            {
                DownCount = 0;
                Events.Clear();
                _proc = Callback;
                _hook = SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, _proc, GetModuleHandle(null), 0);
            }

            public static void Uninstall()
            {
                if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }

            private static IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
            {
                if (nCode >= 0)
                {
                    int vk = System.Runtime.InteropServices.Marshal.ReadInt32(lParam);
                    bool down = wParam == (IntPtr)0x100 || wParam == (IntPtr)0x104;
                    bool up = wParam == (IntPtr)0x101 || wParam == (IntPtr)0x105;
                    if (down && vk == 0x28) DownCount++;
                    if ((down || up) && Events.Count < 40) Events.Add(vk.ToString("X2") + (down ? "D" : "U"));
                }
                return CallNextHookEx(_hook, nCode, wParam, lParam);
            }
        }

        // 把 wButtons 的位翻成名字；0x0800 没有公开定义，新一点的驱动会把分享键报在这里
        private static string DecodePadBits(uint b)
        {
            if (b == 0) return "（无按键）";
            var parts = new List<string>();
            var map = new (string Name, uint Mask)[]
            {
                ("DUp", 0x0001), ("DDown", 0x0002), ("DLeft", 0x0004), ("DRight", 0x0008),
                ("Start", 0x0010), ("Back", 0x0020), ("L3", 0x0040), ("R3", 0x0080),
                ("LB", 0x0100), ("RB", 0x0200), ("Guide", 0x0400), ("Share?", 0x0800),
                ("A", 0x1000), ("B", 0x2000), ("X", 0x4000), ("Y", 0x8000)
            };
            foreach (var kv in map) if ((b & kv.Mask) != 0) parts.Add(kv.Name);
            return string.Join("+", parts);
        }

        private static bool _appInitialized;

        // WinForms 初始化只能做一次。分组自检会递归调用 Main，且部分单项模式在建窗，
        // 所以放到最前面统一初始化（晚于第一个窗口再调 SetCompatibleTextRenderingDefault 会抛）。
        private static void EnsureAppInitialized()
        {
            if (_appInitialized) return;
            _appInitialized = true;
            ApplicationConfiguration.Initialize();
        }

        [STAThread]
        public static void Main(string[] args)
        {
            EnsureAppInitialized();

            // 开机自启体检：不开窗口，只把注册表值、路径有效性、系统禁用状态、当前实例列出来
            if (args != null && args.Length == 1 && args[0] == "--autostart-report")
            {
                Console.WriteLine(MainForm.AutostartReport());
                return;
            }

            // 自检模式会真的开关自启项：换成独立的 Run 键名，别把用户挂着的 MyControllerCompanion 删掉
            if (args != null && args.Length >= 1 && args[0].StartsWith("--", StringComparison.Ordinal)
                && args[0] != "--tray")
                Environment.SetEnvironmentVariable("MYCONTROLLERCOMPANION_RUNVALUE", "MyControllerCompanionSelfTest");

            // 自检分组：--test <ui|map|input|env|all>
            // 按改动范围挑一组跑，不必每次全套（每个分组内部就是顺序调用各单项模式）
            if (args != null && args.Length == 2 && args[0] == "--test")
            {
                var modes = TestGroup(args[1]);
                if (modes == null)
                {
                    Console.WriteLine("unknown test group: " + args[1] + "  (ui|map|input|env|all)");
                    return;
                }
                foreach (var m in modes)
                {
                    Console.WriteLine("== " + string.Join(" ", m));
                    Main(m);
                }
                return;
            }

            // 选窗口：打印当前桌面上可选的窗口（进程名 + 标题）
            if (args != null && args.Length == 1 && args[0] == "--windows-test")
            {
                var ws = WindowTools.GetWindows();
                Console.WriteLine("windows=" + ws.Count);
                for (int i = 0; i < ws.Count && i < 10; i++)
                    Console.WriteLine("  [" + i + "] " + ws[i].Process + " | " + ws[i].Title);
                // Ini 新字段（sidecar 也要吃到）：WindowTitle / MatchMode / NoInject / LeftStick / RightStick
                string iniDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mycontrollercompanion-ini");
                System.IO.Directory.CreateDirectory(iniDir);
                System.IO.File.WriteAllText(System.IO.Path.Combine(iniDir, "MyControllerCompanion.ini"),
                    "ProcessName = game*\r\nWindowTitle = *Boss*\r\nMatchMode = Window\r\nNoInject = true\r\n" +
                    "LeftStick = arrows\r\nRightStick = mouse\r\nA = Pass\r\n", System.Text.Encoding.UTF8);
                var iniP = Ini.Read(iniDir, s => { });
                Console.WriteLine("ini: mode=" + iniP.MatchMode + " title=" + iniP.WindowTitle
                    + " noinject=" + iniP.NoInject + " roles=" + StickRoles.Of(iniP.Map, true) + "/" + StickRoles.Of(iniP.Map, false)
                    + " A=" + iniP.Map.A);

                using (var dlg = new WindowPickerDialog())
                {
                    Console.WriteLine("picker-items=" + dlg.ItemCountForTest);
                    dlg.Show();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(200);
                    Application.DoEvents();
                    using (var bmp = new System.Drawing.Bitmap(dlg.Width, dlg.Height))
                    {
                        dlg.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, dlg.Width, dlg.Height));
                        bmp.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "window-picker.png"),
                            System.Drawing.Imaging.ImageFormat.Png);
                        Console.WriteLine("picker-shot=" + System.IO.Path.Combine(System.IO.Path.GetTempPath(), "window-picker.png"));
                        dlg.Close();
                    }
                }
                return;
            }

            // 自检模式：MyControllerCompanion.exe --probe <进程名模式> [--activate]
            // 结果写到 exe 同目录 probe.log（用于验证「是否在运行」和「切窗口」）
            if (args != null && args.Length >= 2 && args[0] == "--probe")
            {
                var sb = new StringBuilder();
                string pattern = args[1];
                string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "probe.log");
                try
                {
                    sb.AppendLine("pattern=" + pattern);
                    var wins = WindowTools.GetWindowedProcessNames();
                    sb.AppendLine("windowedProcCount=" + wins.Count);
                    sb.AppendLine("sample=" + string.Join(",", wins.GetRange(0, Math.Min(12, wins.Count))));
                    sb.AppendLine("running=" + WindowTools.IsRunning(pattern));
                    if (args.Length >= 3 && args[2] == "--activate")
                    {
                        string msg;
                        bool ok = WindowTools.Activate(pattern, out msg);
                        sb.AppendLine("activate=" + ok + " msg=" + msg);
                    }
                }
                catch (Exception ex) { sb.AppendLine("exception=" + ex); }
                try { File.WriteAllText(logPath, sb.ToString(), Encoding.UTF8); }
                catch (Exception ex) { try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "probe.log"), sb + "write-error=" + ex); } catch { } }
                return;
            }

            if (args != null && args.Length == 1 && args[0] == "--combo-test")
            {
                using (var f = new Form { Width = 320, Height = 160, Text = "combo-test", TopMost = true })
                {
                    f.Show();
                    ForceForeground(f.Handle);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(100);
                    KeyProbe.Install();
                    Console.WriteLine("hook=" + KeyProbe.HookHandle + " direct-send=" + Native.SendKey(0x12, false));
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(60);
                    Console.WriteLine("direct-events=" + string.Join(" ", KeyProbe.Events));
                    Native.SendKey(0x12, true);
                    KeyProbe.Events.Clear();
                    var inj = new Injector();
                    inj.Set("combo", "Alt+Tab", true);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 120) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                    inj.Set("combo", "Alt+Tab", false);
                    sw.Restart();
                    while (sw.ElapsedMilliseconds < 200) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                    KeyProbe.Uninstall();
                    string seq = string.Join(" ", KeyProbe.Events);
                    Console.WriteLine("combo-sequence=" + (seq.Length == 0 ? "(空，SendInput 被系统拒绝)" : seq));
                    Console.WriteLine(seq.Length == 0 ? "SKIP" : (seq.Contains("A4D") && seq.Contains("09D") ? "PASS" : "FAIL"));
                    // 对照：keybd_event 走一条 VK+扫描码都带的路径
                    KeyProbe.Events.Clear();
                    KeyProbe.Install();
                    Native.keybd_event(0x12, 0x38, 0, UIntPtr.Zero);
                    Native.keybd_event(0x09, 0x0F, 0, UIntPtr.Zero);
                    Native.keybd_event(0x09, 0x0F, 2, UIntPtr.Zero);
                    Native.keybd_event(0x12, 0x38, 2, UIntPtr.Zero);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(120);
                    KeyProbe.Uninstall();
                    Console.WriteLine("keybd-sequence=" + string.Join(" ", KeyProbe.Events));
                    // 测试收尾：再补几次抬起，避免测试进程被拦后把 Alt/Tab 留在按下状态
                    for (int i = 0; i < 3; i++)
                    {
                        Native.keybd_event(0x09, 0x0F, 2, UIntPtr.Zero);
                        Native.keybd_event(0x12, 0x38, 2, UIntPtr.Zero);
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(20);
                    }
                }
                return;
            }

            if (args != null && args.Length == 1 && args[0] == "--pulse-test")
            {
                using (var f = new Form { Width = 320, Height = 160, Text = "pulse-test", TopMost = true })
                {
                    f.Show();
                    ForceForeground(f.Handle);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(100);
                    KeyProbe.Install();
                    var inj = new Injector();
                    inj.Set("p", "Shift+J(pulse:3,150ms)", true);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 700)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(10);
                        inj.TickRepeat();
                    }
                    inj.Set("p", "Shift+J(pulse:3,150ms)", false);
                    Application.DoEvents();
                    KeyProbe.Uninstall();
                    string seq = string.Join(" ", KeyProbe.Events);
                    Console.WriteLine("pulse-sequence=" + (seq.Length == 0 ? "(空，SendInput 被系统拒绝)" : seq));
                    Console.WriteLine(seq.Length == 0 ? "SKIP" : (seq.Contains("A0D") && seq.Contains("4AD") && seq.Split(' ').Length >= 6 ? "PASS" : "FAIL"));
                }
                return;
            }

            // 菜单键（VK 0x5D）自检：映射表 + 捕获 + 注入三层
            if (args != null && args.Length == 1 && args[0] == "--menu-test")
            {
                var vkMi = typeof(Injector).GetMethod("VkOf",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                byte vk = (byte)vkMi.Invoke(null, new object[] { "Menu" });
                Console.WriteLine("vk(Menu)=0x" + vk.ToString("X2") + " expect=0x5D " + (vk == 0x5D ? "PASS" : "FAIL"));

                using (var f = new MainForm(false))
                {
                    f.Show();
                    Application.DoEvents();
                    ForceForeground(f.Handle);
                    System.Threading.Thread.Sleep(300);
                    Application.DoEvents();
                    f.SelectProfileForTest(0);
                    var box = f.KeyBoxForTest("A");
                    box.Focus();
                    f.SetCaptureModeForTest(true);
                    SendMessage(box.Handle, 0x0100 /*WM_KEYDOWN*/, (IntPtr)0x5D, IntPtr.Zero);
                    Application.DoEvents();
                    Console.WriteLine("capture-menu text='" + box.Text + "' "
                        + (string.Equals(box.Text, "Menu", StringComparison.OrdinalIgnoreCase) ? "PASS" : "FAIL"));
                    f.SetCaptureModeForTest(false);
                }

                // 注入这层依赖真实 SendInput：受限/低完整性下会被吞掉，空了就只提示不判错
                KeyProbe.Install();
                var inj = new Injector();
                inj.Set("m", "Menu", true);
                System.Threading.Thread.Sleep(150);
                Application.DoEvents();
                inj.Set("m", "Menu", false);
                System.Threading.Thread.Sleep(120);
                Application.DoEvents();
                KeyProbe.Uninstall();
                string seq = string.Join(" ", KeyProbe.Events);
                Console.WriteLine("menu-sequence=" + (seq.Length == 0 ? "(空，SendInput 被系统拒绝)" : seq)
                    + (seq.Length == 0 ? "" : (seq.Contains("5DD") && seq.Contains("5DU") ? " PASS" : " FAIL")));
                return;
            }

            // 菜单键探针：确认 0x5D 的扫描码，以及注入后目标窗口到底收到什么消息
            if (args != null && args.Length == 1 && args[0] == "--menu-probe")
            {
                Console.WriteLine("mapvk(0x5D, VK_TO_VSC)=0x" + Native.MapVirtualKey(0x5D, 0).ToString("X2"));
                Console.WriteLine("mapvk(0x5D, VK_TO_VSC_EX)=0x" + Native.MapVirtualKey(0x5D, 4).ToString("X2"));
                using (var f = new MenuProbeForm())
                {
                    f.Show();
                    ForceForeground(f.Handle);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(150);
                    Native.SendKey(0x5D, false);
                    Console.WriteLine("sent down, IsKeyDown=" + Native.IsKeyDown(0x5D));
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(150);
                    Native.SendKey(0x5D, true);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(100);
                    Console.WriteLine("apps-keydown=" + f.AppsDown + " context-menu-msgs=" + f.ContextMenuMsgs);
                }
                return;
            }

            if (args != null && args.Length == 1 && args[0] == "--hid-caps")
            {
                HidProbe.DumpCaps();
                return;
            }

            // 直接读手柄 HID 报文：确认 Raw Input 收不到时，是打不开还是没数据
            if (args != null && args.Length >= 1 && args[0] == "--hid-read")
            {
                double sec = 20;
                if (args.Length >= 2) double.TryParse(args[1], out sec);
                HidProbe.ReadTest(sec);
                return;
            }

            // HID 原始按钮探针：XInput 不报的键（分享键）只能从 HID 层看。
            // 同时打印 XInput 按键位，方便对照「同一个键在两层里各是什么样」。
            if (args != null && args.Length >= 1 && args[0] == "--hid-probe")
            {
                double sec = 20;
                if (args.Length >= 2) double.TryParse(args[1], out sec);
                HidProbe.Run(sec);
                return;
            }

            // 按住式组合键自检：解析写法 + 用伪造时间戳驱动计时，确认「按住 N 秒才触发一次、松开重置」
            if (args != null && args.Length == 1 && args[0] == "--hold-combo-test")
            {
                foreach (var s in new[] { "Start+Back@1", "Start+Back", "Start+Back@500ms", "Start+Back@0.3",
                                          "Back+start@1", "Start+Back＠１", "Ｓｔａｒｔ＋Ｂａｃｋ＠１",
                                          "TogglePause", "Start", "Start+Foo", "", "Start+Back@1.5" })
                {
                    var c = MapperEngine.ParseCombo(s);
                    Console.WriteLine("parse '" + s + "' -> mask=0x" + c.Mask.ToString("X4") + " ms=" + c.Ms);
                }
                var eng = new MapperEngine();
                string spec = "Start+Back@1";
                var mi = typeof(MapperEngine).GetMethod("ComboStep",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                long f = System.Diagnostics.Stopwatch.Frequency;
                long t0 = 1000000000L;
                uint both = 0x0010u | 0x0020u;
                Func<uint, double, bool> step = (btns, sec) =>
                    (bool)mi.Invoke(eng, new object[] { spec, btns, t0 + (long)(sec * f) });
                Console.WriteLine("t=0.0 both      -> " + step(both, 0.0) + " paused=" + eng.Paused);
                Console.WriteLine("t=0.5 both      -> " + step(both, 0.5) + " paused=" + eng.Paused);
                Console.WriteLine("t=1.4 both      -> " + step(both, 1.4) + " paused=" + eng.Paused);
                Console.WriteLine("t=1.5 both      -> " + step(both, 1.5) + " paused=" + eng.Paused);
                Console.WriteLine("t=3.0 仍按住    -> " + step(both, 3.0) + " paused=" + eng.Paused);
                Console.WriteLine("t=4.0 松开      -> " + step(0x0010u, 4.0) + " paused=" + eng.Paused);
                Console.WriteLine("t=5.0 再按住    -> " + step(both, 5.0) + " paused=" + eng.Paused);
                Console.WriteLine("t=6.3 再等 1.3s -> " + step(both, 6.3) + " paused=" + eng.Paused);

                // 只填在桌面配置里也要对游戏配置生效（它是全局开关，不是某条的私有设置）
                var eng2 = new MapperEngine
                {
                    Profiles = new List<Profile>
                    {
                        new Profile { Name = "桌面", MatchMode = "Desktop", Map = new Mapping { PauseCombo = "Start+Back@1" } },
                        new Profile { Name = "游戏", MatchMode = "Process", ProcessName = "x", Map = new Mapping() }
                    }
                };
                var rm = typeof(MapperEngine).GetMethod("ResolveComboSpec",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var gameMap = ProfileMapping.EffectiveMap(eng2.Profiles[1], eng2.Profiles);
                Console.WriteLine("fallback: 游戏配置的 PauseCombo='' -> 解析成 '"
                    + rm.Invoke(eng2, new object[] { gameMap }) + "'");

                // 界面联动：文本框改了要真的写进 profiles.json（快捷键填了却没存等于没配）
                string dir = Path.Combine(Path.GetTempPath(), "mycontrollercompanion-combo");
                Directory.CreateDirectory(dir);
                string store = Path.Combine(dir, "profiles.json");
                ProfilesStore.Save(store, new List<Profile>
                {
                    new Profile { Name = "桌面", MatchMode = "Desktop", Map = MainForm.DefaultDesktopMap() }
                });
                Environment.SetEnvironmentVariable("MYCONTROLLERCOMPANION_STORE", store);
                using (var mf = new MainForm(false))
                {
                    mf.Show();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(300);
                    Application.DoEvents();
                    mf.SelectProfileForTest(0);
                    mf.SetPauseComboForTest("Start+Back@1");
                    System.Threading.Thread.Sleep(200);
                    Application.DoEvents();
                    string saved = ProfilesStore.Load(store)[0].Map.PauseCombo;
                    Console.WriteLine("ui: text='" + mf.PauseComboForTest + "' saved='" + saved + "'");
                }
                return;
            }

            // 顺序组合键自检：确认 [seq]A+B(pulse:N,间隔) 的解析结果与「A 一直按住、B 点按」的注入状态
            if (args != null && args.Length == 1 && args[0] == "--seq-test")
            {
                foreach (var s in new[] { "[seq]Alt+Tab(pulse:2,2s)", "Alt+Tab(pulse:2,2s)", "[seq]Alt+Tab",
                                          "[seq]Ctrl+Alt+Del(pulse:1,500ms)" })
                {
                    var a = KeyAction.Parse(s);
                    Console.WriteLine("parse '" + s + "' seq=" + a.Seq + " pulse=" + a.PulseCount
                        + " interval=" + a.PulseIntervalMs + "ms tokens=" + string.Join("+", a.Tokens));
                }
                // shell 遮罩不该被当成全屏应用（Alt+Tab 一闪而过的根因）
                foreach (var c in new[] { "XamlExplorerHostIslandWindow", "MultitaskingViewFrame",
                                          "Windows.UI.Core.CoreWindow", "CabinetWClass", "Chrome_WidgetWin_1", "" })
                    Console.WriteLine("IsShellOverlay('" + c + "')=" + MapperEngine.IsShellOverlay(c));

                // 注入状态：Alt 应为「按住」，Tab 只点按，且脉冲排了一次
                var inj = new Injector();
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var refs = (System.Collections.IDictionary)typeof(Injector).GetField("_keyRefs", flags).GetValue(inj);
                var keys = (System.Collections.IDictionary)typeof(Injector).GetField("_tagKeys", flags).GetValue(inj);
                var pulses = (System.Collections.IDictionary)typeof(Injector).GetField("_pulses", flags).GetValue(inj);
                inj.Set("btn.Y", "[seq]Alt+Tab(pulse:2,2s)", true);
                int altRef = refs.Contains((byte)0x12) ? (int)refs[(byte)0x12] : 0;
                int tabRef = refs.Contains((byte)0x09) ? (int)refs[(byte)0x09] : 0;
                var tagKeys = (System.Collections.Generic.List<byte>)keys["btn.Y"];
                Console.WriteLine("注入后: alt-ref=" + altRef + " tab-ref=" + tabRef
                    + " tag-keys=[" + string.Join(",", tagKeys.ConvertAll(b => "0x" + b.ToString("X2"))) + "]"
                    + " pulses=" + pulses.Count);
                Console.WriteLine("         → Alt 按住=" + (altRef == 1) + "（Tab 抬起后仍按住）"
                    + "，Tab 未按住=" + (tabRef == 0));
                inj.Set("btn.Y", "[seq]Alt+Tab(pulse:2,2s)", false);
                Console.WriteLine("松开按钮后: alt-ref=" + (refs.Contains((byte)0x12) ? (int)refs[(byte)0x12] : 0)
                    + " pulses=" + pulses.Count);
                return;
            }

            // 手柄原始按钮探针：认不出的按键按一下，看哪一位变了；只剩 0x0800 没有公开含义（可能是分享键）
            if (args != null && args.Length >= 1 && args[0] == "--pad-raw")
            {
                double seconds = 10;
                if (args.Length >= 2) double.TryParse(args[1], out seconds);
                Console.WriteLine("监听手柄原始按键 " + seconds.ToString("0") + " 秒，按一下要确认的键（Ctrl+C 可提前结束）");
                Console.WriteLine("xinput=" + XInputLib.TryLoad() + " guide-support=" + XInputLib.HasGuideSupport);
                uint last = 0;
                bool had = false;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < seconds)
                {
                    XINPUT_STATE st;
                    if (XInputLib.Get(0, out st) == 0)
                    {
                        uint b = st.Gamepad.wButtons;
                        XINPUT_STATE ex;
                        if (XInputLib.HasGuideSupport && XInputLib.GetEx(0, out ex) == 0) b |= ex.Gamepad.wButtons & 0x0400u;
                        if (!had || b != last)
                        {
                            had = true; last = b;
                            Console.WriteLine("t=" + sw.Elapsed.TotalSeconds.ToString("0.0") + "s buttons=0x" + b.ToString("X4")
                                + " " + DecodePadBits(b));
                        }
                    }
                    System.Threading.Thread.Sleep(16);
                }
                return;
            }

            if (args != null && args.Length == 1 && args[0] == "--guide-probe")
            {
                Console.WriteLine("guide-support=" + XInputLib.HasGuideSupport);
                XINPUT_STATE s;
                uint r = XInputLib.GetEx(0, out s);
                Console.WriteLine("getex-result=" + r + " buttons=0x" + s.Gamepad.wButtons.ToString("X4"));
                return;
            }

            if (args != null && args.Length == 1 && args[0] == "--special-test")
            {
                var eng = new MapperEngine();
                var p = new Profile { Name = "特殊动作测试", MatchMode = "Desktop", Map = new Mapping { A = "SetDisable", B = "TriggerEnable" } };
                eng.Profiles = new System.Collections.Generic.List<Profile> { p };
                var mi = typeof(MapperEngine).GetMethod("ApplySpecial",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                mi.Invoke(eng, new object[] { p, "SetDisable" });
                Console.WriteLine("after SetDisable enabled=" + p.Enabled);
                mi.Invoke(eng, new object[] { p, "TriggerEnable" });
                Console.WriteLine("after TriggerEnable enabled=" + p.Enabled);
                mi.Invoke(eng, new object[] { p, "SetEnable" });
                Console.WriteLine("after SetEnable enabled=" + p.Enabled);
                // 透传动作不该产生任何按键注册（对比一个普通映射）
                var inj = new Injector();
                var tagKeys = typeof(Injector).GetField("_tagKeys",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var dict = (System.Collections.IDictionary)tagKeys.GetValue(inj);
                inj.Set("p", "Pass", true);
                var passList = (System.Collections.Generic.List<byte>)dict["p"];
                inj.Set("q", "A", true);
                var normalList = (System.Collections.Generic.List<byte>)dict["q"];
                Console.WriteLine("pass-keys=" + passList.Count + " normal-keys=" + normalList.Count);
                return;
            }

            if (args != null && args.Length == 1 && args[0] == "--profile-map-test")
            {
                string result = ProfileMappingTests.Run();
                Console.WriteLine(result);
                return;
            }

            EnsureAppInitialized();

            // 开机自启动用：只驻留托盘，不弹主窗
            if (args != null && args.Length >= 1 && args[0] == "--tray")
            {
                RunApp(SettingsStore.Load(SettingsStore.DefaultFile()), false, true);
                return;
            }

            // 下拉候选点击自检：直接往 ListBox 发鼠标消息，确认「点一下真能把键填进去」
            if (args != null && args.Length == 1 && args[0] == "--dropdown-test")
            {
                using (var f = new MainForm(false))
                {
                    f.Show();
                    Application.DoEvents();
                    ForceForeground(f.Handle);
                    System.Threading.Thread.Sleep(400);
                    Application.DoEvents();
                    f.SelectProfileForTest(0);
                    KeyTextBox.TraceEnabled = true;
                    var box = f.KeyBoxForTest("A");
                    if (box == null) { Console.WriteLine("box=null"); return; }
                    box.Focus();
                    Console.WriteLine("box-focused=" + box.Focused + " form-active=" + (Form.ActiveForm == f));
                    box.Text = "En";
                    box.SelectionStart = box.Text.Length;
                    Application.DoEvents();
                    var lb = KeyTextBox.ListForTest;
                    Console.WriteLine("visible=" + KeyTextBox.VisibleForTest + " items=" + lb.Items.Count
                        + " first=" + (lb.Items.Count > 0 ? lb.Items[0].ToString() : "-"));
                    if (lb.Items.Count > 0)
                    {
                        int x = 6, y = Math.Max(4, lb.ItemHeight / 2);
                        IntPtr lp = (IntPtr)((y << 16) | (x & 0xFFFF));
                        SendMessage(lb.Handle, 0x0201, (IntPtr)1, lp);
                        Application.DoEvents();
                        Console.WriteLine("after-down: visible=" + KeyTextBox.VisibleForTest + " text='" + box.Text + "'");
                        SendMessage(lb.Handle, 0x0202, IntPtr.Zero, lp);
                        Application.DoEvents();
                        Console.WriteLine("after-up: visible=" + KeyTextBox.VisibleForTest
                            + " text='" + box.Text + "' box-focused=" + box.Focused
                            + " list-focused=" + lb.Focused);
                    }

                    // 第二轮：走真实鼠标事件（SetCursorPos + mouse_event），连激活/聚焦整条链一起验
                    box.Focus();
                    box.Text = "En";
                    box.SelectionStart = box.Text.Length;
                    Application.DoEvents();
                    Console.WriteLine("real: visible=" + KeyTextBox.VisibleForTest + " text='" + box.Text + "'");
                    if (KeyTextBox.VisibleForTest && lb.Items.Count > 0)
                    {
                        var r = lb.GetItemRectangle(0);
                        var sp = lb.PointToScreen(new System.Drawing.Point(5, r.Top + Math.Max(2, r.Height / 2)));
                        SetCursorPos(sp.X, sp.Y);
                        var ck = new POINT();
                        GetCursorPos(out ck);
                        if (ck.X != sp.X || ck.Y != sp.Y)
                        {
                            // 受限/低完整性下 SetCursorPos 会被吞掉，这时绝不能乱发鼠标事件，
                            // 否则点到的是光标真实所在位置的别的窗口
                            Console.WriteLine("real: skipped (SetCursorPos blocked, cursor=" + ck.X + "," + ck.Y + ")");
                        }
                        else
                        {
                            mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);   // LEFTDOWN
                            System.Threading.Thread.Sleep(80);
                            Application.DoEvents();
                            Console.WriteLine("real-down: visible=" + KeyTextBox.VisibleForTest + " text='" + box.Text + "'");
                            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);   // LEFTUP
                            System.Threading.Thread.Sleep(150);
                            Application.DoEvents();
                            Console.WriteLine("real-up: visible=" + KeyTextBox.VisibleForTest
                                + " text='" + box.Text + "' box-focused=" + box.Focused);
                        }
                    }

                    // 第三轮：点界面空白处应当收起（走消息队列，能经过 IMessageFilter）
                    box.Focus();
                    box.Text = "En";
                    box.SelectionStart = box.Text.Length;
                    Application.DoEvents();
                    bool shownBefore = KeyTextBox.VisibleForTest;
                    IntPtr bg = (IntPtr)((300 << 16) | 300);
                    PostMessage(f.Handle, 0x0201, (IntPtr)1, bg);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(50);
                    Application.DoEvents();
                    Console.WriteLine("click-away: before=" + shownBefore + " after=" + KeyTextBox.VisibleForTest);

                    // 第四轮：整框模板（[seq]Alt+Tab）点选后应当整框替换
                    box.Focus();
                    box.Text = "Alt+Ta";
                    box.SelectionStart = box.Text.Length;
                    Application.DoEvents();
                    int tplIndex = -1;
                    for (int i = 0; i < lb.Items.Count; i++)
                        if (lb.Items[i].ToString().IndexOf("[seq]", StringComparison.Ordinal) >= 0) { tplIndex = i; break; }
                    Console.WriteLine("template: visible=" + KeyTextBox.VisibleForTest + " items=" + lb.Items.Count
                        + " index=" + tplIndex);
                    if (KeyTextBox.VisibleForTest && tplIndex >= 0)
                    {
                        var r2 = lb.GetItemRectangle(tplIndex);
                        int yy = r2.Top + Math.Max(2, r2.Height / 2);
                        IntPtr lp2 = (IntPtr)((yy << 16) | (6 & 0xFFFF));
                        SendMessage(lb.Handle, 0x0201, (IntPtr)1, lp2);
                        Application.DoEvents();
                        SendMessage(lb.Handle, 0x0202, IntPtr.Zero, lp2);
                        Application.DoEvents();
                        Console.WriteLine("template-result: text='" + box.Text + "' visible=" + KeyTextBox.VisibleForTest);
                    }

                    // 第五轮：捕获模式下，空框按退格 → 不直接填值，弹「Backspace」候选
                    f.SetCaptureModeForTest(true);
                    box.Focus();
                    box.Text = "";
                    Application.DoEvents();
                    SendMessage(box.Handle, 0x0100 /*WM_KEYDOWN*/, (IntPtr)0x08 /*VK_BACK*/, IntPtr.Zero);
                    Application.DoEvents();
                    Console.WriteLine("backspace-capture: visible=" + KeyTextBox.VisibleForTest
                        + " items=" + lb.Items.Count + " first=" + (lb.Items.Count > 0 ? lb.Items[0].ToString() : "-")
                        + " text='" + box.Text + "'");
                    if (KeyTextBox.VisibleForTest && lb.Items.Count > 0)
                    {
                        IntPtr lp3 = (IntPtr)((Math.Max(4, lb.ItemHeight / 2) << 16) | (6 & 0xFFFF));
                        SendMessage(lb.Handle, 0x0201, (IntPtr)1, lp3);
                        Application.DoEvents();
                        SendMessage(lb.Handle, 0x0202, IntPtr.Zero, lp3);
                        Application.DoEvents();
                        Console.WriteLine("backspace-pick: text='" + box.Text + "' visible=" + KeyTextBox.VisibleForTest);
                    }
                    f.SetCaptureModeForTest(false);

                    // 第六轮：✋ 单独捕获（只填这一框，失焦后按钮弹起）
                    Console.WriteLine("capture-buttons=" + f.CaptureButtonCountForTest + " boxes=" + f.BoxCountForTest);
                    var boxB = f.KeyBoxForTest("B");
                    f.ClickCaptureButtonForTest("B");
                    Console.WriteLine("after-click-B: " + f.CaptureStateForTest());
                    SendMessage(boxB.Handle, 0x0100 /*WM_KEYDOWN*/, (IntPtr)'Z', IntPtr.Zero);
                    SendMessage(boxB.Handle, 0x0101 /*WM_KEYUP*/, (IntPtr)'Z', IntPtr.Zero);
                    Application.DoEvents();
                    Console.WriteLine("captured-B: text='" + boxB.Text + "' " + f.CaptureStateForTest());

                    // 第七轮：全局「捕获一个」：按一个键，松开后跳到下一个框
                    f.SetCaptureModeForTest(true);
                    var boxA2 = f.KeyBoxForTest("A");
                    boxA2.Focus();
                    Application.DoEvents();
                    SendMessage(boxA2.Handle, 0x0100, (IntPtr)'Q', IntPtr.Zero);
                    SendMessage(boxA2.Handle, 0x0101, (IntPtr)'Q', IntPtr.Zero);
                    Application.DoEvents();
                    Console.WriteLine("capture-one: A='" + boxA2.Text + "' B='" + boxB.Text + "' " + f.CaptureStateForTest());
                    f.SetCaptureModeForTest(false);
                }
                return;
            }

            // 布局自检：真实建窗后切换「并列/单视图」，打印实际宽度和最小宽度；
            // 并试图把窗口缩到低于最小宽度，确认被夹住。
            if (args != null && args.Length == 1 && args[0] == "--layout-test")
            {
                using (var f = new MainForm(false))
                {
                    f.Show();
                    Application.DoEvents();
                    // 等状态定时器跑完一次，标题栏才会带上手柄/生效配置
                    System.Threading.Thread.Sleep(700);
                    Application.DoEvents();
                    Console.WriteLine("split: width=" + f.Width + " min=" + f.MinimumSize.Width + " title=" + f.Text);
                    Console.WriteLine("recent: " + f.RecentLayoutForTest);
                    Console.WriteLine("proc-row: " + f.ProcRowForTest);
                    var dm = MainForm.DefaultDesktopMap();
                    var fm = MainForm.DefaultFullscreenMap();
                    Console.WriteLine("defaults: desktop(A=" + dm.A + " Y=" + dm.Y + " move=" + dm.MoveKeys
                        + " dpad=" + dm.DpadMove + " speed=" + dm.MouseSpeed + " guide=" + dm.Guide + ")"
                        + " full(A=" + fm.A + " Y=" + fm.Y + " move=" + fm.MoveKeys + " repeat=" + fm.KeyRepeat + ")");
                    // 手柄检测器：塞一份假输入（A + 十字键右 + LB，LT 200，左右摇杆各推一边）
                    f.SetLiveForTest(0x1000 | 0x0008 | 0x0100, 200, 0, 20000, 12000, -18000, -15000);
                    SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-live.png"));
                    Console.WriteLine("split-toggle(before)=" + f.SplitToggleForTest);
                    f.ClickSplitToggleForTest();
                    Console.WriteLine("split-toggle(after collapse)=" + f.SplitToggleForTest + " width=" + f.Width);
                    SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-map-collapsed.png"));
                    f.ClickSplitToggleForTest();
                    Console.WriteLine("split-toggle(after expand)=" + f.SplitToggleForTest + " width=" + f.Width);
                    f.SelectProfileForTest(Math.Min(2, f.ProfileCountForTest - 1));
                    f.SetMatchModeForTest(0);
                    Console.WriteLine("match-mode(process): " + f.MatchModeUiForTest);
                    f.SetMatchModeForTest(1);
                    Console.WriteLine("match-mode(window): " + f.MatchModeUiForTest);
                    f.SelectProfileForTest(0);
                    f.FeedHistoryForTest(
                        "切换记录：配置 桌面 → 全屏默认应用；窗口「UnityPlayer.exe」→「SampleGame.exe」；sample=12:01:02",
                        "切换记录：配置 SampleGame.exe → 一个名字特别特别长的自定义配置方案；窗口「SampleGame.exe」→「AnotherGame.exe」；sample=12:03:04",
                        "切换记录：前台窗口「桌面」→「MyControllerCompanion 手柄映射 — 桌面 · 手柄已连接 · 前台: Code」；sample=12:05:06",
                        "切换记录：配置 桌面 → 全屏默认应用；窗口「a.exe」→「b.exe」；sample=12:07:08");
                    Console.WriteLine("recent-after-feed: " + f.RecentLayoutForTest);
                    f.DragRecentColumnForTest(2, 1500);
                    Console.WriteLine("recent-after-drag: " + f.RecentLayoutForTest);
                    f.Width += 200;
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(60);
                    Application.DoEvents();
                    Console.WriteLine("recent-after-resize: " + f.RecentLayoutForTest);
                    f.Width -= 200;
                    Application.DoEvents();
                    Console.WriteLine("sliders(before)=" + f.SlidersForTest + " disk=" + f.SavedSliderValuesForTest());
                    f.DragSliderForTest("deadzone", 0.35);
                    f.DragSliderForTest("mouse", 1500);
                    f.TypeSliderForTest("wheel", "12");
                    Console.WriteLine("sliders(after)=" + f.SlidersForTest + " disk=" + f.SavedSliderValuesForTest());
                    SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-recent.png"));
                    Console.WriteLine("profiles=" + f.ProfileCountForTest + " first=" + f.ProfileNameForTest(0));
                    SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-split.png"));
                    f.SetLayoutModeForTest(1);
                    Console.WriteLine("single: width=" + f.Width + " min=" + f.MinimumSize.Width);
                    SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-single.png"));
                    f.Width = 100;
                    Application.DoEvents();
                    Console.WriteLine("single-clamped: width=" + f.Width);
                    SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-single-min.png"));
                    f.SetLayoutModeForTest(0);
                    Console.WriteLine("back: width=" + f.Width + " min=" + f.MinimumSize.Width);
                    SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-back.png"));
                    Console.WriteLine("delete-enabled(desktop)=" + f.DeleteEnabledForTest);
                    if (f.ProfileCountForTest > 2)
                    {
                        f.SelectProfileForTest(2);
                        Console.WriteLine("delete-enabled(process)=" + f.DeleteEnabledForTest);
                    }
                    f.SelectProfileForTest(0);
                    Console.WriteLine("desktop-A-enabled=" + f.MappingFieldEnabledForTest("A")
                        + " before=" + f.MappingTextForTest("A"));
                    f.SetMappingTextForTest("A", "F13");
                    Console.WriteLine("desktop-A after-edit: ui=" + f.MappingTextForTest("A")
                        + " disk=" + f.SavedDesktopAForTest());
                    Console.WriteLine("stick-roles(desktop)=" + f.StickRolesForTest());
                    f.SetCaptureModeForTest(true);
                    Console.WriteLine("mouse-hook-on=" + f.MouseHookInstalledForTest);
                    f.SetCaptureModeForTest(false);
                    Console.WriteLine("mouse-hook-off=" + f.MouseHookInstalledForTest);
                    f.ScrollConfigToBottomForTest();
                    SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-stick-settings.png"));
                    f.SetWheelStickForTest(2);
                    Console.WriteLine("wheel-saved(desktop)=" + f.SavedWheelForTest());
                    Console.WriteLine("autostart(before)=" + f.AutostartEnabledForTest);
                    f.SetAutostartForTest(true);
                    Console.WriteLine("autostart(enabled)=" + f.AutostartEnabledForTest);
                    f.SetAutostartForTest(false);
                    Console.WriteLine("autostart(disabled)=" + f.AutostartEnabledForTest
                        + " error='" + f.AutostartErrorForTest + "'");
                    Console.WriteLine("pad-status=" + f.PadStatusTextForTest);
                    Console.WriteLine("dpad-DDown-enabled(base)=" + f.DpadFieldEnabledForTest("DDown"));
                    f.SetDpadMoveForTest(true);
                    Console.WriteLine("dpad-DDown-enabled(dpad-move)=" + f.DpadFieldEnabledForTest("DDown"));
                    f.SetDpadMoveForTest(false);
                    Console.WriteLine("dpad-DDown-enabled(restored)=" + f.DpadFieldEnabledForTest("DDown"));
                    Console.WriteLine("pause-light(running)=" + f.PauseLightForTest);
                    Console.WriteLine("button-rows=" + f.ButtonRowNamesForTest);
                    f.SetPausedForTest(true);
                    Console.WriteLine("pause-light(paused)=" + f.PauseLightForTest + " checked=" + f.PauseCheckedForTest);
                    SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-paused.png"));
                    f.SetPausedForTest(false);
                }
                return;
            }

            // README 截图：只截客户区（不带标题栏），配演示配置跑一遍，产出可直接放进文档的图
            if (args != null && args.Length >= 1 && args[0] == "--screenshot")
            {
                string dir = args.Length >= 2 ? args[1] : Directory.GetCurrentDirectory();
                Directory.CreateDirectory(dir);
                using (var f = new MainForm(false))
                {
                    f.Show();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(700);
                    Application.DoEvents();
                    f.SelectProfileForTest(0);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(120);
                    Application.DoEvents();
                    SaveShotClient(f, Path.Combine(dir, "screenshot.png"));
                    Console.WriteLine("button-rows=" + f.ButtonRowNamesForTest);
                    // 按键行在配置表末尾：滚到底再截一张，确认新加的键位行真的建出来了
                    f.ScrollConfigToBottomForTest();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(120);
                    Application.DoEvents();
                    SaveShotClient(f, Path.Combine(dir, "config-bottom.png"));
                    // 手柄按下时的实时高亮：A + 十字键右 + LB，LT 压到一半，左右摇杆各推一边
                    f.SetLiveForTest(0x1000 | 0x0008 | 0x0100, 200, 0, 20000, 12000, -18000, -15000);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(150);
                    Application.DoEvents();
                    var map = f.MapBoundsInClient;
                    if (map.Width > 0 && map.Height > 0)
                        SaveShotClient(f, Path.Combine(dir, "map.png"), map);
                    Console.WriteLine("screenshot dir=" + dir + " profiles=" + f.ProfileCountForTest);
                }
                return;
            }

            // 置顶对照实验：普通窗体上设 TOPMOST 到底能不能落到扩展样式里
            if (args != null && args.Length == 1 && args[0] == "--topmost-probe")
            {
                // 逐个属性叠上去，看是哪一个让 TOPMOST 失效
                TopMostCase("plain");
                TopMostCase("borderless", f => f.FormBorderStyle = FormBorderStyle.None);
                TopMostCase("no-taskbar", f => f.ShowInTaskbar = false);
                TopMostCase("opacity", f => f.Opacity = 0.6);
                TopMostCase("opacity+no-taskbar", f => { f.Opacity = 0.6; f.ShowInTaskbar = false; });
                TopMostCase("noactivate", f =>
                {
                    long ex = GetWindowLongPtr(f.Handle, -20).ToInt64();
                    SetWindowLongPtr(f.Handle, -20, new IntPtr(ex | 0x08000020L | 0x80L));
                });
                return;
            }

            // 全局开关的屏上提示：量位置/尺寸/扩展样式，并截桌面合成后的实际效果
            // （关键项是「不抢焦点」——抢了前台窗口就会把配置匹配带跑）
            if (args != null && args.Length == 1 && args[0] == "--osd-test")
            {
                string dir = Path.Combine(Path.GetTempPath(), "mycontrollercompanion-osd");
                Directory.CreateDirectory(dir);
                IntPtr fgBefore = Native.GetForegroundWindow();
                Console.WriteLine("foreground-before=0x" + fgBefore.ToInt64().ToString("X"));
                DumpToast("paused", "映射已暂停", "全部按键与鼠标停止注入 · 再按一次恢复",
                    System.Drawing.Color.FromArgb(255, 176, 32), Path.Combine(dir, "osd-paused.png"), fgBefore);
                DumpToast("resumed", "映射已恢复", "按当前命中配置继续注入",
                    System.Drawing.Color.FromArgb(74, 222, 128), Path.Combine(dir, "osd-resumed.png"), fgBefore);
                // 淡出之后窗口要自己收掉，不能留一个看不见的置顶窗挂在最前面
                var fade = System.Diagnostics.Stopwatch.StartNew();
                while (fade.ElapsedMilliseconds < 2400) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                Console.WriteLine("after-fade: live=" + (OsdOverlay.CurrentForTest != null));
                return;
            }

            // 联动自检：顶栏勾选 → 引擎 SetPaused → PausedChanged → 屏上提示，这条链到底通不通
            if (args != null && args.Length == 1 && args[0] == "--osd-wire-test")
            {
                string dir = Path.Combine(Path.GetTempPath(), "mycontrollercompanion-osd");
                Directory.CreateDirectory(dir);
                string store = Path.Combine(dir, "wire-profiles.json");
                ProfilesStore.Save(store, new List<Profile>
                {
                    new Profile { Name = "桌面", MatchMode = "Desktop", Map = MainForm.DefaultDesktopMap() }
                });
                Environment.SetEnvironmentVariable("MYCONTROLLERCOMPANION_STORE", store);
                using (var f = new MainForm(false))
                {
                    f.Show();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(600);
                    Application.DoEvents();
                    Console.WriteLine("before: paused=" + f.PauseCheckedForTest + " toast=" + (OsdOverlay.CurrentForTest != null));
                    f.SetPausedForTest(true);
                    System.Threading.Thread.Sleep(150);
                    Application.DoEvents();
                    var osd = OsdOverlay.CurrentForTest;
                    Console.WriteLine("after-on: paused=" + f.PauseCheckedForTest + " toast=" + (osd != null)
                        + " title='" + (osd != null ? osd.TitleForTest : "-") + "'"
                        + " hint='" + (osd != null ? osd.HintForTest : "-") + "'");
                    f.SetPausedForTest(false);
                    System.Threading.Thread.Sleep(150);
                    Application.DoEvents();
                    osd = OsdOverlay.CurrentForTest;
                    Console.WriteLine("after-off: paused=" + f.PauseCheckedForTest + " toast=" + (osd != null)
                        + " title='" + (osd != null ? osd.TitleForTest : "-") + "'");
                    if (osd != null) osd.CloseForTest();
                }
                return;
            }

            // 最小化启动自检：开机自启是「最小化到任务栏」，验证未还原时不布局、还原后补上布局
            if (args != null && args.Length == 1 && args[0] == "--minimize-test")
            {
                using (var f = new MainForm(false))
                {
                    f.WindowState = FormWindowState.Minimized;
                    f.Show();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(400);
                    Application.DoEvents();
                    Console.WriteLine("minimized: " + f.MinimizeStateForTest + " layoutDone=" + f.LayoutDoneForTest);
                    f.WindowState = FormWindowState.Normal;
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(500);
                    Application.DoEvents();
                    Console.WriteLine("restored: " + f.MinimizeStateForTest + " layoutDone=" + f.LayoutDoneForTest);
                    Console.WriteLine("recent: " + f.RecentLayoutForTest);
                    SaveShotClient(f, Path.Combine(Path.GetTempPath(), "minimize-restored.png"));
                }
                return;
            }

            // 启动按钮自检：验证「未运行且有路径才出现 / 点了真拉起进程 / 跑一次能记住路径 / 路径失效时禁用」
            if (args != null && args.Length == 1 && args[0] == "--launch-test")
            {
                string dir = Path.Combine(Path.GetTempPath(), "mycontrollercompanion-launch-test");
                Directory.CreateDirectory(dir);
                string store = Path.Combine(dir, "profiles.json");
                // whoami 不带参数会立刻自己退出，不弹窗口，返回值里有 pid 就能证明进程真被拉起
                string target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "whoami.exe");

                var list = new List<Profile>
                {
                    new Profile { Name = "桌面", MatchMode = "Desktop", Map = MainForm.DefaultDesktopMap() },
                    new Profile { Name = "示例游戏", MatchMode = "Process", ProcessName = "hello", ExePath = target, Map = MainForm.DefaultDesktopMap() }
                };
                // 自己起一个记事本当「正跑着的进程」：路径拿得到，结束时也能直接关掉
                System.Diagnostics.Process sample = null;
                string sampleProc = "", sampleExe = "";
                try
                {
                    string notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
                    sample = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = notepad, UseShellExecute = true });
                    for (int i = 0; i < 50 && sample != null; i++)
                    {
                        sample.Refresh();
                        if (sample.MainWindowHandle != IntPtr.Zero) break;
                        System.Threading.Thread.Sleep(100);
                    }
                    sampleProc = "notepad";
                    sampleExe = sample.MainModule.FileName;
                }
                catch (Exception ex) { Console.WriteLine("sample-spawn-failed: " + ex.Message); }
                if (sampleProc.Length > 0)
                    list.Add(new Profile { Name = "自动记录", MatchMode = "Process", ProcessName = sampleProc, ExePath = "", Map = MainForm.DefaultDesktopMap() });
                list.Add(new Profile { Name = "路径失效", MatchMode = "Process", ProcessName = "nope", ExePath = Path.Combine(dir, "missing.exe"), Map = MainForm.DefaultDesktopMap() });
                int idxLaunch = list.FindIndex(x => x.Name == "示例游戏");
                int idxAuto = list.FindIndex(x => x.Name == "自动记录");
                int idxMissing = list.FindIndex(x => x.Name == "路径失效");
                ProfilesStore.Save(store, list);
                Environment.SetEnvironmentVariable("MYCONTROLLERCOMPANION_STORE", store);

                using (var f = new MainForm(false))
                {
                    f.Show();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(700);
                    Application.DoEvents();
                    f.SelectProfileForTest(idxLaunch);
                    Application.DoEvents();
                    Console.WriteLine("launch-btn(before)=" + f.LaunchButtonForTest);
                    Console.WriteLine("proc-row=" + f.ProcRowForTest);
                    System.Threading.Thread.Sleep(400);
                    Application.DoEvents();
                    Console.WriteLine("proc-row(late)=form=" + f.Width + " " + f.ProcRowForTest);
                    SaveShotClient(f, Path.Combine(dir, "launch.png"));
                    Console.WriteLine("launch-now=" + f.LaunchNowForTest());
                    if (idxAuto >= 0)
                    {
                        f.SelectProfileForTest(idxAuto);
                        Application.DoEvents();
                        Console.WriteLine("auto-record(before)=" + f.LaunchButtonForTest);
                        System.Threading.Thread.Sleep(1300);
                        Application.DoEvents();
                        Console.WriteLine("auto-record(after)=" + f.LaunchButtonForTest);
                        Console.WriteLine("auto-record(expect)='" + sampleExe + "'");
                    }
                    else Console.WriteLine("auto-record=SKIP (样本进程没起来)");
                    f.SelectProfileForTest(idxMissing);
                    Application.DoEvents();
                    Console.WriteLine("launch-btn(missing)=" + f.LaunchButtonForTest);
                    f.SelectProfileForTest(0);
                    Application.DoEvents();
                    Console.WriteLine("launch-btn(desktop)=" + f.LaunchButtonForTest);
                }
                try { if (sample != null && !sample.HasExited) sample.Kill(); } catch { }
                return;
            }

            // 长按连发自检：把 Down 注入到自己窗口的多行文本框，确认按住会不断下移。
            // 只验证「重复 keydown 确实到达应用层」，不依赖真实手柄。
            if (args != null && args.Length == 1 && args[0] == "--repeat-test")
            {
                using (var f = new Form { Width = 420, Height = 320, Text = "repeat-test" })
                {
                    var tb = new TextBox
                    {
                        Multiline = true,
                        Dock = DockStyle.Fill,
                        Font = new System.Drawing.Font("Consolas", 12f),
                        Text = string.Join("\r\n", new[] { "line 0", "line 1", "line 2", "line 3", "line 4", "line 5", "line 6", "line 7", "line 8", "line 9" })
                    };
                    f.Controls.Add(tb);
                    f.TopMost = true;
                    f.Show();
                    ForceForeground(f.Handle);
                    f.BringToFront();
                    f.Activate();
                    tb.Focus();
                    tb.SelectionStart = 0;
                    int keyDowns = 0, downs = 0;
                    tb.KeyDown += (s, e) => { if (e.KeyCode == Keys.Down) downs++; keyDowns++; };

                    // 同时挂低级键盘钩子：不依赖前台焦点也能数出「到底注入了几个 Down」
                    KeyProbe.Install();
                    var inj = new Injector();
                    inj.RepeatEnabled = true;
                    inj.RepeatDelayMs = 100;
                    inj.RepeatIntervalMs = 60;
                    inj.Set("t", "Down", true);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 900)
                    {
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(10);
                        inj.TickRepeat();
                    }
                    inj.Set("t", "Down", false);
                    Application.DoEvents();
                    KeyProbe.Uninstall();
                    int line = tb.GetLineFromCharIndex(tb.SelectionStart);
                    Console.WriteLine("repeat-test fg-is-form=" + (Native.GetForegroundWindow() == f.Handle)
                        + " injected-downs=" + KeyProbe.DownCount
                        + " caret-line=" + line + " keyDowns=" + keyDowns + " downKeys=" + downs
                        + " (900ms, delay100/interval60)");
                    Console.WriteLine(KeyProbe.DownCount >= 6 ? "PASS"
                        : (KeyProbe.DownCount == 0 ? "SKIP (SendInput 被系统拒绝)" : "FAIL"));
                }
                return;
            }

            // 全屏判定排查：列出 msedge / chrome 等可见窗口的矩形、客户区、样式
            if (args != null && args.Length == 2 && args[0] == "--fs-probe")
            {
                string want = args[1];
                int n = 0;
                Native.EnumWindows((h, l) =>
                {
                    if (!Native.IsWindowVisible(h)) return true;
                    uint pid;
                    Native.GetWindowThreadProcessId(h, out pid);
                    string proc = "";
                    try { proc = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { }
                    if (!string.Equals(proc, want, StringComparison.OrdinalIgnoreCase)) return true;
                    var sb = new System.Text.StringBuilder(256);
                    Native.GetWindowText(h, sb, 256);
                    if (sb.Length == 0) return true;
                    RECT r;
                    Native.GetWindowRect(h, out r);
                    RECT c = Native.GetClientScreenRect(h);
                    Console.WriteLine("proc=" + proc + " title=" + sb
                        + " style=0x" + Native.GetStyle(h).ToString("X8")
                        + " zoomed=" + Native.IsZoomed(h)
                        + " rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom
                        + " client=" + c.Left + "," + c.Top + "," + c.Right + "," + c.Bottom
                        + " fullscreen=" + MapperEngine.IsFullscreen(h));
                    n++;
                    return true;
                }, IntPtr.Zero);
                Console.WriteLine("matched=" + n);
                return;
            }

            // 全屏判定自检：无边框全屏 / 无边框最大化 / 有标题栏最大化 三种窗口
            if (args != null && args.Length == 1 && args[0] == "--fs-test")
            {
                void Report(string label, Form f)
                {
                    RECT r;
                    Native.GetWindowRect(f.Handle, out r);
                    RECT c = Native.GetClientScreenRect(f.Handle);
                    bool caption = (Native.GetStyle(f.Handle) & Native.WS_CAPTION) == Native.WS_CAPTION;
                    Console.WriteLine(label + " fullscreen=" + MapperEngine.IsFullscreen(f.Handle)
                        + " zoomed=" + Native.IsZoomed(f.Handle)
                        + " caption=" + caption
                        + " rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom
                        + " client=" + c.Left + "," + c.Top + "," + c.Right + "," + c.Bottom);
                }

                using (var f = new Form
                {
                    FormBorderStyle = FormBorderStyle.None,
                    StartPosition = FormStartPosition.Manual,
                    Bounds = Screen.PrimaryScreen.Bounds,
                    ShowInTaskbar = false,
                    TopMost = true
                })
                {
                    f.Show(); Application.DoEvents();
                    Report("borderless-fullscreen", f);
                    f.Hide();
                }
                using (var f = new Form
                {
                    FormBorderStyle = FormBorderStyle.None,
                    WindowState = FormWindowState.Maximized,
                    ShowInTaskbar = false
                })
                {
                    f.Show(); Application.DoEvents();
                    Report("borderless-maximized", f);
                    f.Hide();
                }
                using (var f = new Form { WindowState = FormWindowState.Maximized })
                {
                    f.Show(); Application.DoEvents();
                    Report("caption-maximized", f);
                    f.Hide();
                }
                return;
            }

            // 自检：只弹「拷贝键位」对话框，用来检查高 DPI 下的排版（不开主窗、不碰手柄）
            if (args != null && args.Length >= 1 && args[0] == "--dialog-test")
            {
                var list = ProfilesStore.Load(ProfilesStore.DefaultFile());
                Application.Run(new CopyMappingDialog(list.Count > 0 ? list[0].Name : "测试配置", list));
                return;
            }

            // 布局探针：渲染几种十字键配置的映射图，并把每条连线的起止点写进 txt
            if (args != null && args.Length >= 2 && args[0] == "--map-probe")
            {
                string dir = args[1];
                Directory.CreateDirectory(dir);
                var log = new StringBuilder();
                MapVisual.Trace = s => log.AppendLine(s);
                void Shot(string name, Mapping map)
                {
                    log.AppendLine("== " + name);
                    var v = new MapVisual();
                    v.SetProfile(name, map, false);
                    using (var bmp = v.RenderImage(760, 820))
                        bmp.Save(Path.Combine(dir, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                Shot("dpad-merge-arrows", new Mapping { DpadMove = true, MoveKeys = "arrows" });
                Shot("dpad-merge-wasd", new Mapping { DpadMove = true, MoveKeys = "wasd" });
                Shot("menu-key", new Mapping { Back = "Menu" });
                Shot("pass-action", new Mapping { A = "Pass", B = "Space", X = "None" });
                Shot("dpad-separate", new Mapping
                {
                    DpadMove = false,
                    DUp = "Up", DDown = "Down", DLeft = "Left", DRight = "Right"
                });
                File.WriteAllText(Path.Combine(dir, "links.txt"), log.ToString(), Encoding.UTF8);
                return;
            }

            // 自检模式：把每条配置的映射图离屏渲染成 PNG（不弹窗、不碰手柄）
            if (args != null && args.Length >= 2 && args[0] == "--selftest")
            {
                var dir = args[1];
                try
                {
                    Directory.CreateDirectory(dir);
                    var log = new StringBuilder();
                    var store = Environment.GetEnvironmentVariable("MYCONTROLLERCOMPANION_STORE") ?? ProfilesStore.DefaultFile();
                    var list = ProfilesStore.Load(store);
                    log.AppendLine("store=" + store + " profiles=" + list.Count);
                    for (int i = 0; i < list.Count; i++)
                    {
                        var v = new MapVisual();
                        v.SetProfile(list[i].Name, list[i].Map, false);
                        using (var bmp = v.RenderImage(760, 820))
                        {
                            var file = Path.Combine(dir, "map_" + i + ".png");
                            bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                            log.AppendLine(file + "  " + list[i].Name);
                        }
                    }
                    File.WriteAllText(Path.Combine(dir, "selftest.log"), log.ToString(), Encoding.UTF8);
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText(Path.Combine(dir, "selftest-error.txt"), ex.ToString(), Encoding.UTF8); } catch { }
                }
                return;
            }

            // WinExe 没有控制台：界面线程抛异常会让进程"无声消失"，症状看起来像程序自己退了。
            // 这里把三类未处理异常都落到日志里，否则只能靠猜。
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => CrashLog("ThreadException", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => CrashLog("UnhandledException", e.ExceptionObject as Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => CrashLog("UnobservedTask", e.Exception);
            Application.ApplicationExit += (s, e) => CrashLog("ApplicationExit requested (正常退出流程)", null);

            RunApp(SettingsStore.Load(SettingsStore.DefaultFile()),
                args != null && args.Length >= 1 && args[0] == "--map-collapsed", false);
        }

        // 自检窗口：统计 VK_APPS 的 KeyDown 与 WM_CONTEXTMENU（0x7B）
        private sealed class MenuProbeForm : Form
        {
            public int AppsDown;
            public int ContextMenuMsgs;

            public MenuProbeForm()
            {
                Width = 380;
                Height = 160;
                Text = "menu-probe";
                TopMost = true;
                KeyPreview = true;
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Apps) AppsDown++;
                base.OnKeyDown(e);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x007B) ContextMenuMsgs++;
                base.WndProc(ref m);
            }
        }

        // 自检分组表：改哪块就跑哪组，别每次全套
        //   ui    界面布局 / 候选下拉（会建窗口、存截图到当前目录）
        //   map   映射图渲染与连线几何
        //   input 注入与动作语法（会真的发键，别在有输入焦点的场景下跑）
        //   env   环境类探测（手柄 / 全屏判定 / 单实例等）
        private static System.Collections.Generic.List<string[]> TestGroup(string group)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "mycontrollercompanion-selftest");
            switch ((group ?? "").ToLowerInvariant())
            {
                case "ui":
                    return new System.Collections.Generic.List<string[]>
                    {
                        new[] { "--layout-test" },
                        new[] { "--dropdown-test" },
                        new[] { "--launch-test" },
                        new[] { "--minimize-test" },
                        new[] { "--osd-test" }
                    };
                case "map":
                    return new System.Collections.Generic.List<string[]>
                    {
                        new[] { "--profile-map-test" },
                        new[] { "--map-probe", tmp }
                    };
                case "input":
                    return new System.Collections.Generic.List<string[]>
                    {
                        new[] { "--pulse-test" },
                        new[] { "--combo-test" },
                        new[] { "--hold-combo-test" },
                        new[] { "--menu-test" },
                        new[] { "--special-test" },
                        new[] { "--repeat-test" }
                    };
                case "env":
                    return new System.Collections.Generic.List<string[]>
                    {
                        new[] { "--guide-probe" },
                        new[] { "--windows-test" }
                    };
                case "all":
                    var all = new System.Collections.Generic.List<string[]>();
                    all.AddRange(TestGroup("map"));
                    all.AddRange(TestGroup("input"));
                    all.AddRange(TestGroup("ui"));
                    all.AddRange(TestGroup("env"));
                    return all;
                default:
                    return null;
            }
        }

        // 单实例：默认开启。第二个实例不建窗口，只通知已运行实例把窗口唤到前台。
        private static void RunApp(AppSettings settings, bool startMapCollapsed, bool trayOnly)
        {
            Mutex mutex = null;
            EventWaitHandle wake = null;
            if (settings.SingleInstance)
            {
                bool createdNew;
                mutex = new Mutex(true, "MyControllerCompanion.SingleInstance", out createdNew);
                if (!createdNew)
                {
                    for (int i = 0; i < 10; i++)
                    {
                        try { using (var e = EventWaitHandle.OpenExisting("MyControllerCompanion.Wake")) { e.Set(); break; } }
                        catch { System.Threading.Thread.Sleep(100); }
                    }
                    return;
                }
                try
                {
                    bool created;
                    wake = new EventWaitHandle(false, EventResetMode.AutoReset, "MyControllerCompanion.Wake", out created);
                }
                catch { }
            }

            var form = new MainForm(startMapCollapsed, settings, trayOnly);
            if (wake != null)
            {
                var th = new System.Threading.Thread(() =>
                {
                    while (true)
                    {
                        wake.WaitOne();
                        if (form.IsDisposed) return;
                        try { form.BeginInvoke(new Action(form.ShowFromOtherInstance)); } catch { }
                    }
                }) { IsBackground = true };
                th.Start();
            }

            // 开机自启（--tray）：窗口直接最小化进任务栏，不占屏幕，但一眼能看出它在跑
            if (trayOnly)
            {
                form.WindowState = FormWindowState.Minimized;
                form.ShowInTaskbar = true;
                Application.Run(form);
            }
            else Application.Run(form);

            try { wake?.Set(); } catch { }
            try { mutex?.ReleaseMutex(); } catch { }
            GC.KeepAlive(mutex);
        }

        // 屏上提示自检用：搭一条提示、等淡入到峰值、把扩展样式和实际位置打出来，再截桌面那块
        private static void DumpToast(string tag, string title, string hint,
            System.Drawing.Color accent, string path, IntPtr fgBefore)
        {
            OsdOverlay.ShowToast(title, hint, accent);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 420) { Application.DoEvents(); System.Threading.Thread.Sleep(8); }
            var osd = OsdOverlay.CurrentForTest;
            if (osd == null) { Console.WriteLine(tag + ": osd=null"); return; }
            var r = osd.Bounds;
            long ex = GetWindowLongPtr(osd.Handle, -20).ToInt64();
            Console.WriteLine(tag + ": rect=" + r.Left + "," + r.Top + " " + r.Width + "x" + r.Height
                + " alpha=" + osd.AlphaForTest
                + " ex=0x" + ex.ToString("X8")
                + " topmost=" + ((ex & 0x8L) != 0)
                + " clickthrough=" + ((ex & 0x20L) != 0)
                + " noactivate=" + ((ex & 0x08000000L) != 0)
                + " toolwindow=" + ((ex & 0x80L) != 0)
                + " visible=" + osd.Visible
                + " fg-unchanged=" + (Native.GetForegroundWindow() == fgBefore));
            Console.WriteLine(tag + ": " + osd.TopMostProbeForTest());
            SaveScreenRegion(r, path);
            SaveToastWindow(osd, Path.ChangeExtension(path, null) + "-window.png");
            osd.CloseForTest();
            Application.DoEvents();
        }

        // 窗口自己画了什么：PrintWindow 不接受别的窗口遮挡，能把「没画字」和「被压住」分开
        private static void SaveToastWindow(OsdOverlay osd, string path)
        {
            try
            {
                using (var bmp = new System.Drawing.Bitmap(osd.Width, osd.Height))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        bool ok = PrintWindow(osd.Handle, hdc, 0);
                        g.ReleaseHdc(hdc);
                        Console.WriteLine("window-shot ok=" + ok + " " + bmp.Width + "x" + bmp.Height);
                    }
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
                Console.WriteLine("shot=" + path);
            }
            catch (Exception ex) { Console.WriteLine("window-shot failed: " + ex.Message); }
        }

        private static void TopMostCase(string tag, Action<Form> setup = null)
        {
            using (var f = new Form
            {
                Text = "topmost-" + tag,
                Width = 320,
                Height = 200,
                StartPosition = FormStartPosition.Manual,
                Location = new System.Drawing.Point(400, 400)
            })
            {
                f.Show();
                Application.DoEvents();
                try { setup?.Invoke(f); } catch { }
                Application.DoEvents();
                long before = GetWindowLongPtr(f.Handle, -20).ToInt64();
                bool ok = SetWindowPos(f.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                long after = GetWindowLongPtr(f.Handle, -20).ToInt64();
                Console.WriteLine(tag.PadRight(20) + " before=0x" + before.ToString("X8")
                    + " ok=" + ok + " after=0x" + after.ToString("X8")
                    + " topmost=" + ((after & 0x8L) != 0));
                f.Close();
                Application.DoEvents();
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr h, int index);

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        private static string ExStyle(IntPtr h) { return GetWindowLongPtr(h, -20).ToInt64().ToString("X8"); }

        // 截屏幕上一块（含桌面合成的结果）：分层窗口的透明度和圆角只有走合成才看得出来
        private static void SaveScreenRegion(System.Drawing.Rectangle r, string path)
        {
            try
            {
                int pad = 40;
                var full = new System.Drawing.Rectangle(r.Left - pad, r.Top - pad, r.Width + pad * 2, r.Height + pad * 2);
                using (var bmp = new System.Drawing.Bitmap(full.Width, full.Height))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                        g.CopyFromScreen(full.Left, full.Top, 0, 0, bmp.Size);
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
                Console.WriteLine("shot=" + path + " " + full.Width + "x" + full.Height);
            }
            catch (Exception ex) { Console.WriteLine("shot failed: " + ex.Message); }
        }

        // ---- HID 原始输入探针 ----------------------------------------------------
        // XInput 只报它认的位；分享键这类键只能从 HID 报告里看。这里用 Raw Input
        // （RIDEV_INPUTSINK：不抢前台也能收到）取报文，再用 HidP_GetUsages 让系统按描述符
        // 解出「当前按下的是第几号按钮」，不依赖具体手柄的报文布局。
        private static class HidProbe
        {
            private const int WM_INPUT = 0x00FF;
            private const uint RID_INPUT = 0x10000003;
            private const uint RIDI_DEVICENAME = 0x20000007;
            private const uint RIDI_DEVICEINFO = 0x2000000B;
            private const uint RIDEV_INPUTSINK = 0x00000100;
            private const uint FILE_SHARE_RW = 0x00000001 | 0x00000002;
            private const uint GENERIC_READ = 0x80000000;
            private const uint OPEN_EXISTING = 3;
            private const int RIM_TYPEHID = 2;
            private const int HIDP_STATUS_SUCCESS = 0x00110000;

            [StructLayout(LayoutKind.Sequential)]
            private struct RAWINPUTDEVICE
            {
                public ushort UsagePage, Usage;
                public uint Flags;
                public IntPtr Target;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct RAWINPUTHEADER
            {
                public uint dwType, dwSize;
                public IntPtr hDevice, wParam;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct HIDP_CAPS
            {
                public ushort Usage, UsagePage;
                public ushort InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
                [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
                public ushort NumberLinkCollectionNodes;
                public ushort NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
                public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
                public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
            }

            [DllImport("user32.dll", SetLastError = true)]
            private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
            [DllImport("user32.dll")]
            private static extern uint GetRawInputData(IntPtr hRawInput, uint command, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)]
            private static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint command, [Out] StringBuilder pData, ref uint pcbSize);
            [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
            private static extern uint GetRawInputDeviceInfoPtr(IntPtr hDevice, uint command, IntPtr pData, ref uint pcbSize);
            [DllImport("user32.dll")]
            private static extern uint GetRawInputDeviceList(IntPtr pRawInputDeviceList, ref uint puiNumDevices, uint cbSize);
            [DllImport("user32.dll")]
            private static extern uint GetRawInputDeviceList([In, Out] RAWINPUTDEVICELIST[] list, ref uint puiNumDevices, uint cbSize);

            [StructLayout(LayoutKind.Sequential)]
            private struct RAWINPUTDEVICELIST
            {
                public IntPtr hDevice;
                public uint dwType;
            }
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            private static extern IntPtr CreateFile(string path, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr templ);
            [DllImport("kernel32.dll")]
            private static extern bool CloseHandle(IntPtr h);
            [DllImport("hid.dll")]
            private static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr preparsed);
            [DllImport("hid.dll")]
            private static extern bool HidD_FreePreparsedData(IntPtr preparsed);
            [DllImport("hid.dll")]
            private static extern bool HidD_GetProductString(IntPtr h, [Out] byte[] buf, int len);
            [DllImport("hid.dll")]
            private static extern int HidP_GetCaps(IntPtr preparsed, out HIDP_CAPS caps);
            [DllImport("hid.dll")]
            private static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection,
                [Out] ushort[] list, ref uint length, IntPtr preparsed, byte[] report, uint reportLength);

            private sealed class Dev
            {
                public string Path = "";
                public string Product = "";
                public IntPtr Preparsed = IntPtr.Zero;
                public HIDP_CAPS Caps;
                public ushort Page, Usage;
                public int Vid, Pid;
                public byte[] Last = new byte[0];
                public int Lines;
                public bool IsPad;
            }

            private static long _countHid, _countHidOther, _countKey, _countMouse;
            private static bool _toFile;   // 记录器模式：报文行也写进同一个日志文件

            private static void Rpt(string s)
            {
                if (_toFile) RLog(s);
                else Console.WriteLine(s);
            }

            private sealed class Sink : Form
            {
                public void EnsureHandle() { CreateHandle(); }

                protected override void WndProc(ref Message m)
                {
                    if (m.Msg == WM_INPUT)
                    {
                        try { OnRaw(m.LParam); }
                        catch (Exception e) { Console.WriteLine("  hid error: " + e.Message); }
                    }
                    base.WndProc(ref m);
                }
            }

            private static readonly Dictionary<IntPtr, Dev> _devs = new Dictionary<IntPtr, Dev>();

            // 只看设备能力和描述符，不需要按键：手柄的 HID 接口是不是空壳一眼就能看出来
            public static void DumpCaps()
            {
                var sink = new Sink();
                sink.EnsureHandle();
                uint n = 0;
                GetRawInputDeviceList(IntPtr.Zero, ref n, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST)));
                if (n == 0) { Console.WriteLine("没有原始输入设备"); return; }
                var list = new RAWINPUTDEVICELIST[n];
                uint got = GetRawInputDeviceList(list, ref n, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST)));
                for (int i = 0; i < got && i < list.Length; i++)
                {
                    if (list[i].dwType != RIM_TYPEHID) continue;
                    GetDev(list[i].hDevice);
                }
                foreach (var kv in _devs)
                    if (kv.Value.Preparsed != IntPtr.Zero) HidD_FreePreparsedData(kv.Value.Preparsed);
                sink.Dispose();
            }

            // 每次运行一个独立日志文件：进程内只算一次路径，否则跨秒会把日志拆成好几个文件
            private static string _logPath;

            private static string RLogPath()
            {
                if (_logPath == null)
                    _logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                        "hidread-" + DateTime.Now.ToString("HHmmss") + ".log");
                return _logPath;
            }

            private static void RLog(string s)
            {
                try { File.AppendAllText(RLogPath(), s + Environment.NewLine); }
                catch { }
                Console.WriteLine(s);
            }

            // 直接按设备路径开句柄读报文：Raw Input 收不到时，确认是「打不开」还是「打开但没数据」
            public static void ReadTest(double seconds)
            {
                _toFile = true;
                RLog("=== " + DateTime.Now.ToString("HH:mm:ss") + " 开始，等 " + seconds.ToString("0") + " 秒 ===");
                var sink = new Sink();
                sink.EnsureHandle();
                string padPath = null;
                uint n = 0;
                GetRawInputDeviceList(IntPtr.Zero, ref n, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST)));
                var list = new RAWINPUTDEVICELIST[n];
                uint got = GetRawInputDeviceList(list, ref n, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST)));
                for (int i = 0; i < got && i < list.Length; i++)
                {
                    if (list[i].dwType != RIM_TYPEHID) continue;
                    ushort page, use; int vid, pid;
                    HidDeviceInfo(list[i].hDevice, out page, out use, out vid, out pid);
                    if (page == 1 && (use == 5 || use == 4)) { padPath = DeviceName(list[i].hDevice); break; }
                }
                sink.Dispose();
                RLog("pad path=" + (padPath ?? "(未找到手柄 HID 设备)"));
                if (padPath == null) { Environment.Exit(0); return; }
                IntPtr h = CreateFile(padPath, GENERIC_READ, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                int err = Marshal.GetLastWin32Error();
                RLog("open-read=" + (h != new IntPtr(-1)) + " err=" + err);
                if (h == new IntPtr(-1)) { Environment.Exit(0); return; }

                // 这是 GUI 子系统的程序，从快捷方式启动时没有控制台可看。
                // 用一个小窗常驻显示「正在记录」，比一闪而过的提示可靠。
                Form hud = null;
                try
                {
                    hud = new Form
                    {
                        Text = "MyControllerCompanion 记录中",
                        FormBorderStyle = FormBorderStyle.FixedToolWindow,
                        StartPosition = FormStartPosition.Manual,
                        ShowInTaskbar = true,
                        TopMost = true,
                        Width = 360,
                        Height = 110
                    };
                    var wa = Screen.PrimaryScreen.WorkingArea;
                    hud.Location = new System.Drawing.Point(wa.Left + 60, wa.Top + 60);
                    hud.Controls.Add(new Label
                    {
                        Dock = DockStyle.Fill,
                        TextAlign = System.Drawing.ContentAlignment.MiddleCenter,
                        Text = "正在记录手柄报文\r\n请转动左摇杆、并按一下分享键"
                    });
                    hud.Show();
                    hud.Refresh();
                }
                catch { }

                // 同时挂 Raw Input：两路一起记，才能区分「设备没报文」和「Raw Input 这条不收」
                
                var sink2 = new Sink();
                try
                {
                    sink2.EnsureHandle();
                    var regs = EnumerateAndRegister(sink2.Handle);
                    bool rok = regs.Count > 0 && RegisterRawInputDevices(regs.ToArray(), (uint)regs.Count,
                        (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
                    RLog("raw-input-register=" + rok + " 注册项=" + regs.Count);
                }
                catch (Exception ex) { RLog("raw-input 挂载失败: " + ex.Message); }

                int count = 0;
                var th = new Thread(() =>
                {
                    var buf = new byte[64];
                    while (true)
                    {
                        int read;
                        if (!ReadFile(h, buf, buf.Length, out read, IntPtr.Zero)) { RLog("read failed err=" + Marshal.GetLastWin32Error()); return; }
                        if (read <= 0) continue;
                        var sb = new StringBuilder();
                        for (int i = 0; i < read; i++) sb.Append(buf[i].ToString("X2"));
                        Interlocked.Increment(ref count);
                        if (count <= 20) RLog("  read=" + sb.ToString());
                    }
                });
                th.IsBackground = true;
                th.Start();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < seconds)
                {
                    Application.DoEvents();   // 让屏上提示能淡入淡出
                    Thread.Sleep(20);
                    // 记录满 200 条就收工（要能覆盖「先摇杆、后按分享键」，所以不早退）
                    if (Volatile.Read(ref count) >= 200) break;
                }
                RLog("读到的报文数=" + count + "（阻塞读线程不退出，直接结束进程）");
                RLog("Raw Input 收到的 pad 报文数=" + _countHid + "，其他 HID=" + _countHidOther);
                try { sink2.Close(); } catch { }
                try { hud?.Close(); } catch { }
                Console.Out.Flush();
                Environment.Exit(0);
            }

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool ReadFile(IntPtr h, byte[] buf, int toRead, out int read, IntPtr overlapped);

            public static void Run(double seconds)
            {
                var sink = new Sink();
                sink.EnsureHandle();
                XInputLib.TryLoad();   // 不调这个，XInputLib.Get 会一直返回「未连接」
                var rd = EnumerateAndRegister(sink.Handle);
                bool ok = rd.Count > 0 && RegisterRawInputDevices(rd.ToArray(), (uint)rd.Count, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
                Console.WriteLine("raw-input-register=" + ok + " err=" + Marshal.GetLastWin32Error()
                    + " hwnd=0x" + sink.Handle.ToInt64().ToString("X") + " 注册项=" + rd.Count);
                if (!ok) return;
                Console.WriteLine("接下来 " + seconds.ToString("0") + " 秒内按：分享键、Guide、View、Menu 各一下（Ctrl+C 可提前结束）");
                uint lastX = 0xFFFFFFFF;
                double lastBeat = -100;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < seconds)
                {
                    Application.DoEvents();
                    XINPUT_STATE st;
                    if (XInputLib.Get(0, out st) == 0)
                    {
                        uint b = st.Gamepad.wButtons;
                        XINPUT_STATE ex;
                        if (XInputLib.HasGuideSupport && XInputLib.GetEx(0, out ex) == 0) b |= ex.Gamepad.wButtons & 0x0400u;
                        if (b != lastX)
                        {
                            lastX = b;
                            Console.WriteLine("xinput buttons=0x" + b.ToString("X4") + " " + DecodePadBits(b));
                        }
                    }
                    if (sw.Elapsed.TotalSeconds - lastBeat >= 5)
                    {
                        lastBeat = sw.Elapsed.TotalSeconds;
                        // 心跳带上 XInput 实时读数：能看出「手柄此刻在不在供数、摇杆有没有动」
                        XINPUT_STATE hs;
                        string live;
                        if (XInputLib.Get(0, out hs) != 0) live = "未连接";
                        else live = "btn=0x" + hs.Gamepad.wButtons.ToString("X4")
                            + " LX=" + hs.Gamepad.sThumbLX + " LY=" + hs.Gamepad.sThumbLY
                            + " RX=" + hs.Gamepad.sThumbRX + " RY=" + hs.Gamepad.sThumbRY
                            + " LT=" + hs.Gamepad.bLeftTrigger + " RT=" + hs.Gamepad.bRightTrigger;
                        Console.WriteLine("  t=" + lastBeat.ToString("0.0") + "s padhid=" + _countHid
                            + " 其他hid=" + _countHidOther + " key=" + _countKey + " mouse=" + _countMouse
                            + " | xinput " + live);
                    }
                    Thread.Sleep(10);
                    if (_countHid >= 40) break;   // 手柄报文够了就提前收工
                }
                Console.WriteLine("结束：hid=" + _countHid + " key=" + _countKey + " mouse=" + _countMouse
                    + " 设备数=" + _devs.Count);
                sink.Dispose();
                if (_devs.Count == 0) Console.WriteLine("(没有任何 HID 设备被 Raw Input 报上来)");
                foreach (var kv in _devs)
                    if (kv.Value.Preparsed != IntPtr.Zero) { HidD_FreePreparsedData(kv.Value.Preparsed); kv.Value.Preparsed = IntPtr.Zero; }
            }

            // 系统里现存的原始输入设备全列出来：手柄的 HID 顶层集合未必是 0x01:0x05
            // （无线适配器那套 xboxgip 设备常是厂商页），所以按实际发现的 usage 逐个注册。
            private static List<RAWINPUTDEVICE> EnumerateAndRegister(IntPtr hwnd)
            {
                var regs = new List<RAWINPUTDEVICE>();
                var seenUsage = new HashSet<string>();
                uint n = 0;
                GetRawInputDeviceList(IntPtr.Zero, ref n, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST)));
                if (n > 0)
                {
                    var list = new RAWINPUTDEVICELIST[n];
                    uint got = GetRawInputDeviceList(list, ref n, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST)));
                    for (int i = 0; i < got && i < list.Length; i++)
                    {
                        IntPtr h = list[i].hDevice;
                        string path = DeviceName(h);
                        if (list[i].dwType != RIM_TYPEHID)
                        {
                            Console.WriteLine("rawdev " + (list[i].dwType == 0 ? "mouse" : "keyboard") + " path=" + path);
                            continue;
                        }
                        ushort page, use;
                        int vid, pid;
                        HidDeviceInfo(h, out page, out use, out vid, out pid);
                        Console.WriteLine("rawdev hid page=0x" + page.ToString("X4") + " usage=0x" + use.ToString("X4")
                            + " vid=0x" + vid.ToString("X4") + " pid=0x" + pid.ToString("X4") + " path=" + path);
                        string k = page.ToString("X4") + ":" + use.ToString("X4");
                        // usage 0 是非法的（RegisterRawInputDevices 会整体报 87），得跳过
                        if (page != 0 && use != 0 && seenUsage.Add(k))
                            regs.Add(new RAWINPUTDEVICE { UsagePage = page, Usage = use, Flags = RIDEV_INPUTSINK, Target = hwnd });
                    }
                }
                // 标准的「游戏手柄 / 摇杆」也一并注册（设备列表里可能因为已连接而不出现）
                foreach (var pair in new[] { new[] { (ushort)0x01, (ushort)0x05 }, new[] { (ushort)0x01, (ushort)0x04 } })
                {
                    string k = pair[0].ToString("X4") + ":" + pair[1].ToString("X4");
                    if (seenUsage.Add(k))
                        regs.Add(new RAWINPUTDEVICE { UsagePage = pair[0], Usage = pair[1], Flags = RIDEV_INPUTSINK, Target = hwnd });
                }
                return regs;
            }

            private static string DeviceName(IntPtr h)
            {
                uint chars = 0;
                GetRawInputDeviceInfo(h, RIDI_DEVICENAME, null, ref chars);
                if (chars == 0) return "";
                var sb = new StringBuilder((int)chars + 1);
                uint cap = (uint)sb.Capacity;
                GetRawInputDeviceInfo(h, RIDI_DEVICENAME, sb, ref cap);
                return sb.ToString();
            }

            private static void HidDeviceInfo(IntPtr h, out ushort page, out ushort usage, out int vid, out int pid)
            {
                page = 0; usage = 0; vid = 0; pid = 0;
                IntPtr buf = Marshal.AllocHGlobal(64);
                try
                {
                    for (int i = 0; i < 64; i++) Marshal.WriteByte(buf, i, 0);
                    // cbSize 必须是 sizeof(RID_DEVICE_INFO) = 32：8 字节头 + 24 字节最大联合体成员（键盘）
                    Marshal.WriteInt32(buf, 0, 32);
                    uint size = 32;
                    if (GetRawInputDeviceInfoPtr(h, RIDI_DEVICEINFO, buf, ref size) == uint.MaxValue) return;
                    vid = Marshal.ReadInt32(buf, 8);
                    pid = Marshal.ReadInt32(buf, 12);
                    page = (ushort)Marshal.ReadInt16(buf, 20);
                    usage = (ushort)Marshal.ReadInt16(buf, 22);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }

            private static void OnRaw(IntPtr lParam)
            {
                uint cb = 0;
                uint headerSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));
                GetRawInputData(lParam, RID_INPUT, IntPtr.Zero, ref cb, headerSize);
                if (cb == 0) return;
                IntPtr buf = Marshal.AllocHGlobal((int)cb);
                try
                {
                    if (GetRawInputData(lParam, RID_INPUT, buf, ref cb, headerSize) != cb) return;
                    int type = Marshal.ReadInt32(buf, 0);
                    if (type == 0) { _countMouse++; return; }
                    if (type == 1) { _countKey++; return; }
                    if (type != RIM_TYPEHID) return;
                    IntPtr hDev = Marshal.ReadIntPtr(buf, 8);
                    int off = (int)headerSize;
                    uint sizeHid = (uint)Marshal.ReadInt32(buf, off);
                    uint count = (uint)Marshal.ReadInt32(buf, off + 4);
                    if (sizeHid == 0 || count == 0) return;
                    var report = new byte[sizeHid];
                    Marshal.Copy(new IntPtr(buf.ToInt64() + off + 8), report, 0, (int)sizeHid);
                    _countHid++;
                    var dev = GetDev(hDev);
                    if (dev.IsPad) Describe(dev, report);
                    else { _countHid--; _countHidOther++; }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }

            private static Dev GetDev(IntPtr hDev)
            {
                Dev d;
                if (_devs.TryGetValue(hDev, out d)) return d;
                d = new Dev();
                _devs[hDev] = d;
                uint chars = 0;
                GetRawInputDeviceInfo(hDev, RIDI_DEVICENAME, null, ref chars);
                if (chars > 0)
                {
                    var sb = new StringBuilder((int)chars + 1);
                    uint cap = (uint)sb.Capacity;
                    if (GetRawInputDeviceInfo(hDev, RIDI_DEVICENAME, sb, ref cap) > 0) d.Path = sb.ToString();
                }
                IntPtr h = new IntPtr(-1);
                if (d.Path.Length > 0)
                {
                    // usage/vid/pid 从设备信息拿，不依赖能否打开设备
                    HidDeviceInfo(hDev, out d.Page, out d.Usage, out d.Vid, out d.Pid);
                    d.IsPad = d.Page == 0x01 && (d.Usage == 0x05 || d.Usage == 0x04);
                    h = CreateFile(d.Path, GENERIC_READ, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                    if (h == new IntPtr(-1)) h = CreateFile(d.Path, 0, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                }
                if (h != new IntPtr(-1))
                {
                    var ps = new byte[512];
                    if (HidD_GetProductString(h, ps, ps.Length)) d.Product = Encoding.Unicode.GetString(ps).TrimEnd('\0');
                    IntPtr pre;
                    if (HidD_GetPreparsedData(h, out pre))
                    {
                        d.Preparsed = pre;
                        if (HidP_GetCaps(pre, out d.Caps) != HIDP_STATUS_SUCCESS) d.Preparsed = IntPtr.Zero;
                    }
                    CloseHandle(h);
                }
                Console.WriteLine("hid dev=0x" + hDev.ToInt64().ToString("X")
                    + " product='" + d.Product + "'"
                    + " usage=" + d.Page + ":" + d.Usage
                    + " vidpid=" + d.Vid.ToString("X4") + ":" + d.Pid.ToString("X4")
                    + " isPad=" + d.IsPad
                    + " inputBytes=" + d.Caps.InputReportByteLength
                    + " buttonCaps=" + d.Caps.NumberInputButtonCaps
                    + " preparsed=" + (d.Preparsed != IntPtr.Zero));
                Console.WriteLine("    path=" + d.Path);
                return d;
            }

            private static void Describe(Dev d, byte[] report)
            {
                var usages = new ushort[256];
                uint n = (uint)usages.Length;
                int st = d.Preparsed == IntPtr.Zero ? 0 : HidP_GetUsages(0 /* HidP_Input */, d.Caps.UsagePage, 0,
                    usages, ref n, d.Preparsed, report, (uint)report.Length);
                var parts = new List<string>();
                if (st == HIDP_STATUS_SUCCESS)
                    for (uint i = 0; i < n; i++) parts.Add(usages[i].ToString());
                string list = string.Join(",", parts);

                // 变化字节：按钮是厂商自定义、GetUsages 解不出来时，靠这个也能看到到底哪一位动了
                var diff = new List<string>();
                for (int i = 0; i < report.Length; i++)
                {
                    byte was = i < d.Last.Length ? d.Last[i] : (byte)0;
                    if (was != report[i]) diff.Add(i + ":" + was.ToString("X2") + ">" + report[i].ToString("X2"));
                }
                d.Last = report;
                if (diff.Count == 0) return;                  // 完全没变：重复报文，不刷屏
                if (d.Lines >= 80) return;                    // 摇杆推着不放时会一直变化，封顶
                d.Lines++;
                Rpt("  padhid usages=[" + list + "] status=0x" + st.ToString("X")
                    + " rid=0x" + report[0].ToString("X2") + " len=" + report.Length
                    + " diff={" + string.Join(" ", diff) + "}"
                    + (d.Lines == 1 ? " bytes=" + BitConverter.ToString(report).Replace("-", "") : ""));
            }
        }

        // 布局自检用：把整窗（含非客户区）截成 PNG，确认切换视图后控件没有错位/空白
        private static void SaveShot(Form f, string path)
        {
            try
            {
                using (var bmp = new System.Drawing.Bitmap(f.Width, f.Height))
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    bool ok = PrintWindow(f.Handle, hdc, 2);
                    g.ReleaseHdc(hdc);
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                    Console.WriteLine("shot=" + path + " ok=" + ok + " " + f.Width + "x" + f.Height);
                }
            }
            catch (Exception ex) { Console.WriteLine("shot failed: " + ex.Message); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

        // 截图用：只留客户区，裁掉标题栏和窗口边框（文档配图不该带「完整性=Low」这类现场信息）；
        // 传 region 时再按客户区坐标裁一块（比如只留映射图）
        private static void SaveShotClient(Form f, string path, System.Drawing.Rectangle region = default)
        {
            try
            {
                using (var full = new System.Drawing.Bitmap(f.Width, f.Height))
                {
                    using (var g = System.Drawing.Graphics.FromImage(full))
                    {
                        IntPtr hdc = g.GetHdc();
                        PrintWindow(f.Handle, hdc, 2);
                        g.ReleaseHdc(hdc);
                    }
                    Native.GetWindowRect(f.Handle, out var wr);
                    var cr = f.RectangleToScreen(f.ClientRectangle);
                    int left = cr.Left - wr.Left, top = cr.Top - wr.Top;
                    int cw = Math.Min(cr.Width, full.Width - left);
                    int ch = Math.Min(cr.Height, full.Height - top);
                    if (cw <= 0 || ch <= 0) throw new InvalidOperationException("client rect out of range");
                    int x = left, y = top, w = cw, h = ch;
                    if (region.Width > 0 && region.Height > 0)
                    {
                        x = left + Math.Max(0, region.X); y = top + Math.Max(0, region.Y);
                        w = Math.Min(region.Width, cw - Math.Max(0, region.X));
                        h = Math.Min(region.Height, ch - Math.Max(0, region.Y));
                        if (w <= 0 || h <= 0) throw new InvalidOperationException("region out of range");
                    }
                    using (var crop = full.Clone(new System.Drawing.Rectangle(x, y, w, h), full.PixelFormat))
                        crop.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                    Console.WriteLine("shot=" + path + " " + w + "x" + h);
                }
            }
            catch (Exception ex) { Console.WriteLine("shot failed: " + ex.Message); }
        }

        // 崩溃现场：写进和 tray 同一个日志文件，顺带写一份 crash.txt
        private static void CrashLog(string kind, Exception ex)
        {
            try
            {
                var line = DateTime.Now.ToString("HH:mm:ss.fff") + " CRASH " + kind + Environment.NewLine
                    + (ex == null ? "  (no exception object)" : "  " + ex.ToString().Replace("\n", "\n  ")) + Environment.NewLine;
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MyControllerCompanion.log"), line, Encoding.UTF8);
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.txt"), line, Encoding.UTF8);
            }
            catch { }
        }
    }
}
















