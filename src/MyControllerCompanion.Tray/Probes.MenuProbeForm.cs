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
    }
}
