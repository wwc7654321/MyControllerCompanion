using System;
using System.Runtime.InteropServices;

namespace MyControllerCompanion.Core
{
    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_GAMEPAD
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_STATE
    {
        public uint dwPacketNumber;
        public XINPUT_GAMEPAD Gamepad;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    // 实时手柄输入快照：映射图当「手柄检测器」用，按了哪个键、扳了多少都能画出来。
    // 与 XINPUT_GAMEPAD 相比只留画图要用的字段，Guide 位（0x0400）由 GetEx 补进 Buttons。
    public struct PadInput
    {
        public bool Connected;
        public uint Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    public static class Native
    {
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hWnd, ref POINT p);

        // 客户区在屏幕坐标系里的矩形：最大化普通窗口的客户区只到工作区（不含任务栏），可据此区分全屏
        public static RECT GetClientScreenRect(IntPtr hWnd)
        {
            RECT rc = new RECT();
            if (!GetClientRect(hWnd, out rc)) return rc;
            POINT tl = new POINT { X = rc.Left, Y = rc.Top };
            POINT br = new POINT { X = rc.Right, Y = rc.Bottom };
            ClientToScreen(hWnd, ref tl);
            ClientToScreen(hWnd, ref br);
            rc.Left = tl.X; rc.Top = tl.Y; rc.Right = br.X; rc.Bottom = br.Y;
            return rc;
        }
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        // 托盘图标重挂用：开机时 Explorer 的通知区可能还没建好，TaskbarCreated 广播也要听
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string className, string windowName);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string message);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        public const int GWL_STYLE = -16;
        public const long WS_CAPTION = 0x00C00000;

        // 窗口样式：区分「有标题栏的最大化窗口」和「无边框最大化（很多游戏的全屏实现）」
        public static long GetStyle(IntPtr hWnd)
        {
            try
            {
                return IntPtr.Size == 8 ? GetWindowLongPtr(hWnd, GWL_STYLE).ToInt64() : GetWindowLong(hWnd, GWL_STYLE);
            }
            catch { return 0; }
        }
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
        [DllImport("user32.dll")] public static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();

        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint MOUSEEVENTF_MOVE = 0x0001;
        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        public const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        public const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        public const uint MOUSEEVENTF_XDOWN = 0x0080;
        public const uint MOUSEEVENTF_XUP = 0x0100;
        public const uint MOUSEEVENTF_WHEEL = 0x0800;
        public const uint MOUSEEVENTF_HWHEEL = 0x1000;

