using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MyControllerCompanion.Tray
{
    // 键位输入框：输入时弹出候选列表；选中只替换当前「+」分隔段。
    // 当整段正好等于一个键时，额外给出「xx(pulse:0)」= 长按连发。
    internal sealed class KeyTextBox : TextBox
    {
        private static readonly ListBox List = new ListBox
        {
            IntegralHeight = false,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Microsoft YaHei UI", 9f)
        };
        private static readonly ToolStripDropDown Drop = new ToolStripDropDown();
        private static readonly List<KeyValuePair<string, string>> Shown = new List<KeyValuePair<string, string>>();
        private static KeyTextBox _owner;
        private static bool _hideOnUp;   // 鼠标点选后等鼠标抬起再收列表
        private static string[] _keys = Array.Empty<string>();

        static KeyTextBox()
        {
            var host = new ToolStripControlHost(List) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false };
            Drop.Items.Add(host);
            Drop.Padding = Padding.Empty;
            Drop.AutoClose = false;
            // 不管是自己关还是被系统关，都把「正在点候选」的标记清掉，别把下次收起一起挡住
            Drop.Closed += (s, e) => { _hideOnUp = false; _owner = null; };
            List.MouseDown += (s, e) =>
            {
                // 在「按下」就选中：ListBox 拿焦点的同一串消息里可能先把列表关掉，
                // 等到 MouseUp/Click 时 owner 已经没了，点一下会白点。
                if (e.Button != MouseButtons.Left) return;
                int i = List.IndexFromPoint(e.Location);
                if (i < 0) i = List.SelectedIndex;
                Trace("list.mousedown loc=" + e.Location + " index=" + i);
                if (Apply(i, false)) _hideOnUp = true;
            };
            List.MouseUp += (s, e) =>
            {
                if (e.Button != MouseButtons.Left || !_hideOnUp) return;
                _hideOnUp = false;
                var box = _owner;
                HideList();
                if (box != null && !box.IsDisposed) box.Focus();
            };
            List.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { Apply(List.SelectedIndex); e.Handled = true; }
                else if (e.KeyCode == Keys.Escape) { HideList(); e.Handled = true; }
            };
        }

        // 自检用：打印候选列表的内部事件顺序
        internal static bool TraceEnabled;
        private static void Trace(string s)
        {
            if (TraceEnabled) Console.WriteLine("kbt: " + s);
        }

        // 自检用：直接摸到候选列表本身，往它发鼠标消息验证「点击真的能选中」
        internal static ListBox ListForTest => List;
        internal static ToolStripDropDown DropForTest => Drop;
        internal static bool VisibleForTest => Drop.Visible;

        public static void SetSuggestions(IEnumerable<string> keys)
        {
            _keys = keys.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            EnsureClickAwayFilter();
        }

        public static void Dismiss()
        {
            HideList();
        }

        // 主窗失活后调用：只有焦点还停在候选列表上（用户正在点它）才留着，否则收起
        public static void DismissIfFocusElsewhere()
        {
            if (!Drop.Visible) return;
            if (_hideOnUp) return;
            if (Drop.ContainsFocus) return;
            HideList();
        }

        private static bool _filterAdded;
        private static void EnsureClickAwayFilter()
        {
            if (_filterAdded) return;
            _filterAdded = true;
            Application.AddMessageFilter(new ClickAway());
        }

        // 点界面空白处/别的控件时收起候选列表（ToolStripDropDown 自己不会跟随焦点关闭）
        private sealed class ClickAway : IMessageFilter
        {
            public bool PreFilterMessage(ref Message m)
            {
                if (!Drop.Visible) return false;
                if (m.Msg != 0x0201 && m.Msg != 0x0204) return false; // 左/右键按下
                // 用消息自带的坐标（客户区 -> 屏幕），别用 Cursor.Position：
                // 后者在合成消息/拖拽时和真实落点对不上，会误判成「点在列表里」。
                var p = new MyControllerCompanion.Core.POINT
                {
                    X = (short)((int)m.LParam & 0xFFFF),
                    Y = (short)(((int)m.LParam >> 16) & 0xFFFF)
                };
                MyControllerCompanion.Core.Native.ClientToScreen(m.HWnd, ref p);
                var pos = new Point(p.X, p.Y);
                bool inDrop = Drop.Bounds.Contains(pos);
                bool inOwner = _owner != null && !_owner.IsDisposed
                    && _owner.RectangleToScreen(_owner.ClientRectangle).Contains(pos);
                Trace("clickaway msg=" + m.Msg + " pos=" + pos + " inDrop=" + inDrop + " inOwner=" + inOwner);
                if (!inDrop && !inOwner) HideList();
                return false;
            }
        }

        public KeyTextBox()
        {
            LostFocus += (s, e) => { Trace("lostfocus"); HideUnlessClickingList(); };
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (Focused) ShowList();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Drop.Visible && Shown.Count > 0)
            {
                if (e.KeyCode == Keys.Down) { MoveSelection(1); e.Handled = true; e.SuppressKeyPress = true; return; }
                if (e.KeyCode == Keys.Up) { MoveSelection(-1); e.Handled = true; e.SuppressKeyPress = true; return; }
                if (e.KeyCode == Keys.Enter) { Apply(List.SelectedIndex); e.Handled = true; e.SuppressKeyPress = true; return; }
                if (e.KeyCode == Keys.Escape) { HideList(); e.Handled = true; return; }
            }
            else if (e.KeyCode == Keys.Down)
            {
                ShowList();
            }
            base.OnKeyDown(e);
        }

        protected override void OnLeave(EventArgs e)
        {
            base.OnLeave(e);
            Trace("leave");
            HideUnlessClickingList();
        }

        // 焦点离开时列表该不该关：
        // 点候选项会让 ListBox 抢走焦点并先触发 LostFocus/Leave，此刻立刻关掉的话
        // 列表在鼠标消息处理完之前就没了，点一下等于没点。所以推迟一拍，确认不是点在候选上再关。
        private void HideUnlessClickingList()
        {
            if (!Drop.Visible || IsDisposed) return;
            if (_hideOnUp) return;              // 鼠标正点在候选上：等抬起再收
            if (Drop.ContainsFocus) return;
            if (Drop.Bounds.Contains(Cursor.Position)) return;
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed || !Drop.Visible) return;
                if (_hideOnUp || Drop.ContainsFocus || Drop.Bounds.Contains(Cursor.Position)) return;
                HideList();
            }));
        }

        // 直接给一组固定候选（不根据框里的文字过滤）。用于「捕获到退格但框是空的」这种情况：
        // 不直接把 Backspace 写进框里，弹出来让用户自己决定要不要选。
        public static void ShowChoices(KeyTextBox box, params string[] values)
        {
            if (box == null || box.IsDisposed || !box.Focused) return;
            Shown.Clear();
            foreach (var v in values)
                if (!string.IsNullOrEmpty(v)) Shown.Add(new KeyValuePair<string, string>(v, v));
            if (Shown.Count == 0) { HideList(); return; }

            List.BeginUpdate();
            List.Items.Clear();
            foreach (var kv in Shown) List.Items.Add(kv.Key);
            List.EndUpdate();
            List.SelectedIndex = 0;

            _owner = box;
            int w = Math.Max(box.Width, 180);
            int h = Math.Min(240, Math.Max(24, Shown.Count * List.ItemHeight + 4));
            List.Size = new Size(w, h);
            Drop.Size = new Size(w, h);
            Trace("show-choices " + string.Join("|", values));
            Drop.Show(box.PointToScreen(new Point(0, box.Height)));
        }

        private static void MoveSelection(int delta)
        {
            if (Shown.Count == 0) return;
            int i = Math.Max(0, Math.Min(Shown.Count - 1, List.SelectedIndex + delta));
            List.SelectedIndex = i;
        }

        private void ShowList()
        {
            if (!Visible || !Focused) return;
            Segment(out int segStart, out int segEnd);
            string seg = Text.Substring(segStart, segEnd - segStart);
            if (seg.Length == 0) { HideList(); return; }

            Shown.Clear();
            var matches = _keys.Where(k => k.IndexOf(seg, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            foreach (var k in matches)
                Shown.Add(new KeyValuePair<string, string>(k, k));

            // 精确匹配，或过滤后只剩唯一候选：追加「长按连发」选项（普通键同样允许前缀补齐）
            if (System.Text.RegularExpressions.Regex.IsMatch(seg, @"^[A-Za-z0-9]+$"))
            {
                string pulseKey = matches.FirstOrDefault(k => string.Equals(k, seg, StringComparison.OrdinalIgnoreCase));
                if (pulseKey == null)
                {
                    var prefixMatches = matches.Where(k => k.StartsWith(seg, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (prefixMatches.Count == 1) pulseKey = prefixMatches[0];
                    else if (matches.Count == 1) pulseKey = matches[0];
                }
                if (pulseKey != null)
                    Shown.Add(new KeyValuePair<string, string>(pulseKey + "（长按连发）", pulseKey + "(pulse:0)"));
            }
            // 整框是 A+B 形式：前面的段必须已识别，最后一段允许唯一前缀（Alt+Ta → Alt+Tab）
            string whole = Text.Trim();
            string prefix = "";
            string body = whole;
            if (body.StartsWith("[seq]", StringComparison.OrdinalIgnoreCase))
            {
                prefix = "[seq]";
                body = body.Substring(5).Trim();
            }
            bool hasPulse = body.IndexOf("pulse:", StringComparison.OrdinalIgnoreCase) >= 0
                || body.IndexOf('@') >= 0 || body.IndexOf('＠') >= 0;
            if (!hasPulse && body.Contains('+') && !body.Contains('(') && !body.Contains('（'))
            {
                var toks = body.Split('+');
                var resolved = new List<string>();
                bool ok = true;
                for (int i = 0; i < toks.Length; i++)
                {
                    string t = toks[i].Trim();
                    if (t.Length == 0) { ok = false; break; }
                    string exact = _keys.FirstOrDefault(k => string.Equals(k, t, StringComparison.OrdinalIgnoreCase));
                    if (exact != null) { resolved.Add(exact); continue; }
                    var cands = _keys.Where(k => k.StartsWith(t, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (i == toks.Length - 1 && cands.Count == 1) { resolved.Add(cands[0]); continue; }
                    ok = false;
                    break;
                }
                if (ok && resolved.Count > 1)
                {
                    string completed = string.Join("+", resolved);
                    if (prefix.Length == 0)
                    {
                        Shown.Add(new KeyValuePair<string, string>("[seq] " + completed + "（顺序按）", "\u0001[seq]" + completed));
                        Shown.Add(new KeyValuePair<string, string>(
                            "[seq] " + completed + "@3（按住前面的键，先点一次，之后每 3 秒一次，松开停）",
                            "\u0001[seq]" + completed + "@3"));
                    }
                    else
                    {
                        Shown.Add(new KeyValuePair<string, string>(
                            prefix + completed + "@3（按住前面的键，先点一次，之后每 3 秒一次，松开停）",
                            "\u0001" + prefix + completed + "@3"));
                    }
                }
            }

            if (Shown.Count == 0) { HideList(); return; }

            List.BeginUpdate();
            List.Items.Clear();
            foreach (var kv in Shown) List.Items.Add(kv.Key);
            List.EndUpdate();
            List.SelectedIndex = 0;

            _owner = this;
            int w = Math.Max(Width, 180);
            int h = Math.Min(240, Math.Max(24, Shown.Count * List.ItemHeight + 4));
            List.Size = new Size(w, h);
            Drop.Size = new Size(w, h);
            var p = PointToScreen(new Point(0, Height));
            Drop.Show(p);
        }

        private static void Apply(int index) => Apply(index, true);

        // 鼠标点选时先只填值、不关列表：等鼠标抬起再关，否则列表在按下时消失，
        // 抬起那一下会落到下面的控件上（比如误触发别的复选框）。
        private static bool Apply(int index, bool hide)
        {
            Trace("apply idx=" + index + " owner=" + (_owner == null ? "null" : "ok") + " shown=" + Shown.Count);
            if (_owner == null || index < 0 || index >= Shown.Count) return false;
            var box = _owner;
            string value = Shown[index].Value;
            if (value.Length > 0 && value[0] == '\u0001')
            {
                box.Text = value.Substring(1);
                box.SelectionStart = box.Text.Length;
                if (hide) HideList();
                box.Focus();
                return true;
            }
            box.Segment(out int start, out int end);
            string text = box.Text;
            box.Text = text.Substring(0, start) + value + text.Substring(end);
            box.SelectionStart = start + value.Length;
            if (hide) HideList();
            box.Focus();
            return true;
        }

        private static void HideList()
        {
            Trace("hide visible=" + Drop.Visible + " owner=" + (_owner == null ? "null" : "ok"));
            _hideOnUp = false;
            if (Drop.Visible) Drop.Close();
            _owner = null;
        }

        // 光标所在「+」段的范围
        public void Segment(out int start, out int end)
        {
            string text = Text;
            int caret = Math.Max(0, Math.Min(SelectionStart, text.Length));
            start = 0;
            for (int i = caret - 1; i >= 0; i--)
                if (text[i] == '+' || text[i] == '&') { start = i + 1; break; }
            end = text.Length;
            for (int i = caret; i < text.Length; i++)
                if (text[i] == '+' || text[i] == '&') { end = i; break; }
        }
    }
}
