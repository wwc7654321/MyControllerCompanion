using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Tray
{
    public sealed partial class MainForm
    {
        // 捕获鼠标中键/侧键：低级鼠标钩子，只在「捕获按键」开启时安装
        private delegate IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam);

        // ---- 捕获：两种入口 ----        // 1) 每个键位框右边的 ✋：只截这一个框，框失焦就弹起；
        // 2) 顶部「捕获一个」：填完一个键，松开后自动跳到下一个框，一直走到底。
        private bool IsCapturing(TextBox tb) => tb != null && (_chkCaptureMode.Checked || tb == _armedBox);

        private void ToggleBoxCapture(KeyTextBox tb)
        {
            if (tb == null || tb.IsDisposed) return;
            if (_armedBox == tb) { DisarmBox(tb); return; }
            if (!CanEditMapping()) return;
            if (_armedBox != null) DisarmBox(_armedBox);
            _armedBox = tb;
            if (_captureBtns.TryGetValue(tb.Tag as string ?? "", out var cb))
            {
                cb.BackColor = Color.FromArgb(0xC8, 0xE0, 0xC8);
                cb.FlatAppearance.MouseOverBackColor = Color.FromArgb(0xC8, 0xE0, 0xC8);
            }
            _captureTarget = tb;
            tb.Focus();
            tb.SelectionStart = tb.TextLength;
        }

        private void DisarmBox(KeyTextBox tb)
        {
            if (_armedBox != tb) return;
            _armedBox = null;
            _captureTarget = null;
            if (tb != null && _captureBtns.TryGetValue(tb.Tag as string ?? "", out var cb))
            {
                cb.BackColor = Color.FromArgb(0xF1, 0xF3, 0xF6);
                cb.FlatAppearance.MouseOverBackColor = Color.FromArgb(0xDB, 0xE2, 0xEA);
            }
        }

        // 「捕获一个」填完一个键后，跳到下一个键位框继续（到底就停）
        private void AdvanceToNextBox(KeyTextBox from)
        {
            int i = from == null ? -1 : _keyOrder.IndexOf(from);
            if (i < 0 || i + 1 >= _keyOrder.Count)
            {
                SetCaptureMode(false);
                return;
            }
            var next = _keyOrder[i + 1];
            _captureTarget = next;
            next.Focus();
            next.SelectionStart = next.TextLength;
        }

        private void SetCaptureMode(bool on)
        {
            _chkCaptureMode.Checked = on;
            if (!on)
            {
                _captureTarget = null;
                _advanceFrom = null;
                _advanceKey = Keys.None;
            }
        }

        private void OnMappingKeyDown(object sender, KeyEventArgs e)
        {
            var tb = sender as TextBox;
            if (!IsCapturing(tb) || !CanEditMapping()) return;

            // 退格/删除在捕获模式下先当普通编辑用：框里有字就删字。
            // 框已经空了再按退格，不直接填值，而是在候选里给出「Backspace」让用户自己确认。
            if (e.KeyCode == Keys.Back)
            {
                if (tb.Text.Length == 0)
                {
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                    KeyTextBox.ShowChoices(tb as KeyTextBox, "Backspace");
                }
                return;
            }
            if (e.KeyCode == Keys.Delete) return;

            e.SuppressKeyPress = true;
            e.Handled = true;
            _captureTarget = tb;
            Keys modifier = ModifierFlag(e.KeyCode);
            if (modifier != Keys.None)
            {
                _capturePressedModifiers |= modifier;
                _captureModifiers = _capturePressedModifiers;
                StartModifierCaptureTimer();
                return;
            }
            if (e.KeyCode == Keys.Escape)
            {
                CancelCapture();
                return;
            }
            _captureModifiers = _capturePressedModifiers | (e.Modifiers & (Keys.Control | Keys.Shift | Keys.Alt));
            string key = KeyName(e.KeyCode);
            if (!string.IsNullOrEmpty(key))
            {
                string chord = ModifierNames(_captureModifiers);
                if (chord.Length > 0) chord += "+";
                _captureTimer?.Stop();
                _captureTarget = null;
                _capturePressedModifiers = Keys.None;
                tb.Text = chord + key;
                _chkCaptureMode.Text = "捕获一个";
                if (_chkCaptureMode.Checked)
                {
                    // 全局模式：记住这一框和按下的键，松开后跳到下一个
                    _advanceFrom = tb as KeyTextBox;
                    _advanceKey = e.KeyCode;
                }
                else DisarmBox(tb as KeyTextBox);
            }
        }

        private void OnMappingKeyUp(object sender, KeyEventArgs e)
        {
            if (_advanceFrom != null && e.KeyCode == _advanceKey)
            {
                var from = _advanceFrom;
                _advanceFrom = null;
                _advanceKey = Keys.None;
                AdvanceToNextBox(from);
                return;
            }
            if (!_chkCaptureMode.Checked || _captureTarget == null) return;
            Keys modifier = ModifierFlag(e.KeyCode);
            if (modifier != Keys.None)
            {
                _capturePressedModifiers &= ~modifier;
                Keys physical = Control.ModifierKeys & (Keys.Control | Keys.Shift | Keys.Alt);
                _captureModifiers = _capturePressedModifiers | physical;
                if (_captureModifiers != Keys.None) StartModifierCaptureTimer();
            }
        }

        private void StartModifierCaptureTimer()
        {
            if (_captureTimer == null)
            {
                _captureTimer = new System.Windows.Forms.Timer { Interval = 700 };
                _captureTimer.Tick += (s, args) =>
                {
                    _captureTimer.Stop();
                    if (_captureTarget == null || !_chkCaptureMode.Checked) return;
                    TextBox target = _captureTarget;
                    string chord = ModifierNames(_captureModifiers);
                    if (chord.Length > 0)
                    {
                        _captureTarget = null;
                        _capturePressedModifiers = Keys.None;
                        target.Text = chord;
                        _chkCaptureMode.Text = "捕获一个";
                    }
                };
            }
            _captureTimer.Stop();
            _captureTimer.Start();
        }

        private static string ModifierNames(Keys modifiers)
        {
            var parts = new List<string>();
            if ((modifiers & Keys.Control) != 0) parts.Add("Ctrl");
            if ((modifiers & Keys.Alt) != 0) parts.Add("Alt");
            if ((modifiers & Keys.Shift) != 0) parts.Add("Shift");
            return string.Join("+", parts);
        }

        private static string KeyName(Keys key)
        {
            if (key >= Keys.A && key <= Keys.Z) return key.ToString();
            if (key >= Keys.D0 && key <= Keys.D9) return ((int)key - (int)Keys.D0).ToString();
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9) return "Num" + ((int)key - (int)Keys.NumPad0);
            switch (key)
            {
                case Keys.Decimal: return "NumDot";
                case Keys.Divide: return "NumDiv";
                case Keys.Multiply: return "NumMul";
                case Keys.Subtract: return "NumSub";
                case Keys.Add: return "NumAdd";
            }
            switch (key)
            {
                case Keys.Space: return "Space";
                case Keys.Enter: return "Enter";
                case Keys.Tab: return "Tab";
                case Keys.Back: return "Backspace";
                case Keys.Apps: return "Menu";
                case Keys.Escape: return "Esc";
                default: return null;
            }
        }

        private void InstallMouseCaptureHook()
        {
            if (_mouseHook != IntPtr.Zero) return;
            try
            {
                _mouseHookProc = OnMouseHook;
                _mouseHook = SetWindowsHookEx(14 /*WH_MOUSE_LL*/, _mouseHookProc, GetModuleHandle(null), 0);
            }
            catch { }
        }

        private void UninstallMouseCaptureHook()
        {
            if (_mouseHook == IntPtr.Zero) return;
            try { UnhookWindowsHookEx(_mouseHook); } catch { }
            _mouseHook = IntPtr.Zero;
        }

        private void CancelCapture()
        {
            _captureTimer?.Stop();
            _captureTarget = null;
            _captureModifiers = Keys.None;
            _capturePressedModifiers = Keys.None;
            _advanceFrom = null;
            _advanceKey = Keys.None;
            UninstallMouseCaptureHook();
            _chkCaptureMode.Text = "捕获一个";
            _chkCaptureMode.Checked = false;
            if (_armedBox != null) DisarmBox(_armedBox);
        }
    }
}
