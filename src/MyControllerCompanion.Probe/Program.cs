using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Probe
{
    // 手柄按键探针（控制台程序，双击就有窗口）：
    // 直接按设备路径打开手柄的 HID 句柄，把收到的每条报文原样打印出来，
    // 同时用 XInput 打一份按键位做对照。找不到的键（比如分享键）只能靠这个看。
    internal static class Program
    {
        private const uint RIDI_DEVICENAME = 0x20000007;
        private const uint RIDI_DEVICEINFO = 0x2000000B;
        private const uint FILE_SHARE_RW = 0x00000001 | 0x00000002;
        private const uint GENERIC_READ = 0x80000000;
        private const uint OPEN_EXISTING = 3;
        private const int HIDP_STATUS_SUCCESS = 0x00110000;

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICELIST
        {
            public IntPtr hDevice;
            public uint dwType;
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

        [DllImport("user32.dll")]
        private static extern uint GetRawInputDeviceList(IntPtr list, ref uint count, uint size);
        [DllImport("user32.dll")]
        private static extern uint GetRawInputDeviceList([In, Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint command, [Out] StringBuilder data, ref uint size);
        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
        private static extern uint GetRawInputDeviceInfoPtr(IntPtr hDevice, uint command, IntPtr data, ref uint size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFile(string path, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr templ);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(IntPtr h, byte[] buf, int toRead, out int read, IntPtr overlapped);
        [DllImport("hid.dll")]
        private static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr preparsed);
        [DllImport("hid.dll")]
        private static extern bool HidD_GetProductString(IntPtr h, [Out] byte[] buf, int len);
        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps(IntPtr preparsed, out HIDP_CAPS caps);
        [DllImport("hid.dll")]
        private static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection,
            [Out] ushort[] list, ref uint length, IntPtr preparsed, byte[] report, uint reportLength);

        private static string _logPath;
        private static readonly object _lock = new object();

        private static void say(string s)
        {
            lock (_lock)
            {
                Console.WriteLine(s);
                try { File.AppendAllText(_logPath, s + Environment.NewLine, Encoding.UTF8); } catch { }
            }
        }

        private static int Main(string[] args)
        {
            int seconds = 60;
            if (args.Length >= 1) int.TryParse(args[0], out seconds);
            if (seconds <= 0) seconds = 60;

            string dir = AppDomain.CurrentDomain.BaseDirectory;
            _logPath = Path.Combine(dir, "PadButtonProbe.log");
            try { File.WriteAllText(_logPath, "", Encoding.UTF8); } catch { }

            say("MyControllerCompanion pad-button probe   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            say("Recording for " + seconds + "s. Turn the LEFT STICK, then press the SHARE button.");
            say("(Ctrl+C quits. Log: " + _logPath + ")");
            say("");

            // 1) 找手柄的 HID 设备
            uint n = 0;
            GetRawInputDeviceList(IntPtr.Zero, ref n, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST)));
            if (n == 0) { say("no raw input devices found"); return 1; }
            var list = new RAWINPUTDEVICELIST[n];
            uint got = GetRawInputDeviceList(list, ref n, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST)));

            string padPath = null;
            for (int i = 0; i < got && i < list.Length; i++)
            {
                if (list[i].dwType != 2) continue;   // RIM_TYPEHID
                ushort page, use; int vid, pid;
                DeviceInfo(list[i].hDevice, out page, out use, out vid, out pid);
                string path = DeviceName(list[i].hDevice);
                if (page != 0)
                    say(string.Format("device  usage={0:X4}:{1:X4}  vid:pid={2:X4}:{3:X4}", page, use, vid, pid));
                if (page == 0x01 && (use == 0x05 || use == 0x04))
                {
                    padPath = path;
                    if (vid != 0) say(string.Format("  -> using gamepad  {0:X4}:{1:X4}", vid, pid));
                }
            }
            if (padPath == null) { say("no gamepad HID device found"); return 1; }
            say("");

            // 2) 开句柄 + 解析描述符
            IntPtr h = CreateFile(padPath, GENERIC_READ, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            int err = Marshal.GetLastWin32Error();
            if (h == new IntPtr(-1))
            {
                say("open device FAILED, err=" + err + " (5=access denied, 2/3=not found)");
                return 1;
            }
            say("device opened OK");

            var product = new byte[512];
            if (HidD_GetProductString(h, product, product.Length))
                say("product='" + Encoding.Unicode.GetString(product).TrimEnd('\0') + "'");

            IntPtr pre;
            HIDP_CAPS caps = default(HIDP_CAPS);
            if (HidD_GetPreparsedData(h, out pre) && HidP_GetCaps(pre, out caps) == HIDP_STATUS_SUCCESS)
                say("caps: input=" + caps.InputReportByteLength + " bytes, buttonCaps=" + caps.NumberInputButtonCaps
                    + ", valueCaps=" + caps.NumberInputValueCaps);
            else { pre = IntPtr.Zero; say("caps: unavailable"); }
            say("");

            XInputLib.TryLoad();
            say("--- listening (nothing printed = no report arrived) ---");

            // 3) 读报文放后台线程：ReadFile 会一直阻塞到有数据，关句柄会卡住，
            //    所以计时和收尾交给主线程，最后直接结束进程
            var buf = new byte[128];
            int count = 0;
            var worker = new Thread(() =>
            {
                byte[] last = new byte[0];
                while (true)
                {
                    int read;
                    if (!ReadFile(h, buf, buf.Length, out read, IntPtr.Zero))
                    {
                        say("read failed err=" + Marshal.GetLastWin32Error());
                        return;
                    }
                    if (read <= 0) continue;
                    int seq = Interlocked.Increment(ref count);
                    var rep = new byte[read];
                    Array.Copy(buf, rep, read);

                    var diff = new List<string>();
                    for (int i = 0; i < rep.Length; i++)
                    {
                        byte was = i < last.Length ? last[i] : (byte)0;
                        if (was != rep[i]) diff.Add(i + ":" + was.ToString("X2") + ">" + rep[i].ToString("X2"));
                    }
                    last = rep;

                    string usages = "";
                    if (pre != IntPtr.Zero)
                    {
                        var list2 = new ushort[256];
                        uint len = (uint)list2.Length;
                        if (HidP_GetUsages(0, caps.UsagePage, 0, list2, ref len, pre, rep, (uint)rep.Length) == HIDP_STATUS_SUCCESS)
                        {
                            var parts = new List<string>();
                            for (uint i = 0; i < len; i++) parts.Add(list2[i].ToString());
                            usages = " usages=[" + string.Join(",", parts) + "]";
                        }
                    }

                    string xi = "";
                    XINPUT_STATE st;
                    if (XInputLib.Get(0, out st) == 0)
                        xi = string.Format("  xinput btn=0x{0:X4} LX={1}", st.Gamepad.wButtons, st.Gamepad.sThumbLX);

                    say("#" + seq + " " + BitConverter.ToString(rep).Replace("-", "")
                        + usages + " diff={" + string.Join(" ", diff) + "}" + xi);
                }
            });
            worker.IsBackground = true;
            worker.Start();

            // 计时期间顺带记录 XInput 按键位变化，用来对照同一时刻两层各自的样子
            var sw = System.Diagnostics.Stopwatch.StartNew();
            uint lastBtns = 0xFFFFFFFF;
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                XINPUT_STATE st;
                if (XInputLib.Get(0, out st) == 0 && st.Gamepad.wButtons != lastBtns)
                {
                    lastBtns = st.Gamepad.wButtons;
                    say("   xinput buttons=0x" + lastBtns.ToString("X4"));
                }
                Thread.Sleep(50);
            }

            say("");
            say("--- finished: " + count + " report(s) ---");
            if (count == 0)
            {
                say("NONE: the handle opened, but no input report arrived in " + seconds + "s.");
                say("=> this connection does not deliver HID reports to user mode.");
            }
            else
            {
                say("Look for a line whose diff changes only when you press the Share button.");
            }
            say("Done.");
            if (!Console.IsInputRedirected)
            {
                say("Press Enter to close.");
                try { Console.ReadLine(); } catch { }
            }
            Environment.Exit(0);
            return 0;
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

        private static void DeviceInfo(IntPtr h, out ushort page, out ushort usage, out int vid, out int pid)
        {
            page = 0; usage = 0; vid = 0; pid = 0;
            IntPtr buf = Marshal.AllocHGlobal(64);
            try
            {
                for (int i = 0; i < 64; i++) Marshal.WriteByte(buf, i, 0);
                Marshal.WriteInt32(buf, 0, 32);   // sizeof(RID_DEVICE_INFO)
                uint size = 32;
                if (GetRawInputDeviceInfoPtr(h, RIDI_DEVICEINFO, buf, ref size) == uint.MaxValue) return;
                vid = Marshal.ReadInt32(buf, 8);
                pid = Marshal.ReadInt32(buf, 12);
                page = (ushort)Marshal.ReadInt16(buf, 20);
                usage = (ushort)Marshal.ReadInt16(buf, 22);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
    }
}
