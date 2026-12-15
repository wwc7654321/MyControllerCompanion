using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Tray
{
    // 「选窗口」：列出桌面上当前可见的窗口，选中后拿它的进程名/exe 路径。
    // 用窗口反查进程，比让用户去任务管理器里找进程名省事。
    internal sealed class WindowPickerDialog : Form
    {
        private readonly ListView _list = new ListView();
        private readonly CheckBox _chkAlsoTitle = new CheckBox
        {
            Text = "同时限定到窗口名（填进「窗口名」一栏）",
            AutoSize = true,
            Margin = new Padding(8, 12, 0, 0)
        };
        private readonly List<WindowTools.WindowEntry> _entries;
        public WindowTools.WindowEntry Selected { get; private set; }
        public bool FillTitle => _chkAlsoTitle.Checked;
        internal int ItemCountForTest => _list.Items.Count;

        // forAdd = 「从窗口新建配置」用的对话框：
        // 不勾 = 按进程匹配（等价于选 exe，但不用去找文件）；勾 = 按窗口名匹配（进程名 + 窗口名两层）
        public WindowPickerDialog(bool forAdd = false)
        {
            Text = forAdd ? "选窗口（新建配置）" : "选窗口（拿到它的进程名）";
            if (forAdd) _chkAlsoTitle.Text = "同时按窗口名匹配（不勾 = 只按进程名匹配）";
            Width = 760;
            Height = 520;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            Font = new Font("Microsoft YaHei UI", 9f);

            _entries = WindowTools.GetWindows();
            _entries.Sort((a, b) =>
            {
                int c = string.Compare(a.Process, b.Process, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
            });

            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.MultiSelect = false;
            _list.HideSelection = false;
            _list.Columns.Add("窗口标题", 430);
            _list.Columns.Add("进程名", 150);
            _list.Columns.Add("exe 路径", 320);
            foreach (var e in _entries)
                _list.Items.Add(new ListViewItem(new[] { e.Title, e.Process, e.ExePath }));
            if (_list.Items.Count > 0) _list.Items[0].Selected = true;

            var bar = new Panel { Dock = DockStyle.Bottom, Height = 46 };
            var ok = new Button { Text = "用这个", Dock = DockStyle.Right, Width = 96, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "取消", Dock = DockStyle.Right, Width = 96, DialogResult = DialogResult.Cancel };
            var hint = new Label
            {
                Text = forAdd
                    ? "双击也行；数据是打开这一刻的窗口。窗口名会原样填入，之后可以再改（末尾 * = 前缀匹配）"
                    : "双击也行；数据是打开这一刻的窗口",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 0, 0),
                ForeColor = Color.Gray
            };
            bar.Controls.Add(hint);
            bar.Controls.Add(cancel);
            bar.Controls.Add(ok);

            var titleBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(4, 0, 0, 0) };
            titleBar.Controls.Add(_chkAlsoTitle);

            Controls.Add(_list);
            Controls.Add(titleBar);
            Controls.Add(bar);
            AcceptButton = ok;
            CancelButton = cancel;
            _list.DoubleClick += (s, e) => { if (_list.SelectedIndices.Count > 0) { DialogResult = DialogResult.OK; Close(); } };
            ok.Click += (s, e) =>
            {
                if (_list.SelectedIndices.Count == 0)
                {
                    DialogResult = DialogResult.Cancel;
                    return;
                }
                Selected = _entries[_list.SelectedIndices[0]];
            };
        }
    }
}
