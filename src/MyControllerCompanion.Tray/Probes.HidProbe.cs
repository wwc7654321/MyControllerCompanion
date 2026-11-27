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
    }
}
