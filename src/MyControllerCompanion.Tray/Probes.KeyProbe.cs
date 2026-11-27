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
    }
}
