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
    }
}
