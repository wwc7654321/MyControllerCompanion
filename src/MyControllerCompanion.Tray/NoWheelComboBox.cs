using System.Windows.Forms;

namespace MyControllerCompanion.Tray
{
    // 鼠标悬停时滚轮一律不改选项：配置页里滚轮是滚动用的，误触下拉会悄悄改配置
    internal sealed class NoWheelComboBox : ComboBox
    {
        private const int WM_MOUSEWHEEL = 0x020A;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEWHEEL) return;
            base.WndProc(ref m);
        }
    }
}
