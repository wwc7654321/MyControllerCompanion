using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Tray
{
    /// <summary>
    /// 「把别的配置的映射方案拷到当前配置」的选择框。
    /// 只负责选源配置和范围（整份方案 / 只拷 15 个按键），真正的赋值在 MainForm 里做。
    /// </summary>
    public sealed class CopyMappingDialog : Form
    {
        private readonly List<Profile> _items = new List<Profile>();
        private readonly ListBox _list = new ListBox();
        private readonly CheckBox _chkFull = new CheckBox();
        private readonly Label _preview = new Label();
        private readonly float _scale = 1f;

        // 和主窗保持一致：按 96 DPI 逻辑像素写尺寸，再乘真实缩放比
        private int Sc(int v) { return (int)Math.Round(v * _scale, MidpointRounding.AwayFromZero); }

        public Profile SelectedProfile { get; private set; }
        public bool FullCopy { get; private set; } = true;

        public CopyMappingDialog(string targetName, List<Profile> candidates)
        {
            CreateHandle();
            _scale = DeviceDpi / 96f;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.None;
            Text = "拷贝键位方案";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Sc(470), Sc(376));

            var tip = new Label
            {
                Text = "把哪条配置的映射方案拷过来？\r\n当前配置：" + targetName + "（显示名 / 匹配方式 / 进程名不变）",
                AutoSize = false,
                AutoEllipsis = true,
                Location = new Point(Sc(12), Sc(10)),
                Size = new Size(Sc(446), Sc(40))
            };

            _list.Location = new Point(Sc(12), Sc(54));
            _list.Size = new Size(Sc(446), Sc(186));
            _list.IntegralHeight = false;
            _list.SelectedIndexChanged += (s, e) => UpdatePreview();
            _list.DoubleClick += (s, e) => Confirm();

            _chkFull.Text = "连死区 / 移动键 / 摇杆鼠标参数一起拷（不勾选则只拷 15 个按键）";
            _chkFull.Location = new Point(Sc(12), Sc(248));
            _chkFull.Size = new Size(Sc(446), Sc(24));
            _chkFull.Checked = true;
            _chkFull.CheckedChanged += (s, e) => UpdatePreview();

            _preview.Location = new Point(Sc(12), Sc(276));
            _preview.Size = new Size(Sc(446), Sc(40));
            _preview.ForeColor = Color.FromArgb(0x66, 0x6C, 0x77);

            var ok = new Button { Text = "拷贝", Location = new Point(Sc(288), Sc(328)), Size = new Size(Sc(82), Sc(30)) };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(Sc(376), Sc(328)), Size = new Size(Sc(82), Sc(30)) };
            ok.Click += (s, e) => Confirm();
            AcceptButton = ok;
            CancelButton = cancel;

            Controls.Add(tip);
            Controls.Add(_list);
            Controls.Add(_chkFull);
            Controls.Add(_preview);
            Controls.Add(ok);
            Controls.Add(cancel);

            foreach (var p in candidates)
            {
                _items.Add(p);
                _list.Items.Add(p.Name + "     ［" + ModeLabel(p.MatchMode) + "］");
            }
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
            UpdatePreview();
        }

        private void Confirm()
        {
            if (_list.SelectedIndex < 0)
            {
                MessageBox.Show(this, "先选一条要拷贝的配置。", "MyControllerCompanion");
                return;
            }
            SelectedProfile = _items[_list.SelectedIndex];
            FullCopy = _chkFull.Checked;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void UpdatePreview()
        {
            if (_list.SelectedIndex < 0) { _preview.Text = ""; return; }
            var m = _items[_list.SelectedIndex].Map;
            if (m == null) { _preview.Text = "（这条配置没有映射数据）"; return; }

            if (_chkFull.Checked)
            {
                _preview.Text = "整份方案：A=" + m.A + "  B=" + m.B + "  X=" + m.X + "  Y=" + m.Y
                    + "  LT=" + m.LT + "  RT=" + m.RT + "\r\n移动键=" + m.MoveKeys
                    + "  " + (m.StickMove ? "左摇杆移动" : "左摇杆不移动")
                    + "  " + (m.AimWithRightStick ? ("鼠标=" + (string.Equals(m.MouseStick, "left", StringComparison.OrdinalIgnoreCase) ? "左摇杆" : "右摇杆")) : "摇杆不控鼠标");
            }
            else
            {
                _preview.Text = "只拷按键：A=" + m.A + "  B=" + m.B + "  X=" + m.X + "  Y=" + m.Y
                    + "\r\nLB=" + m.LB + "  RB=" + m.RB + "  LT=" + m.LT + "  RT=" + m.RT
                    + "  Start=" + m.Start + "  Back=" + m.Back;
            }
        }

        private static string ModeLabel(string mode)
        {
            if (string.Equals(mode, "Desktop", StringComparison.OrdinalIgnoreCase)) return "桌面";
            if (string.Equals(mode, "Fullscreen", StringComparison.OrdinalIgnoreCase)) return "全屏";
            return "进程";
        }
    }
}