        // ---- SendInput：按扫描码注入，兼容只认扫描码/低层输入的游戏 ----
        public const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_SCANCODE = 0x0008;

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }
        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public InputUnion u; }

        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint uCode, uint uMapType);

        private static bool IsExtended(byte vk)
        {
            switch (vk)
            {
                case 0x25: case 0x26: case 0x27: case 0x28: // 方向键
                case 0x24: case 0x23: case 0x21: case 0x22: // Home End PgUp PgDn
                case 0x2D: case 0x2E:                       // Insert Delete
                case 0x90: case 0x2C: case 0x91:            // NumLock PrintScreen ScrollLock
                case 0x5B: case 0x5C: case 0x5D:            // 左Win 右Win Menu
                    return true;
                default: return false;
            }
        }

        // 自己的完整性等级：低完整性进程发的键鼠输入会被系统丢掉，必须能在日志里看到
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("advapi32.dll", SetLastError = true)] public static extern bool OpenProcessToken(IntPtr p, uint acc, out IntPtr tok);
        [DllImport("advapi32.dll", SetLastError = true)] public static extern bool GetTokenInformation(IntPtr tok, int cls, IntPtr buf, int len, out int ret);
        [DllImport("advapi32.dll")] public static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
        [DllImport("advapi32.dll")] public static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);

        public static string IntegrityLevel()
        {
            try
            {
                IntPtr tok;
                if (!OpenProcessToken(GetCurrentProcess(), 0x0008, out tok)) return "unknown";
                string r = TokenIntegrity(tok);
                CloseHandle(tok);
                return r;
            }
            catch { return "unknown"; }
        }

        // 目标进程的完整性：高于本进程时 UIPI 会把键鼠输入丢掉（鼠标光标移动是全局的，所以
        // 会出现「光标能动人、按键没反应」这种很误导人的现象）
        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        public static string ProcessIntegrity(uint pid)
        {
            try
            {
                IntPtr h = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
                if (h == IntPtr.Zero) return "?";
                IntPtr tok;
                string r = "?";
                if (OpenProcessToken(h, 0x0008, out tok))
                {
                    r = TokenIntegrity(tok);
                    CloseHandle(tok);
                }
                CloseHandle(h);
                return r;
            }
            catch { return "?"; }
        }

        private static string TokenIntegrity(IntPtr tok)
        {
            int need = 0;
            GetTokenInformation(tok, 25, IntPtr.Zero, 0, out need);
            IntPtr buf = Marshal.AllocHGlobal(need > 0 ? need : 256);
            int ret;
            string r = "unknown";
            if (GetTokenInformation(tok, 25, buf, need > 0 ? need : 256, out ret))
            {
                IntPtr sid = Marshal.ReadIntPtr(buf);
                int cnt = Marshal.ReadByte(GetSidSubAuthorityCount(sid)) - 1;
                int lv = Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)cnt));
                switch (lv)
                {
                    case 0x1000: r = "Low"; break;
                    case 0x2000: r = "Medium"; break;
                    case 0x3000: r = "High"; break;
                    case 0x4000: r = "System"; break;
                    default: r = "0x" + lv.ToString("X"); break;
                }
            }
            Marshal.FreeHGlobal(buf);
            return r;
        }

        // 扫描码注入；SendInput 失败（被拒绝/无权限）时退回 keybd_event
        public static bool SendKey(byte vk, bool up)
        {
            ushort scan = (ushort)MapVirtualKey(vk, 0);
            // Menu 键（VK_APPS）是 E0 5D 扩展键，没有独立扫描码。按扫描码注入时
            // 系统按键盘布局反查 VK，部分程序（资源管理器、游戏）收不到右键菜单；
            // 这里改走 VK 注入，保证消息里的虚拟键就是 VK_APPS。
            bool vkMode = vk == 0x5D;
            uint flags = (vkMode ? 0u : KEYEVENTF_SCANCODE) | (up ? KEYEVENTF_KEYUP : 0);
            if (IsExtended(vk)) flags |= KEYEVENTF_EXTENDEDKEY;
            var inp = new INPUT[1];
            inp[0].type = INPUT_KEYBOARD;
            inp[0].u.ki = new KEYBDINPUT
            {
                wVk = vkMode ? vk : (byte)0,
                wScan = scan,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = IntPtr.Zero
            };
            uint sent = SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
            if (sent == 1) return true;
            keybd_event(vk, (byte)scan, up ? KEYEVENTF_KEYUP : 0u, UIntPtr.Zero);
            return false;
        }

        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);

        // 注入后回读按键状态：SendInput 返回 1 不代表按键真的进了系统（UIPI 会静默丢弃）。
        // 用来区分「系统层就没按下去」和「按下了但目标程序不认」。
        public static bool IsKeyDown(byte vk)
        {
            try { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
            catch { return false; }
        }
    }

    public static class XInputLib
    {
        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] private static extern uint Get14(uint i, out XINPUT_STATE s);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] private static extern uint Get910(uint i, out XINPUT_STATE s);
        private static int _which;

        // 中间 Xbox/Guide 键不在公开 API 里；xinput1_4 的未公开序号 100（XInputGetStateEx）会带 0x0400 位
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)] private static extern IntPtr LoadLibrary(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr hModule, IntPtr ordinal);
        private delegate uint XInputGetStateExProc(uint index, out XINPUT_STATE state);
        private static XInputGetStateExProc _getEx;
        private static bool _getExInit;

        private static void InitGetEx()
        {
            if (_getExInit) return;
            _getExInit = true;
            try
            {
                IntPtr h = GetModuleHandle("xinput1_4.dll");
                if (h == IntPtr.Zero) { try { h = LoadLibrary("xinput1_4.dll"); } catch { } }
                if (h == IntPtr.Zero) return;
                IntPtr p = GetProcAddress(h, new IntPtr(100));
                if (p != IntPtr.Zero) _getEx = Marshal.GetDelegateForFunctionPointer<XInputGetStateExProc>(p);
            }
            catch { }
        }

        public static bool HasGuideSupport { get { InitGetEx(); return _getEx != null; } }

        public static uint GetEx(uint index, out XINPUT_STATE s)
        {
            InitGetEx();
            if (_getEx == null) { s = default(XINPUT_STATE); return 1167; }
            return _getEx(index, out s);
        }

        public static bool TryLoad()
        {
            try { XINPUT_STATE s; Get14(0, out s); _which = 1; return true; } catch { }
            try { XINPUT_STATE s; Get910(0, out s); _which = 2; return true; } catch { }
            _which = 0;
            return false;
        }

        public static uint Get(uint i, out XINPUT_STATE s)
        {
            if (_which == 1) return Get14(i, out s);
            if (_which == 2) return Get910(i, out s);
            s = default(XINPUT_STATE);
            return 1167;
        }
    }
}
