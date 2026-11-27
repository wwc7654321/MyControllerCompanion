using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace MyControllerCompanion.Tray
{
    // 左边拖滑块、右边显示/可输入当前值。给死区、鼠标速度、滚轮速度这类连续数值用：
    // 只看数字不知道快慢，拖一下最直观；框里仍能精确输入。
    internal sealed class SliderBox : Panel
    {
        private readonly TrackBar _bar;
        private readonly TextBox _box;
        private readonly double _min;
        private readonly double _max;
        private readonly int _decimals;
        private bool _sync;

        public event EventHandler ValueChanged;

        public SliderBox(double min, double max, int decimals, int boxWidth, int height)
        {
            _min = min;
            _max = max;
            _decimals = decimals;

            Height = height;
            Margin = Padding.Empty;

            _bar = new TrackBar
            {
                Minimum = 0,
                Maximum = 1000,
                TickStyle = TickStyle.None,
                SmallChange = 5,
                LargeChange = 50,
                AutoSize = false,
                Dock = DockStyle.Fill
            };
            _box = new TextBox
            {
                Width = boxWidth,
                Dock = DockStyle.Right,
                TextAlign = HorizontalAlignment.Right
            };
            Controls.Add(_bar);
            Controls.Add(_box);

            _bar.ValueChanged += (s, e) =>
            {
                if (_sync) return;
                _sync = true;
                try { _box.Text = Format(FromBar(_bar.Value)); }
                finally { _sync = false; }
                RaiseChanged();
            };
            // 边输边跟随（只在整串能解析时），回车/离开时再按范围夹一次并规范化
            _box.TextChanged += (s, e) =>
            {
                if (_sync) return;
                double v;
                if (!TryParse(_box.Text, out v)) return;
                _sync = true;
                try { _bar.Value = ToBar(Clamp(v)); }
                finally { _sync = false; }
                RaiseChanged();
            };
            _box.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                e.Handled = true;
                CommitText();
            };
            _box.Leave += (s, e) => CommitText();
        }

        [System.ComponentModel.Browsable(false)]
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public double Value
        {
            get
            {
                double v;
                return TryParse(_box.Text, out v) ? Clamp(v) : FromBar(_bar.Value);
            }
            set
            {
                _sync = true;
                try
                {
                    double v = Clamp(value);
                    _bar.Value = ToBar(v);
                    _box.Text = Format(v);
                }
                finally { _sync = false; }
            }
        }

        // 把框里的文字按范围夹一次并规范化（回车/离开时调用）
        private void CommitText()
        {
            double v;
            if (!TryParse(_box.Text, out v)) v = Value;
            v = Clamp(v);
            _sync = true;
            try
            {
                _bar.Value = ToBar(v);
                _box.Text = Format(v);
            }
            finally { _sync = false; }
        }

        // 自检用：模拟拖滑块 / 直接改框里的文字（都会触发 ValueChanged）
        internal void SetBarForTest(double value)
        {
            _bar.Value = ToBar(Clamp(value));
        }

        internal void TypeForTest(string text)
        {
            _box.Text = text;
        }

        private void RaiseChanged()
        {
            var h = ValueChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        private double Clamp(double v)
        {
            if (double.IsNaN(v)) return _min;
            return Math.Max(_min, Math.Min(_max, v));
        }

        private int ToBar(double v)
        {
            if (_max <= _min) return 0;
            return (int)Math.Round((v - _min) / (_max - _min) * 1000.0);
        }

        private double FromBar(int bar)
        {
            return _min + (_max - _min) * (bar / 1000.0);
        }

        private string Format(double v)
        {
            return v.ToString(_decimals <= 0 ? "0" : "0." + new string('0', _decimals), CultureInfo.InvariantCulture);
        }

        private static bool TryParse(string s, out double v)
        {
            return double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }
    }
}
