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
        // 组合键输入框的即时反馈：写法看不懂就标红，并把正确写法写在悬停说明里。
        // （这里只收「按键+按键@秒」，填动作名如 TogglePause 是没用的——引擎只需要知道哪两个键。）
        private void UpdatePauseComboHint()
        {
            string t = (_txtPauseCombo.Text ?? "").Trim();
            bool bad = t.Length > 0 && MapperEngine.ParseCombo(t).Mask == 0;
            _txtPauseCombo.ForeColor = bad ? Color.Firebrick : SystemColors.WindowText;
            _tips.SetToolTip(_txtPauseCombo, bad
                ? "写法看不懂：要「按键+按键@秒」，例如 Start+Back@1。\r\n只填动作名（如 TogglePause）不生效——动作名请填在对应的按键行里。"
                : "两个按键名用 + 连接，@ 后面是按住秒数，例如 Start+Back@1（菜单键 + 视图键按住 1 秒）。\r\n"
                    + "触发的是全局开关：停掉 / 恢复全部映射注入。只填在桌面配置里就对所有配置生效。留空 = 关闭。");
        }

        // 红绿灯 = 全局注入状态：绿灯正常注入，红灯全局暂停
        private void UpdatePauseUi()
        {
            bool paused = _engine.Paused;
            if (_chkGlobalPause != null && _chkGlobalPause.Checked != paused) _chkGlobalPause.Checked = paused;
            if (_pauseItem != null && _pauseItem.Checked != paused) _pauseItem.Checked = paused;
            if (_pauseLight != null) _pauseLight.ForeColor = paused ? Color.Red : Color.ForestGreen;
        }

        // 全局开关的屏上提示：盖在所有窗口之上淡入淡出，不抢焦点、不拦点击。
        // 暂停用琥珀色、恢复用绿色，颜色本身就是状态：不用读字也知道现在是哪种。
        private void ShowPauseToast(bool paused)
        {
            try
            {
                OsdOverlay.ShowToast(
                    paused ? "映射已暂停" : "映射已恢复",
                    paused ? "全部按键与鼠标停止注入 · 再按一次恢复" : "按当前命中配置继续注入",
                    paused ? Color.FromArgb(255, 176, 32) : Color.FromArgb(74, 222, 128));
                Log("osd " + (paused ? "paused" : "resumed"));
            }
            catch (Exception ex) { Log("osd failed: " + ex.Message); }
        }

        private void PollPadForVisual()
        {
            if (_visual == null || _visual.IsDisposed || !_visual.Visible) return;
            var pi = new PadInput();
            XINPUT_STATE st;
            if (XInputLib.Get(0, out st) == 0)
            {
                pi.Connected = true;
                pi.Buttons = st.Gamepad.wButtons;
                if (XInputLib.HasGuideSupport)
                {
                    XINPUT_STATE ex;
                    if (XInputLib.GetEx(0, out ex) == 0) pi.Buttons |= ex.Gamepad.wButtons & 0x0400u;
                }
                pi.LeftTrigger = st.Gamepad.bLeftTrigger;
                pi.RightTrigger = st.Gamepad.bRightTrigger;
                pi.LeftX = st.Gamepad.sThumbLX;
                pi.LeftY = st.Gamepad.sThumbLY;
                pi.RightX = st.Gamepad.sThumbRX;
                pi.RightY = st.Gamepad.sThumbRY;
            }
            _visual.SetLive(pi);
        }

        private void UpdateStatus()
        {
            // 手柄/前台/生效配置直接写进标题栏；底部不再单独留一行状态栏
            string disp = _engine.ActiveDisplayName ?? "";
            string fg = _engine.ForegroundProcess ?? "";
            string title = "MyControllerCompanion 手柄映射 — " + (string.IsNullOrEmpty(disp) ? "无" : disp)
                + " · 手柄" + (_engine.PadConnected ? "已连接" : "未连接")
                + (string.IsNullOrEmpty(fg) ? "" : " · 前台: " + fg)
                + (string.Equals(_integrity, "Medium", StringComparison.OrdinalIgnoreCase) ? "" : "  [完整性=" + _integrity + "，注入会被拦截]");
            if (Text != title) Text = title;

            if (_padStatus != null)
            {
                bool pad = _engine.PadConnected;
                _padStatus.Text = pad ? "● 手柄已连接" : "● 手柄未连接";
                _padStatus.ForeColor = pad ? Color.ForestGreen : Color.Gray;
            }

            string act = _engine.ActiveProfileName ?? "";
            if (act != _currentActive)
            {
                if (!string.IsNullOrEmpty(_currentActive)) _previousActive = _currentActive;
                _currentActive = act;
                if (!IsDisposed) UpdateRunStates();
            }
            if (act != _lastActive) { _lastActive = act; SyncVisual(); }
        }

        private void Log(string s)
        {
            var line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + Environment.NewLine;
            foreach (var dir in new[] { AppDomain.CurrentDomain.BaseDirectory, Path.GetDirectoryName(_storePath), Path.GetTempPath() })
            {
                try
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    File.AppendAllText(Path.Combine(dir, "MyControllerCompanion.log"), line, Encoding.UTF8);
                    return;
                }
                catch { }
            }
        }

        private void AppendLog(string s)
        {
            Log(s);
            if (string.IsNullOrEmpty(s) || !s.StartsWith("切换记录：", StringComparison.Ordinal)) return;
            string body = s.Substring("切换记录：".Length);
            string ts = DateTime.Now.ToString("HH:mm:ss");
            int mark = body.LastIndexOf("；sample=", StringComparison.Ordinal);
            if (mark >= 0)
            {
                string t = body.Substring(mark + "；sample=".Length);
                if (t.Length >= 8) ts = t.Substring(0, 8);
                body = body.Substring(0, mark);
            }

            var cfg = System.Text.RegularExpressions.Regex.Match(body, @"^配置 (.*?) → (.*?)；窗口「(.*?)」→「(.*?)」$");
            var win = System.Text.RegularExpressions.Regex.Match(body, @"^前台窗口「(.*?)」→「(.*?)」（配置仍为「(.*?)」）$");
            string[] record;
            if (cfg.Success)
                record = new[] { ts, "cfg", cfg.Groups[1].Value, cfg.Groups[2].Value, cfg.Groups[3].Value, cfg.Groups[4].Value };
            else if (win.Success)
                record = new[] { ts, "win", win.Groups[3].Value, "", win.Groups[1].Value, win.Groups[2].Value };
            else record = new[] { ts, "raw", body };

            lock (_switchHistoryLock)
            {
                _switchHistory.Enqueue(record);
                while (_switchHistory.Count > 10) _switchHistory.Dequeue();
            }
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                if (InvokeRequired) BeginInvoke(new Action(RefreshSwitchHistory));
                else RefreshSwitchHistory();
            }
            catch { }
        }

        // 历史记录里的名字：控制长度 + 用【】框住，方便一眼分清「源 → 目标」。
        // 截断按列宽像素算（不是按字数），所以把「窗口」列拖宽就能看到更长的窗口名。
        private static string ShortName(string s, int max)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return "—";
            return s.Length <= max ? s : s.Substring(0, Math.Max(1, max - 1)) + "…";
        }

        private string FitName(string s, int maxPx)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return "—";
            if (s.Length > 60) s = s.Substring(0, 60);
            var f = _recentSwitches.Font;
            if (TextRenderer.MeasureText(s, f).Width <= maxPx) return s;
            int lo = 1, hi = s.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (TextRenderer.MeasureText(s.Substring(0, mid) + "…", f).Width <= maxPx) lo = mid;
                else hi = mid - 1;
            }
            return s.Substring(0, lo) + "…";
        }

        private string NamePair(string a, string b, int perNamePx)
        {
            return "【" + FitName(a, perNamePx) + "】→【" + FitName(b, perNamePx) + "】";
        }

        private void ScheduleRecentRefresh()
        {
            if (_recentRefreshQueued || IsDisposed) return;
            _recentRefreshQueued = true;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    _recentRefreshQueued = false;
                    RefreshSwitchHistory();
                }));
            }
            catch { _recentRefreshQueued = false; }
        }

        // 自动排布只在「用户还没手动拖过列宽」时生效：时间/变化保持原宽度，最后一列吃剩下的。
        // 用户一旦拖过，就完全照他拖的来——包括拖到超出客户区、由列表自己出横向滚动条。
        private void FitRecentColumns()
        {
            if (_recentColsBusy || _recentColsUserResized) return;
            if (_recentSwitches.IsDisposed || !_recentSwitches.IsHandleCreated) return;
            if (_recentSwitches.Columns.Count != 3) return;
            _recentColsBusy = true;
            try
            {
                var c0 = _recentSwitches.Columns[0];
                var c1 = _recentSwitches.Columns[1];
                var c2 = _recentSwitches.Columns[2];
                int avail = _recentSwitches.ClientSize.Width - Sc(2);
                if (avail <= 0) return;
                int w0 = Math.Max(Sc(46), c0.Width);
                int w1 = Math.Max(Sc(70), c1.Width);
                int minLast = Sc(90);
                if (w0 + w1 + minLast > avail)
                {
                    w1 = Math.Max(Sc(60), avail - w0 - minLast);
                    if (w0 + w1 + minLast > avail) w0 = Math.Max(Sc(40), avail - w1 - minLast);
                }
                int w2 = Math.Max(0, avail - w0 - w1);
                // 先记账再改：设置宽度时 ListView 可能同步抛 ColumnWidthChanged，
                // 靠「已应用值」认出这次变化是自己干的，不是用户拖的
                _recentApplied[0] = w0;
                _recentApplied[1] = w1;
                _recentApplied[2] = w2;
                if (c0.Width != w0) c0.Width = w0;
                if (c1.Width != w1) c1.Width = w1;
                if (c2.Width != w2) c2.Width = w2;
                _recentColsArmed = true;
            }
            finally { _recentColsBusy = false; }
        }

        private int RecentRowHeight()
        {
            if (_recentItemHeight > 0) return _recentItemHeight;
            try
            {
                if (_recentSwitches.Items.Count > 0)
                {
                    int h = _recentSwitches.GetItemRect(0).Height;
                    if (h > 0) { _recentItemHeight = h; return h; }
                }
            }
            catch { }
            return _recentSwitches.Font.Height + Sc(6);
        }

        // 底部条高度按「标题 + 真实列头高度 + 恰好 3 行」算。列头高度只能等窗口建好才量得到。
        private void FitRecentHeight()
        {
            if (_recentHeightBusy) return;
            if (_bottomBar == null || _recentSwitches.IsDisposed || !_recentSwitches.IsHandleCreated) return;
            _recentHeightBusy = true;
            try
            {
                int headerH = 0;
                IntPtr hdr = SendMessage(_recentSwitches.Handle, 0x101F /*LVM_GETHEADER*/, IntPtr.Zero, IntPtr.Zero);
                if (hdr != IntPtr.Zero && Native.GetWindowRect(hdr, out var rc)) headerH = rc.Bottom - rc.Top;
                int rowH = RecentRowHeight();
                // 列表有 2px 边框，不加进去会少露小半行
                int frameH = Math.Max(0, _recentSwitches.Height - _recentSwitches.ClientSize.Height);
                int h = Sc(24) + (headerH > 0 ? headerH : rowH) + rowH * 3 + frameH;
                if (_bottomBar.Height != h) _bottomBar.Height = h;
            }
            catch { }
            finally { _recentHeightBusy = false; }
        }

        private void RefreshSwitchHistory()
        {
            if (_recentSwitches.IsDisposed) return;
            string[][] rows;
            lock (_switchHistoryLock) rows = _switchHistory.ToArray();
            _recentSwitches.BeginUpdate();
            _recentSwitches.Items.Clear();
            foreach (var r in rows) _recentSwitches.Items.Add(new ListViewItem(FormatRecentRecord(r)));
            _recentSwitches.EndUpdate();
            // 行数变化会带出/收起竖向滚动条，客户区宽度跟着变，列宽要重算
            FitRecentColumns();
            FitRecentHeight();
            if (_recentSwitches.Items.Count > 0)
                _recentSwitches.EnsureVisible(_recentSwitches.Items.Count - 1);
        }
    }
}
