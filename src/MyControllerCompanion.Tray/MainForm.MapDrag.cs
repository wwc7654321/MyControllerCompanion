using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Tray
{
    // 映射图上的「拖键建映射」：把键盘键块拖到手柄按钮上，或点未映射的虚线空槽选键。
    // 落点后统一走 AssignKeyToButton：改键位框 → 已有 TextChanged 保存 → 重画映射图 → 滚到该行并闪一下。
    public sealed partial class MainForm
    {
        private void HookMapDrag()
        {
            _visual.KeyAssigned += AssignKeyToButton;
            _visual.SlotClicked += ShowKeyMenuForButton;
            _visual.KeyRejected += OnKeyRejected;
        }

        // 拖的这颗键没有对应的注入动作（符号键、大写锁定）：当场告诉人，别让人以为拖拽坏了。
        // 以前这里直接把图上的短名写进键位框（⌫ → Bksp），引擎不认识，配置看着有值、实际什么都不发。
        private void OnKeyRejected(string keyId)
        {
            Log("map drag rejected: '" + keyId + "' 没有对应的注入动作");
            try
            {
                _tips.Show("这颗键暂不支持映射（" + keyId + "）", _visual,
                    Math.Max(0, _visual.Width / 2 - 80), Math.Max(0, _visual.Height / 2), 2200);
            }
            catch { }
        }

        private void AssignKeyToButton(string key, string button)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(button)) return;
            if (!CanEditMapping())
            {
                Log("map assign ignored: 当前配置不可编辑（" + button + "=" + key + "）");
                return;
            }
            if (!_btnBoxes.TryGetValue(button, out var box) || box == null) return;
            box.Text = key;
            SyncVisual();
            RevealMappingRow(button);
            Log("map assign: " + button + "=" + key + "（拖拽/空槽）");
        }

        private void RevealMappingRow(string button)
        {
            if (!_btnBoxes.TryGetValue(button, out var box) || box == null) return;
            // 单视图下当前停在「映射图」页时先切回配置页，否则滚了也看不见
            if (_viewTabs.SelectedTab != _configTab) _viewTabs.SelectedTab = _configTab;
            var row = box.Parent ?? (Control)box;
            _configScroll.ScrollControlIntoView(row);
            FlashRow(row);
        }

        // 闪一下底色，确认「滚到的就是这一行」
        private void FlashRow(Control row)
        {
            if (row == null) return;
            Color old = row.BackColor;
            row.BackColor = Color.FromArgb(0xFF, 0xF3, 0xC4);
            var t = new Timer { Interval = 800 };
            t.Tick += (s, e) =>
            {
                t.Stop();
                t.Dispose();
                try { if (!row.IsDisposed) row.BackColor = old; } catch { }
            };
            t.Start();
        }

        // 点空槽：按分组列出键名，选中就写进这个按钮
        private void ShowKeyMenuForButton(string button)
        {
            if (string.IsNullOrEmpty(button)) return;
            if (!CanEditMapping())
            {
                Log("map slot ignored: 当前配置不可编辑（" + button + "）");
                return;
            }
            var menu = new ContextMenuStrip();
            void Add(ToolStripItemCollection into, string key)
                => into.Add(new ToolStripMenuItem(key, null, (s, e) => AssignKeyToButton(key, button)));

            var common = new ToolStripMenuItem("常用");
            foreach (var k in new[] { "Enter", "Space", "Esc", "Tab", "Backspace", "Shift", "Ctrl", "Alt", "Menu" }) Add(common.DropDownItems, k);
            menu.Items.Add(common);

            var mouse = new ToolStripMenuItem("鼠标 / 滚轮");
            foreach (var k in new[] { "MouseLeft", "MouseRight", "MouseMiddle", "MouseX1", "MouseX2", "WheelUp", "WheelDown" }) Add(mouse.DropDownItems, k);
            menu.Items.Add(mouse);

            var letters = new ToolStripMenuItem("字母");
            for (char c = 'A'; c <= 'Z'; c++) Add(letters.DropDownItems, c.ToString());
            menu.Items.Add(letters);

            var digits = new ToolStripMenuItem("数字");
            for (char c = '0'; c <= '9'; c++) Add(digits.DropDownItems, c.ToString());
            menu.Items.Add(digits);

            var numpad = new ToolStripMenuItem("小键盘");
            foreach (var k in new[] { "Num0", "Num1", "Num2", "Num3", "Num4", "Num5", "Num6", "Num7", "Num8", "Num9",
                                      "NumDot", "NumDiv", "NumMul", "NumSub", "NumAdd", "NumLock" }) Add(numpad.DropDownItems, k);
            menu.Items.Add(numpad);

            var special = new ToolStripMenuItem("特殊动作");
            foreach (var k in new[] { "SetEnable", "SetDisable", "TriggerEnable", "TogglePause", "Pass" }) Add(special.DropDownItems, k);
            menu.Items.Add(special);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("清除（None）", null, (s, e) => AssignKeyToButton("None", button)));

            menu.Show(Cursor.Position);
        }
    }
}
