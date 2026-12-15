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
        internal string RecentLayoutForTest => RecentLayoutText();

        private string RecentLayoutText()
        {
            int hdr = 0;
            IntPtr h = SendMessage(_recentSwitches.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero);
            if (h != IntPtr.Zero && Native.GetWindowRect(h, out var rc)) hdr = rc.Bottom - rc.Top;
            int bar = _bottomBar == null ? -1 : _bottomBar.Height;
            int rowH = RecentRowHeight();
            int rows = rowH > 0 ? Math.Max(0, (_recentSwitches.ClientSize.Height - hdr) / rowH) : 0;
            return "bar=" + bar + " list=" + _recentSwitches.Height + "w=" + _recentSwitches.Width
                + " header=" + hdr + " rowH=" + rowH + " rows=" + rows
                + " cols=" + _recentSwitches.Columns[0].Width + "/" + _recentSwitches.Columns[1].Width
                + "/" + _recentSwitches.Columns[2].Width;
        }

        private void RefreshList()
        {
            int keep = SelectedIndex;
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var p in _profiles)
            {
                var item = new ListViewItem(new[] { p.Name, ModeLabel(p.MatchMode), ModeStatus(p) });
                if (!p.Enabled) item.ForeColor = System.Drawing.Color.Gray;
                _list.Items.Add(item);
            }
            _list.EndUpdate();
            SelectedIndex = keep >= 0 ? Math.Min(keep, _profiles.Count - 1) : (_profiles.Count > 0 ? 0 : -1);
            // 已有全屏兜底配置时不再需要「加全屏默认」，直接隐藏按钮
            if (_btnAddFullscreen != null)
                _btnAddFullscreen.Visible = !_profiles.Exists(x => IsProfileMode(x, "Fullscreen"));
            UpdateDeleteEnabled();
            SyncVisual();
        }

        // 桌面是兜底配置，选中它时删除按钮直接禁用（不只是点击后弹窗）
        private void UpdateDeleteEnabled()
        {
            int i = SelectedIndex;
            if (_btnDelete == null) return;
            _btnDelete.Enabled = i >= 0 && i < _profiles.Count
                && !string.Equals(_profiles[i].MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsProfileMode(Profile p, string mode)
            => string.Equals(p.MatchMode, mode, StringComparison.OrdinalIgnoreCase);

        // 桌面、全屏是全局兜底配置，固定排在最前；其余配置保持原有顺序
        private void NormalizeProfileOrder()
        {
            if (_profiles.Count < 2) return;
            var ordered = new List<Profile>(_profiles.Count);
            foreach (var p in _profiles) if (IsProfileMode(p, "Desktop")) ordered.Add(p);
            foreach (var p in _profiles) if (IsProfileMode(p, "Fullscreen")) ordered.Add(p);
            foreach (var p in _profiles) if (!IsProfileMode(p, "Desktop") && !IsProfileMode(p, "Fullscreen")) ordered.Add(p);
            bool same = true;
            for (int i = 0; i < ordered.Count; i++)
                if (!ReferenceEquals(ordered[i], _profiles[i])) { same = false; break; }
            if (same) return;
            _profiles.Clear();
            _profiles.AddRange(ordered);
        }

        // 重排后仍回到同一条配置，而不是按旧索引选到别的行
        private void RefreshListKeeping(Profile keep)
        {
            RefreshList();
            int idx = _profiles.IndexOf(keep);
            if (idx >= 0) SelectedIndex = idx;
        }

        private static string ModeLabel(string mode)
        {
            if (string.Equals(mode, "Desktop", StringComparison.OrdinalIgnoreCase)) return "桌面";
            if (string.Equals(mode, "Fullscreen", StringComparison.OrdinalIgnoreCase)) return "全屏";
            if (string.Equals(mode, "Window", StringComparison.OrdinalIgnoreCase)) return "窗口";
            return "进程";
        }

        private static string ModeStatus(Profile p)
        {
            if (string.Equals(p.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase)) return "—";
            if (string.Equals(p.MatchMode, "Fullscreen", StringComparison.OrdinalIgnoreCase)) return "—";
            return "…";
        }

        // 每秒刷新一次「是否正在运行」
        private void UpdateRunStates()
        {
            if (_list.Items.Count != _profiles.Count) return;
            var names = WindowTools.GetWindowedProcessNames();
            if (names.Count == 0) return;
            // 进程枚举受限时不要谎报「未运行」
            bool enumerable = names.Count > 3;

            for (int i = 0; i < _profiles.Count; i++)
            {
                var p = _profiles[i];
                bool current = !string.IsNullOrEmpty(_currentActive) && string.Equals(p.Name, _currentActive, StringComparison.Ordinal);
                bool previous = !current && !string.IsNullOrEmpty(_previousActive) && string.Equals(p.Name, _previousActive, StringComparison.Ordinal);
                string text;
                bool run = false;
                if (!p.Enabled)
                {
                    text = "已禁用";
                }
                else if (string.Equals(p.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(p.MatchMode, "Fullscreen", StringComparison.OrdinalIgnoreCase))
                {
                    text = "—";
                }
                else
                {
                    if (string.Equals(p.MatchMode, "Window", StringComparison.OrdinalIgnoreCase))
                    {
                        // 窗口模式：看有没有标题对上的窗口（进程名填了也要对上）
                        foreach (var w in WindowTools.GetWindows())
                        {
                            if (!ProcMatch.NameMatches(w.Title, p.WindowTitle)) continue;
                            if (!string.IsNullOrWhiteSpace(p.ProcessName) && !ProcMatch.NameMatches(w.Process, p.ProcessName)) continue;
                            run = true; break;
                        }
                    }
                    else
                    {
                        foreach (var n in names)
                        {
                            if (ProcMatch.NameMatches(n, p.ProcessName)) { run = true; break; }
                        }
                    }
                    text = !enumerable && !string.Equals(p.MatchMode, "Window", StringComparison.OrdinalIgnoreCase)
                        ? "?" : (run ? "● 运行中" : "○ 未运行");
                }

                // 顺手把路径记下来：进程正跑着、配置里还没有 exe 路径时抓一次写回去，
                // 这样下次它没启动时「启动应用」按钮才点得动
                if (run && string.IsNullOrEmpty(p.ExePath))
                {
                    string exe = FindExeForProfile(p);
                    if (exe.Length > 0) { p.ExePath = exe; Save(); if (i == SelectedIndex) UpdateLaunchButton(); }
                }

                var item = _list.Items[i];
                string shownName = (current ? "▶ " : previous ? "▷ " : "") + p.Name;
                if (item.SubItems[0].Text != shownName) item.SubItems[0].Text = shownName;
                if (item.SubItems.Count > 2 && item.SubItems[2].Text != text) item.SubItems[2].Text = text;
                item.ForeColor = p.Enabled ? System.Drawing.Color.Black : System.Drawing.Color.Gray;
            }
            UpdateLaunchButton();
        }

        // 按配置的匹配规则在当前可见窗口里找它对应的 exe 路径（进程权限不足时返回空）
        private static string FindExeForProfile(Profile p)
        {
            bool windowMode = string.Equals(p.MatchMode, "Window", StringComparison.OrdinalIgnoreCase);
            foreach (var w in WindowTools.GetWindows())
            {
                if (windowMode && !ProcMatch.NameMatches(w.Title, p.WindowTitle)) continue;
                if (windowMode && !string.IsNullOrWhiteSpace(p.ProcessName) && !ProcMatch.NameMatches(w.Process, p.ProcessName)) continue;
                if (!windowMode && !ProcMatch.NameMatches(w.Process, p.ProcessName)) continue;
                if (!string.IsNullOrEmpty(w.ExePath)) return w.ExePath;
            }
            return "";
        }

        // 进程是否在跑；枚举受限（拿不到几个可见进程）时也算「不知道」，别把按钮点亮
        private static bool IsProfileRunning(Profile p)
        {
            var names = WindowTools.GetWindowedProcessNames();
            if (names.Count <= 3) return false;
            if (string.Equals(p.MatchMode, "Window", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var w in WindowTools.GetWindows())
                {
                    if (!ProcMatch.NameMatches(w.Title, p.WindowTitle)) continue;
                    if (!string.IsNullOrWhiteSpace(p.ProcessName) && !ProcMatch.NameMatches(w.Process, p.ProcessName)) continue;
                    return true;
                }
                return false;
            }
            foreach (var n in names)
                if (ProcMatch.NameMatches(n, p.ProcessName)) return true;
            return false;
        }

        // 「启动应用」只在 进程/窗口 配置、记着 exe 路径、且进程没在运行时出现
        private void UpdateLaunchButton()
        {
            if (_btnLaunch == null) return;
            Profile p = SelectedIndex >= 0 && SelectedIndex < _profiles.Count ? _profiles[SelectedIndex] : null;
            bool procMode = p != null && (IsProfileMode(p, "Process") || IsProfileMode(p, "Window"));
            string path = p == null ? "" : (p.ExePath ?? "").Trim();
            bool hasPath = procMode && path.Length > 0;
            bool exists = hasPath && File.Exists(path);
            bool running = hasPath && IsProfileRunning(p);
            if (_txtExePath != null)
            {
                _txtExePath.Text = hasPath ? path : (procMode ? "（进程跑起来后自动记下）" : "");
                _tips.SetToolTip(_txtExePath, hasPath ? path : "进程启动一次，或点「选窗口…」选一次，就会把路径记在这");
            }
            _btnLaunch.Visible = hasPath && !running;
            _btnLaunch.Enabled = hasPath && exists && !running;
            _btnLaunch.Text = exists || !hasPath ? "启动应用" : "路径失效";
            if (hasPath)
                _tips.SetToolTip(_btnLaunch, exists ? "启动 " + path : "exe 不在这个位置了：" + path + "（重新「选窗口…」可以更新）");
        }

        private int OnLaunchApp()
        {
            int i = SelectedIndex;
            if (i < 0) return 0;
            var p = _profiles[i];
            string path = (p.ExePath ?? "").Trim();
            if (path.Length == 0) { UpdateLaunchButton(); return 0; }
            if (!File.Exists(path))
            {
                MessageBox.Show(this, "找不到这个 exe：\n" + path, "MyControllerCompanion");
                UpdateLaunchButton();
                return 0;
            }
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    WorkingDirectory = Path.GetDirectoryName(path) ?? "",
                    UseShellExecute = true
                };
                var proc = System.Diagnostics.Process.Start(psi);
                Log("launch " + path + " pid=" + (proc == null ? 0 : proc.Id));
                UpdateLaunchButton();
                return proc == null ? 0 : proc.Id;
            }
            catch (Exception ex)
            {
                Log("launch failed: " + ex.Message);
                MessageBox.Show(this, "启动失败：" + ex.Message, "MyControllerCompanion");
            }
            UpdateLaunchButton();
            return 0;
        }

        private void OnActivateTarget()
        {
            int i = SelectedIndex;
            if (i < 0) return;
            var p = _profiles[i];
            if (!string.Equals(p.MatchMode ?? "Process", "Process", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "这条是「" + ModeLabel(p.MatchMode) + "」配置，没有固定目标窗口。", "MyControllerCompanion");
                return;
            }
            string msg;
            bool ok = WindowTools.Activate(p.ProcessName, out msg);
            Log("activate " + p.ProcessName + " -> " + ok + " (" + msg + ")");
            if (!ok) MessageBox.Show(this, msg, "MyControllerCompanion");
        }

        private void LoadSelected()
        {
            int i = SelectedIndex;
            if (i < 0) return;
            var p = _profiles[i];
            if (p.NoInject && !string.IsNullOrEmpty(p.MappingSource))
            {
                _loading = true;
                p.MappingSource = "";
                _loading = false;
            }
            Mapping map = ProfileMapping.EffectiveMap(p, _profiles);
            _loading = true;
            _txtName.Text = p.Name;
            _cmbMatchMode.SelectedIndex = IndexFromMode(p.MatchMode);
            _txtProcess.Text = p.ProcessName;
            _txtWindowTitle.Text = p.WindowTitle ?? "";
            UpdateMatchModeUi(p.MatchMode ?? "Process");
            _chkEnabled.Checked = p.Enabled;
            _chkNoInject.Checked = p.NoInject;
            RefreshMappingSources();
            _cmbMappingSource.SelectedItem = string.IsNullOrEmpty(p.MappingSource) ? "（独立方案）" : p.MappingSource;
            foreach (var bn in Mapping.ButtonNames) _btnBoxes[bn].Text = map.GetButton(bn);
            _txtPauseCombo.Text = map.PauseCombo ?? "";
            UpdatePauseComboHint();
            _slDeadzone.Value = map.Deadzone;
            _cmbLeftStick.SelectedIndex = RoleIndex(StickRoles.Of(map, true));
            _cmbRightStick.SelectedIndex = RoleIndex(StickRoles.Of(map, false));
            int dpadIdx;
            if (map.DpadMove) dpadIdx = string.Equals(map.MoveKeys, "arrows", StringComparison.OrdinalIgnoreCase) ? 2
                : string.Equals(map.MoveKeys, "both", StringComparison.OrdinalIgnoreCase) ? 3 : 1;
            else dpadIdx = AnyDpadButtonSet(map) ? 4 : 0;
            _cmbDpad.SelectedIndex = dpadIdx;
            _cmbMouseMode.SelectedIndex = map.RelativeMouse ? 0 : 1;
            _slMouseSpeed.Value = map.MouseSpeed;
            _slWheelSpeed.Value = map.WheelSpeed;
            _loading = false;
            UpdateMappingControlsEnabled();
            UpdateDeleteEnabled();
            UpdateLaunchButton();
            Log("select: " + p.Name + " (source=" + (p.MappingSource ?? "independent") + " A=" + map.A + " move=" + map.MoveKeys + ")");
            SyncVisual();
        }

        // 把当前选中配置推给右侧映射图（改任何字段都会走 Save()，所以这里能实时刷新）
        private void SyncVisual()
        {
            int i = SelectedIndex;
            if (i < 0 || i >= _profiles.Count)
            {
                _visual.SetProfile(null, null, false);
                _visual.SetDim(false);
                return;
            }
            var p = _profiles[i];
            bool active = !string.IsNullOrEmpty(_engine.ActiveProfileName)
                && string.Equals(_engine.ActiveProfileName, p.Name, StringComparison.OrdinalIgnoreCase);
            _visual.SetProfile(p.Name, ProfileMapping.EffectiveMap(p, _profiles), active);
            _visual.SetDim(p.NoInject);
        }

        // ---------- 增删与拖放 ----------
        private void OnAdd()
        {
            using (var dlg = new OpenFileDialog { Filter = "可执行文件|*.exe", Title = "选择游戏 exe" })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) AddProfile(dlg.FileName);
            }
        }

        // 「添加窗口…」：不用先找到 exe 文件，直接拿桌面上正在跑的窗口建一条配置。
        // 不勾「按窗口名」= 按进程匹配（和拖 exe 进来等价，但不用找文件）；
        // 勾了 = 按窗口匹配（进程名 + 窗口名两层，和手工切「指定窗口」再填窗口名是一个结果）。
        private void OnAddFromWindow()
        {
            using (var dlg = new WindowPickerDialog(true))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var w = dlg.Selected;
                if (string.IsNullOrEmpty(w.Process))
                {
                    MessageBox.Show(this, "这个窗口拿不到进程名（多半是权限不够，比如管理员权限的程序）。换个窗口，或者用「添加程序…」选 exe。", "MyControllerCompanion");
                    return;
                }
                AddProfileFromWindow(w, dlg.FillTitle);
            }
        }

        internal Profile AddProfileFromWindow(WindowTools.WindowEntry w, bool withTitle)
        {
            string mode = withTitle ? "Window" : "Process";
            string proc = (w.Process ?? "").Trim();
            string title = withTitle ? (w.Title ?? "").Trim() : "";

            // 一模一样的（同模式 + 同进程 + 同窗口名）已经存在就别加第二条，
            // 否则列表里会出现两条谁也分不清的配置，命中哪条取决于顺序
            var dup = _profiles.Find(x =>
                string.Equals(x.MatchMode ?? "Process", mode, StringComparison.OrdinalIgnoreCase)
                && string.Equals((x.ProcessName ?? "").Trim(), proc, StringComparison.OrdinalIgnoreCase)
                && string.Equals((x.WindowTitle ?? "").Trim(), title, StringComparison.OrdinalIgnoreCase));
            if (dup != null)
            {
                RefreshListKeeping(dup);
                Log("add-window: " + proc + " 已经有配置「" + dup.Name + "」（" + ModeLabel(dup.MatchMode) + "），选中它而不是新增");
                return dup;
            }

            var desktop = _profiles.Find(x => IsProfileMode(x, "Desktop"));
            var p = new Profile
            {
                Name = UniqueProfileName(proc),
                MatchMode = mode,
                ProcessName = proc,
                WindowTitle = title,
                ExePath = w.ExePath ?? "",
                Map = new Mapping(),
                MappingSource = desktop != null ? desktop.Name : ""
            };
            _profiles.Add(p);
            NormalizeProfileOrder();
            Save();
            RefreshListKeeping(p);
            Log("added from window: " + p.Name + " mode=" + mode + " proc='" + proc + "' title='" + title + "' exe='" + p.ExePath + "'");
            return p;
        }

        // 显示名是「映射方案」里引用的唯一键，重名会让两个配置互相认错来源，这里自动加序号
        private string UniqueProfileName(string baseName)
        {
            string name = string.IsNullOrWhiteSpace(baseName) ? "新配置" : baseName.Trim();
            if (!_profiles.Exists(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))) return name;
            for (int n = 2; n < 1000; n++)
            {
                string cand = name + " #" + n;
                if (!_profiles.Exists(x => string.Equals(x.Name, cand, StringComparison.OrdinalIgnoreCase))) return cand;
            }
            return name + " #" + Guid.NewGuid().ToString("N").Substring(0, 4);
        }

        private void OnDelete()
        {
            int i = SelectedIndex;
            if (i < 0) return;
            Profile removed = _profiles[i];
            bool removedIndependent = string.IsNullOrEmpty(removed.MappingSource);
            if (string.Equals(removed.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "桌面配置不能删除；如需停用，请取消勾选“启用”。", "MyControllerCompanion");
                return;
            }
            var desktopProfile = _profiles.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
            if (desktopProfile == null)
            {
                MessageBox.Show(this, "配置数据中没有桌面配置，无法安全回退映射来源。请先恢复桌面配置。", "MyControllerCompanion");
                return;
            }
            _profiles.RemoveAt(i);
            NormalizeProfileOrder();
            string fallback = desktopProfile.Name;
            if (removedIndependent)
                foreach (var follower in _profiles)
                    if (string.Equals(follower.MappingSource, removed.Name, StringComparison.OrdinalIgnoreCase))
                        follower.MappingSource = fallback;
            Save();
            RefreshList();
            SelectedIndex = Math.Min(i, _profiles.Count - 1);
        }

        private void OnDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            foreach (var f in files)
            {
                if (f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) AddProfile(f);
            }
        }

        private static string ModeFromIndex(int i) => i == 2 ? "Desktop" : (i == 3 ? "Fullscreen" : (i == 1 ? "Window" : "Process"));

        private static int IndexFromMode(string mode)
        {
            if (string.Equals(mode, "Desktop", StringComparison.OrdinalIgnoreCase)) return 2;
            if (string.Equals(mode, "Fullscreen", StringComparison.OrdinalIgnoreCase)) return 3;
            if (string.Equals(mode, "Window", StringComparison.OrdinalIgnoreCase)) return 1;
            return 0;
        }

        // 进程名 / 窗口名两栏只在「按进程」「按窗口」模式下可编辑
        private void UpdateMatchModeUi(string mode)
        {
            bool match = string.Equals(mode ?? "", "Process", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mode ?? "", "Window", StringComparison.OrdinalIgnoreCase);
            _txtProcess.Enabled = match;
            _txtWindowTitle.Enabled = match;
            if (_btnPickWindow != null) _btnPickWindow.Enabled = match;
            UpdateLaunchButton();
        }

        private void OnAddFullscreen()
        {
            if (_profiles.Exists(x => string.Equals(x.MatchMode, "Fullscreen", StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, "已经有全屏默认配置了，选中它编辑即可。", "MyControllerCompanion");
                return;
            }
            var map = DefaultFullscreenMap();
            var p = new Profile { Name = "全屏默认应用", MatchMode = "Fullscreen", ProcessName = "", ExePath = "", NoInject = true, Map = map };
            _profiles.Add(p);
            NormalizeProfileOrder();
            Save(); RefreshList(); SelectedIndex = _profiles.IndexOf(p);
            Log("added fullscreen default profile");
        }

        // 从别的配置把映射方案拷到当前选中的配置（新游戏先拷一份最接近的，再改几个键）
        private void OnCopyMapping()
        {
            int i = SelectedIndex;
            if (i < 0)
            {
                MessageBox.Show(this, "先在左边选中要接收键位的那条配置。", "MyControllerCompanion");
                return;
            }
            var target = _profiles[i];
            var candidates = new List<Profile>();
            for (int k = 0; k < _profiles.Count; k++)
            {
                if (k != i) candidates.Add(_profiles[k]);
            }
            if (candidates.Count == 0)
            {
                MessageBox.Show(this, "只有这一条配置，没有可以拷贝的来源。", "MyControllerCompanion");
                return;
            }

            using (var dlg = new CopyMappingDialog(target.Name, candidates))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedProfile == null) return;
                var src = dlg.SelectedProfile;

                if (dlg.FullCopy)
                {
                    target.MappingSource = "";
                    target.Map = ProfileMapping.EffectiveMap(src, _profiles).Clone();
                }
                else
                {
                    target.MappingSource = "";
                    Mapping sourceMap = ProfileMapping.EffectiveMap(src, _profiles);
                    foreach (var bn in Mapping.ButtonNames) target.Map.SetButton(bn, sourceMap.GetButton(bn));
                }
                Save();
                LoadSelected();
                Log("copy mapping: " + src.Name + " -> " + target.Name + (dlg.FullCopy ? " (full)" : " (buttons only)"));
                MessageBox.Show(this, "已拷贝映射方案：" + src.Name + " → " + target.Name, "MyControllerCompanion");
            }
        }

        private void AddProfile(string exePath)
        {
            var name = Path.GetFileNameWithoutExtension(exePath);
            var desktop = _profiles.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
            var p = new Profile
            {
                Name = name,
                MatchMode = "Process",
                ProcessName = name + "*",
                ExePath = exePath,
                Map = new Mapping(),
                MappingSource = desktop != null ? desktop.Name : ""
            };
            _profiles.Add(p);
            NormalizeProfileOrder();
            Save();
            RefreshList();
            SelectedIndex = _profiles.IndexOf(p);
            Log("added profile: " + name + "  (" + exePath + ")");
        }

        // 「选窗口…」：拿当前桌面上某个窗口的进程名/路径填进这条配置
        private void OnPickWindow()
        {
            int i = SelectedIndex;
            if (i < 0) return;
            var p = _profiles[i];
            bool winMode = string.Equals(p.MatchMode ?? "", "Window", StringComparison.OrdinalIgnoreCase);
            if (!winMode && !string.Equals(p.MatchMode ?? "Process", "Process", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "只有「进程」「窗口」两种配置需要目标；桌面 / 全屏配置不看进程。", "MyControllerCompanion");
                return;
            }
            using (var dlg = new WindowPickerDialog())
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var w = dlg.Selected;
                if (string.IsNullOrEmpty(w.Process)) return;
                p.ProcessName = w.Process;
                if (winMode || dlg.FillTitle) p.WindowTitle = w.Title;
                if (string.IsNullOrEmpty(p.ExePath) && !string.IsNullOrEmpty(w.ExePath)) p.ExePath = w.ExePath;
                // 路径已经失效时，重新选一次窗口就以选的这个为准（按钮提示里也是这么写的）
                else if (!string.IsNullOrEmpty(w.ExePath) && !File.Exists(p.ExePath)) p.ExePath = w.ExePath;
                if (string.IsNullOrWhiteSpace(p.Name)) p.Name = w.Process;
                Save();
                LoadSelected();
                RefreshList();
                Log("pick window: " + w.Process + "  (" + w.Title + ")");
            }
        }

        private void Save()
        {
            try { ProfilesStore.Save(_storePath, _profiles); }
            catch (Exception e) { Log("save failed: " + e.Message); }
            _engine.RefreshWatchConditions();
            SyncVisual();
        }

        // 1.11.0 的映射图拖拽把「绘图短名」当成动作名写进了配置（⌫ 写成 `Bksp` 之类），
        // 而引擎不认识这些词，命中后什么都不发。这些名字只可能来自那个拖拽（手填也会被当成无效），
        // 所以载入时直接换成正规写法；换成之后的行为和「用户重新拖一次」完全一致，不会改变任何原本能用的配置。
        // 注意 `Left` 不修：它在引擎里一直是左 Shift，既有配置可能是有意这么写的。
        private static readonly Dictionary<string, string> LegacyKeyNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Bksp", "Backspace" },
                { "Alt2", "Alt" },
                { "Ctrl2", "Ctrl" },
                { "Right", "ArrowRight" },   // 「Right」引擎里没有这个名字
            };

        private static string FixLegacyKeyName(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return spec;
            string s = spec;
            foreach (var kv in LegacyKeyNames)
                s = System.Text.RegularExpressions.Regex.Replace(
                    s,
                    "(?<![A-Za-z0-9])" + System.Text.RegularExpressions.Regex.Escape(kv.Key) + "(?![A-Za-z0-9])",
                    kv.Value,
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return s;
        }

        private void RepairLegacyKeyNames(List<Profile> profiles)
        {
            int fixedCount = 0;
            foreach (var p in profiles)
            {
                if (p == null || p.Map == null) continue;
                foreach (var bn in Mapping.ButtonNames)
                {
                    string old = p.Map.GetButton(bn) ?? "";
                    string now = FixLegacyKeyName(old);
                    if (string.Equals(now, old, StringComparison.Ordinal)) continue;
                    p.Map.SetButton(bn, now);
                    Log("repair legacy key name: " + p.Name + " " + bn + " '" + old + "' -> '" + now + "'");
                    fixedCount++;
                }
            }
            if (fixedCount == 0) return;
            try { ProfilesStore.Save(_storePath, profiles); }
            catch (Exception ex) { Log("repair legacy key name save failed: " + ex.Message); }
        }
    }
}
