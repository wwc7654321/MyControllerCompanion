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
        private static void Mode_fs_test(string[] args)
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
        }

        private static void Mode_fs_probe(string[] args)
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
        }

        private static void Mode_osd_wire_test(string[] args)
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
        }

        private static void Mode_osd_test(string[] args)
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
        }

        private static void Mode_topmost_probe(string[] args)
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
        }

        private static void Mode_guide_probe(string[] args)
        {
            Console.WriteLine("guide-support=" + XInputLib.HasGuideSupport);
            XINPUT_STATE s;
            uint r = XInputLib.GetEx(0, out s);
            Console.WriteLine("getex-result=" + r + " buttons=0x" + s.Gamepad.wButtons.ToString("X4"));
        }

        private static void Mode_pad_raw(string[] args)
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
        }

        private static void Mode_hid_probe(string[] args)
        {
            double sec = 20;
            if (args.Length >= 2) double.TryParse(args[1], out sec);
            HidProbe.Run(sec);
        }

        private static void Mode_hid_read(string[] args)
        {
            double sec = 20;
            if (args.Length >= 2) double.TryParse(args[1], out sec);
            HidProbe.ReadTest(sec);
        }

        private static void Mode_hid_caps(string[] args)
        {
            HidProbe.DumpCaps();
        }

        private static void Mode_probe(string[] args)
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
        }

        private static void Mode_autostart_report(string[] args)
        {
            Console.WriteLine(MainForm.AutostartReport());
        }
    }
}
