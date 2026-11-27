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
        // 自检用：切换视图后同步跑完布局，让 --layout-test 能读到真实宽度
        internal void SetLayoutModeForTest(int index)
        {
            if (index < 0 || index > 1) throw new ArgumentOutOfRangeException(nameof(index));
            _cmbLayout.SelectedIndex = index;
            Application.DoEvents();
        }

        // 自检用：切换选中行并读删除按钮状态
        internal int ProfileCountForTest => _profiles.Count;

        internal string ProfileNameForTest(int i) => i >= 0 && i < _profiles.Count ? _profiles[i].Name : "";

        internal bool DeleteEnabledForTest => _btnDelete.Enabled;

        // 最小化启动自检：窗口状态 + 首次布局有没有在还原后补上
        internal string MinimizeStateForTest => "state=" + WindowState + " taskbar=" + ShowInTaskbar + " visible=" + Visible;

        internal bool LayoutDoneForTest => _layoutDone;

        internal string PauseLightForTest => _pauseLight.ForeColor.Name;

        internal bool PauseCheckedForTest => _chkGlobalPause.Checked;

        // 自检用：写一个按键框 → 触发 TextChanged 保存 → 再从磁盘读回，验证编辑链路
        internal bool MappingFieldEnabledForTest(string button) => _btnBoxes[button].Enabled;

        internal string MappingTextForTest(string button) => _btnBoxes[button].Text;

        internal void SetMappingTextForTest(string button, string text)
        {
            _btnBoxes[button].Text = text;
            Application.DoEvents();
        }

        internal string SavedDesktopAForTest()
        {
            var list = ProfilesStore.Load(_storePath);
            var d = list.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
            return d?.Map?.A;
        }

        internal void SetWheelStickForTest(int index)
        {
            // 沿用旧测试入口：2 = 右摇杆选「滚轮」，其他 = 右摇杆「无」
            _cmbRightStick.SelectedIndex = index == 2 ? 2 : 0;
            Application.DoEvents();
        }

        internal string SavedWheelForTest()
        {
            var list = ProfilesStore.Load(_storePath);
            var d = list.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
            return d == null ? "none" : d.Map.WheelStick + "/" + d.Map.WheelSpeed + "/repeat=" + d.Map.KeyRepeat;
        }

        internal void SetAutostartForTest(bool on)
        {
            ApplyAutostart(on, false);
            Application.DoEvents();
        }

        internal string PadStatusTextForTest => _padStatus == null ? "" : _padStatus.Text;

        internal string AutostartErrorForTest => _autostartError;

        internal bool DpadFieldEnabledForTest(string button) => _btnBoxes[button].Enabled;

        internal void SetCaptureModeForTest(bool on)
        {
            _chkCaptureMode.Checked = on;
            Application.DoEvents();
        }

        internal bool MouseHookInstalledForTest => _mouseHook != IntPtr.Zero;

        internal string StickRolesForTest()
        {
            if (SelectedIndex < 0) return "";
            var map = _profiles[SelectedIndex].Map;
            return StickRoles.Of(map, true) + "/" + StickRoles.Of(map, false);
        }

        internal void ScrollConfigToBottomForTest()
        {
            if (_configScroll != null && _configTable != null)
                _configScroll.AutoScrollPosition = new Point(0, _configTable.Bottom);
            Application.DoEvents();
        }

        internal void SetDpadMoveForTest(bool on)
        {
            _cmbDpad.SelectedIndex = on ? 1 : 4;
            Application.DoEvents();
        }

        internal void SetPausedForTest(bool paused)
        {
            _chkGlobalPause.Checked = paused;
            Application.DoEvents();
        }

        internal void SelectProfileForTest(int index)        {
            if (index < 0 || index >= _profiles.Count) throw new ArgumentOutOfRangeException(nameof(index));
            SelectedIndex = index;
            Application.DoEvents();
        }

        internal KeyTextBox KeyBoxForTest(string button) => _btnBoxes.TryGetValue(button, out var tb) ? tb as KeyTextBox : null;

        // 自检用：单独捕获按钮 / 「捕获一个」的自动跳框
        internal int CaptureButtonCountForTest => _captureBtns.Count;

        internal int BoxCountForTest => _btnBoxes.Count;

        internal void ClickCaptureButtonForTest(string button)
        {
            if (_captureBtns.TryGetValue(button, out var cb)) cb.PerformClick();
            Application.DoEvents();
        }

        internal string CaptureStateForTest()
        {
            string armed = _armedBox == null ? "-" : (_armedBox.Tag as string ?? "?");
            string focused = "-";
            foreach (var kv in _keyOrder)
                if (kv.Focused) { focused = kv.Tag as string ?? "?"; break; }
            return "armed=" + armed + " focused=" + focused
                + " global=" + _chkCaptureMode.Checked + " text='" + _chkCaptureMode.Text + "'";
        }

        // 自检用：塞几条假的切换记录，看「时间/变化/窗口」三列和【】截断效果
        internal void FeedHistoryForTest(params string[] lines)
        {
            foreach (var s in lines) AppendLog(s);
            Application.DoEvents();
        }

        internal string SlidersForTest =>
            "deadzone=" + _slDeadzone.Value.ToString("0.##") + " mouse=" + _slMouseSpeed.Value + " wheel=" + _slWheelSpeed.Value;

        internal void DragSliderForTest(string which, double v)
        {
            if (which == "deadzone") _slDeadzone.SetBarForTest(v);
            else if (which == "mouse") _slMouseSpeed.SetBarForTest(v);
            else if (which == "wheel") _slWheelSpeed.SetBarForTest(v);
            Application.DoEvents();
        }

        internal void TypeSliderForTest(string which, string text)
        {
            if (which == "deadzone") _slDeadzone.TypeForTest(text);
            else if (which == "mouse") _slMouseSpeed.TypeForTest(text);
            else if (which == "wheel") _slWheelSpeed.TypeForTest(text);
            Application.DoEvents();
        }

        // 从磁盘重读桌面配置的三个数值，确认滑块真的写进去了
        internal string SavedSliderValuesForTest()
        {
            var list = ProfilesStore.Load(_storePath);
            var d = list.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
            if (d == null) return "no-desktop";
            return "deadzone=" + d.Map.Deadzone.ToString("0.##") + " mouse=" + d.Map.MouseSpeed + " wheel=" + d.Map.WheelSpeed;
        }

        internal string SplitToggleForTest => _btnSplitToggle == null ? "null"
            : "visible=" + _btnSplitToggle.Visible + " text=" + _btnSplitToggle.Text
              + " bounds=" + _btnSplitToggle.Bounds + " mapCollapsed=" + _splitRight.Panel2Collapsed
              + " form=" + Width + " split=" + _splitRight.Width + " dist=" + _splitRight.SplitterDistance;

        internal void ClickSplitToggleForTest()
        {
            if (_btnSplitToggle != null) _btnSplitToggle.PerformClick();
            Application.DoEvents();
            // 收起/展开会改窗口宽度，布局要等下一次消息循环才落地
            System.Threading.Thread.Sleep(80);
            Application.DoEvents();
        }

        // 自检用：模拟用户拖动列头改列宽
        internal void DragRecentColumnForTest(int index, int width)
        {
            if (_recentSwitches.Columns.Count > index) _recentSwitches.Columns[index].Width = width;
            Application.DoEvents();
        }

        internal void SetMatchModeForTest(int index)
        {
            _cmbMatchMode.SelectedIndex = index;
            Application.DoEvents();
        }

        internal string MatchModeUiForTest
        {
            get
            {
                if (SelectedIndex < 0) return "no-selection";
                var p = _profiles[SelectedIndex];
                return "mode=" + p.MatchMode + " items=" + _cmbMatchMode.Items.Count
                    + " processEnabled=" + _txtProcess.Enabled + " titleEnabled=" + _txtWindowTitle.Enabled
                    + " pickEnabled=" + (_btnPickWindow != null && _btnPickWindow.Enabled);
            }
        }

        internal string ProcRowForTest => "row=" + (_txtProcess.Parent == null ? -1 : _txtProcess.Parent.Width)
            + " txt=" + _txtProcess.Bounds
            + " btn=" + (_btnPickWindow == null ? "null" : _btnPickWindow.Bounds.ToString() + " vis=" + _btnPickWindow.Visible + " en=" + _btnPickWindow.Enabled);

        // 启动按钮：可见 / 可点 / 记住的路径（自检读状态用，不真的开进程）
        internal string LaunchButtonForTest => _btnLaunch == null ? "null"
            : "visible=" + _btnLaunch.Visible + " enabled=" + _btnLaunch.Enabled + " text=" + _btnLaunch.Text
              + " bounds=" + _btnLaunch.Bounds
              + " shown='" + (_txtExePath == null ? "" : _txtExePath.Text) + "'"
              + " path='" + (SelectedIndex >= 0 && SelectedIndex < _profiles.Count ? (_profiles[SelectedIndex].ExePath ?? "") : "") + "'";

        internal string LaunchNowForTest() { int pid = OnLaunchApp(); return "pid=" + pid + " " + LaunchButtonForTest; }

        internal void SetPauseComboForTest(string s)
        {
            _txtPauseCombo.Text = s ?? "";
            Application.DoEvents();
        }

        // 自检用：停掉真实轮询，塞一份假输入画出来看效果
        internal void SetLiveForTest(ushort buttons, byte lt, byte rt, short lx, short ly, short rx, short ry)
        {
            if (_padTimer != null) _padTimer.Stop();
            _visual.SetLive(new PadInput
            {
                Connected = true,
                Buttons = buttons,
                LeftTrigger = lt,
                RightTrigger = rt,
                LeftX = lx,
                LeftY = ly,
                RightX = rx,
                RightY = ry
            });
            Application.DoEvents();
        }
    }
}
