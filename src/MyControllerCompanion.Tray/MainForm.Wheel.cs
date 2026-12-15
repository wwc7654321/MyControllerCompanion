using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MyControllerCompanion.Tray
{
    public sealed partial class MainForm
    {
        // Windows 把 WM_MOUSEWHEEL 送给「有焦点的窗口」，不是光标下面的窗口。
        // 于是在右边输入框里编辑时，滚轮滚不到左边的配置列表——原生 ListView / Panel
        // 只有自己拿到焦点才会滚。这里在消息循环层拦一下，把滚轮转给光标下的可滚控件。
        private const int WM_MOUSEWHEEL = 0x020A;   // SendMessage 的声明在主文件里，这里复用

        private sealed class WheelRouter : IMessageFilter
        {
            private readonly MainForm _owner;

            public WheelRouter(MainForm owner) { _owner = owner; }

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != WM_MOUSEWHEEL) return false;
                try { return _owner.RouteWheel(m.WParam, m.LParam); }
                catch { return false; }   // 转发失败就当没管，别影响正常滚动
            }
        }

        private WheelRouter _wheelRouter;

        private void InstallWheelRouter()
        {
            if (_wheelRouter != null) return;
            _wheelRouter = new WheelRouter(this);
            Application.AddMessageFilter(_wheelRouter);
        }

        private void UninstallWheelRouter()
        {
            if (_wheelRouter == null) return;
            Application.RemoveMessageFilter(_wheelRouter);
            _wheelRouter = null;
        }

        // 光标下最深的可滚控件：列表，或开了 AutoScroll 且真的出现了滚动条的面板
        private Control ScrollTargetAt(Point screenPt)
        {
            Control found = null;
            FindScrollTarget(this, screenPt, ref found);
            return found;
        }

        private static void FindScrollTarget(Control root, Point pt, ref Control found)
        {
            for (int i = root.Controls.Count - 1; i >= 0; i--)
            {
                var c = root.Controls[i];
                if (c == null || c.IsDisposed || !c.Visible) continue;
                if (!c.RectangleToScreen(c.ClientRectangle).Contains(pt)) continue;
                FindScrollTarget(c, pt, ref found);
                if (found != null) return;
            }
            if (WantsWheel(root)) found = root;
        }

        private static bool WantsWheel(Control c)
        {
            var lv = c as ListView;
            if (lv != null) return lv.Items.Count > 0;
            var sc = c as ScrollableControl;
            if (sc != null && sc.AutoScroll) return sc.VerticalScroll.Visible || sc.HorizontalScroll.Visible;
            return false;
        }

        // 返回 true 表示这条滚轮消息已经自己消化掉，不要再交给焦点控件
        private bool RouteWheel(IntPtr wParam, IntPtr lParam)
        {
            if (IsDisposed || !IsHandleCreated || !Visible) return false;
            var target = ScrollTargetAt(Cursor.Position);
            if (target == null || !target.IsHandleCreated) return false;
            // 只跳过「焦点就在它自己身上」的情况（如 ListView 被点过）。
            // 不能用 ContainsFocus：中间键位表是个 Panel，键位输入框是它的子控件，
            // 焦点在输入框里时 ContainsFocus 也为真，但滚轮落在输入框上根本不会冒泡到面板——
            // 这正是「中间键位映射滚不动」的原因。
            if (target.Focused) return false;
            SendMessage(target.Handle, WM_MOUSEWHEEL, wParam, lParam);
            return true;
        }
    }
}
