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
    public static partial class Program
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
            if (args != null && args.Length == 1 && args[0] == "--autostart-report") { Mode_autostart_report(args); return; }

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
            if (args != null && args.Length == 1 && args[0] == "--windows-test") { Mode_windows_test(args); return; }

            // 自检模式：MyControllerCompanion.exe --probe <进程名模式> [--activate]
            // 结果写到 exe 同目录 probe.log（用于验证「是否在运行」和「切窗口」）
            if (args != null && args.Length >= 2 && args[0] == "--probe") { Mode_probe(args); return; }

            if (args != null && args.Length == 1 && args[0] == "--combo-test") { Mode_combo_test(args); return; }

            if (args != null && args.Length == 1 && args[0] == "--pulse-test") { Mode_pulse_test(args); return; }

            // 菜单键（VK 0x5D）自检：映射表 + 捕获 + 注入三层
            if (args != null && args.Length == 1 && args[0] == "--menu-test") { Mode_menu_test(args); return; }

            // 菜单键探针：确认 0x5D 的扫描码，以及注入后目标窗口到底收到什么消息
            if (args != null && args.Length == 1 && args[0] == "--menu-probe") { Mode_menu_probe(args); return; }

            if (args != null && args.Length == 1 && args[0] == "--hid-caps") { Mode_hid_caps(args); return; }

            // 直接读手柄 HID 报文：确认 Raw Input 收不到时，是打不开还是没数据
            if (args != null && args.Length >= 1 && args[0] == "--hid-read") { Mode_hid_read(args); return; }

            // HID 原始按钮探针：XInput 不报的键（分享键）只能从 HID 层看。
            // 同时打印 XInput 按键位，方便对照「同一个键在两层里各是什么样」。
            if (args != null && args.Length >= 1 && args[0] == "--hid-probe") { Mode_hid_probe(args); return; }

            // 按住式组合键自检：解析写法 + 用伪造时间戳驱动计时，确认「按住 N 秒才触发一次、松开重置」
            if (args != null && args.Length == 1 && args[0] == "--hold-combo-test") { Mode_hold_combo_test(args); return; }

            // 顺序组合键自检：确认 [seq]A+B(pulse:N,间隔) 的解析结果与「A 一直按住、B 点按」的注入状态
            if (args != null && args.Length == 1 && args[0] == "--seq-test") { Mode_seq_test(args); return; }

            // 手柄原始按钮探针：认不出的按键按一下，看哪一位变了；只剩 0x0800 没有公开含义（可能是分享键）
            if (args != null && args.Length >= 1 && args[0] == "--pad-raw") { Mode_pad_raw(args); return; }

            if (args != null && args.Length == 1 && args[0] == "--guide-probe") { Mode_guide_probe(args); return; }

            if (args != null && args.Length == 1 && args[0] == "--special-test") { Mode_special_test(args); return; }

            if (args != null && args.Length == 1 && args[0] == "--profile-map-test") { Mode_profile_map_test(args); return; }

            EnsureAppInitialized();

            // 开机自启动用：只驻留托盘，不弹主窗
            if (args != null && args.Length >= 1 && args[0] == "--tray") { Mode_tray(args); return; }

            // 下拉候选点击自检：直接往 ListBox 发鼠标消息，确认「点一下真能把键填进去」
            if (args != null && args.Length == 1 && args[0] == "--dropdown-test") { Mode_dropdown_test(args); return; }

            // 布局自检：真实建窗后切换「并列/单视图」，打印实际宽度和最小宽度；
            // 并试图把窗口缩到低于最小宽度，确认被夹住。
            if (args != null && args.Length == 1 && args[0] == "--layout-test") { Mode_layout_test(args); return; }

            // 滚轮转发自检：焦点在输入框时，把滚轮滚到左侧配置列表上应该照样能滚
            if (args != null && args.Length == 1 && args[0] == "--wheel-test") { Mode_wheel_test(args); return; }

            // 拖键建映射自检：图上键块拖到手柄按钮/空槽后，键位框、存盘、行可见性
            if (args != null && args.Length == 1 && args[0] == "--drag-test") { Mode_drag_test(args); return; }

            // 从窗口建配置自检：不勾/勾「按窗口名」的两种模式、重复不新增、重名加序号、是否真落盘
            if (args != null && args.Length == 1 && args[0] == "--add-test") { Mode_add_test(args); return; }

            // 键名词汇自检：图上键块 id → 动作名 → 虚拟键码，全程只查表，不建窗口不动光标
            if (args != null && args.Length == 1 && args[0] == "--keymap-test") { Mode_keymap_test(args); return; }

            // README 截图：只截客户区（不带标题栏），配演示配置跑一遍，产出可直接放进文档的图
            if (args != null && args.Length >= 1 && args[0] == "--screenshot") { Mode_screenshot(args); return; }

            // 置顶对照实验：普通窗体上设 TOPMOST 到底能不能落到扩展样式里
            if (args != null && args.Length == 1 && args[0] == "--topmost-probe") { Mode_topmost_probe(args); return; }

            // 全局开关的屏上提示：量位置/尺寸/扩展样式，并截桌面合成后的实际效果
            // （关键项是「不抢焦点」——抢了前台窗口就会把配置匹配带跑）
            if (args != null && args.Length == 1 && args[0] == "--osd-test") { Mode_osd_test(args); return; }

            // 联动自检：顶栏勾选 → 引擎 SetPaused → PausedChanged → 屏上提示，这条链到底通不通
            if (args != null && args.Length == 1 && args[0] == "--osd-wire-test") { Mode_osd_wire_test(args); return; }

            // 最小化启动自检：开机自启是「最小化到任务栏」，验证未还原时不布局、还原后补上布局
            if (args != null && args.Length == 1 && args[0] == "--minimize-test") { Mode_minimize_test(args); return; }

            // 启动按钮自检：验证「未运行且有路径才出现 / 点了真拉起进程 / 跑一次能记住路径 / 路径失效时禁用」
            if (args != null && args.Length == 1 && args[0] == "--launch-test") { Mode_launch_test(args); return; }

            // 长按连发自检：把 Down 注入到自己窗口的多行文本框，确认按住会不断下移。
            // 只验证「重复 keydown 确实到达应用层」，不依赖真实手柄。
            if (args != null && args.Length == 1 && args[0] == "--repeat-test") { Mode_repeat_test(args); return; }

            // 全屏判定排查：列出 msedge / chrome 等可见窗口的矩形、客户区、样式
            if (args != null && args.Length == 2 && args[0] == "--fs-probe") { Mode_fs_probe(args); return; }

            // 全屏判定自检：无边框全屏 / 无边框最大化 / 有标题栏最大化 三种窗口
            if (args != null && args.Length == 1 && args[0] == "--fs-test") { Mode_fs_test(args); return; }

            // 自检：只弹「拷贝键位」对话框，用来检查高 DPI 下的排版（不开主窗、不碰手柄）
            if (args != null && args.Length >= 1 && args[0] == "--dialog-test") { Mode_dialog_test(args); return; }

            // 布局探针：渲染几种十字键配置的映射图，并把每条连线的起止点写进 txt
            if (args != null && args.Length >= 2 && args[0] == "--map-probe") { Mode_map_probe(args); return; }

            // 自检模式：把每条配置的映射图离屏渲染成 PNG（不弹窗、不碰手柄）
            // 把内置的「桌面 / 全屏」默认模板按正式存储格式导出，方便和实际在用的配置逐字段对照
            // （不建窗口、不读真实配置，验证默认模板时用它，别用会改配置的 --layout-test）
            if (args != null && args.Length >= 2 && args[0] == "--defaults-dump") { Mode_defaults_dump(args); return; }

            if (args != null && args.Length >= 2 && args[0] == "--selftest") { Mode_selftest(args); return; }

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
