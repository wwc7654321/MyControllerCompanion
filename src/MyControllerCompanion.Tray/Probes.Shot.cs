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
    }
}
