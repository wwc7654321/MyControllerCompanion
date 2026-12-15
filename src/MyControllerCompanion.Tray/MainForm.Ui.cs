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
        // ---------- 界面 ----------
        private void BuildUi()
        {
            var split = _split;
            split.Dock = DockStyle.Fill;
            split.FixedPanel = FixedPanel.Panel1;
            Controls.Add(split);

            // 左侧列表
            var left = new Panel { Dock = DockStyle.Fill };
            var tip = new Label { Text = "拖 .exe 进来即添加；也可以用「添加窗口…」按运行中的程序建配置", Dock = DockStyle.Top, Height = Sc(26), TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Sc(6), 0, 0, 0) };
            var btnBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Sc(96), FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(Sc(6)), WrapContents = true };
            var addBtn = new Button { Text = "添加程序…", AutoSize = true };
            addBtn.Click += (s, e) => OnAdd();
            // 不用先找到 exe 文件：直接拿桌面上正在跑的那个窗口建配置（按进程 或 按窗口名）
            var addWindowBtn = new Button { Text = "添加窗口…", AutoSize = true };
            _tips.SetToolTip(addWindowBtn, "从当前正在运行的窗口新建配置：不勾「按窗口名」= 按进程匹配（同进程的所有窗口都命中）；勾了 = 进程名 + 窗口名都要对上");
            addWindowBtn.Click += (s, e) => OnAddFromWindow();
            _btnDelete = new Button { Text = "删除", AutoSize = true };
            _btnDelete.Click += (s, e) => OnDelete();
            _btnAddFullscreen = new Button { Text = "加全屏默认", AutoSize = true };
            _btnAddFullscreen.Click += (s, e) => OnAddFullscreen();
            btnBar.Controls.Add(addBtn);
            btnBar.Controls.Add(addWindowBtn);
            btnBar.Controls.Add(_btnDelete);
            btnBar.Controls.Add(_btnAddFullscreen);

            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.GridLines = false;
            _list.HideSelection = false;
            _list.MultiSelect = false;
            _colName = _list.Columns.Add("配置", Sc(150));
            _colMode = _list.Columns.Add("匹配", Sc(50));
            _colState = _list.Columns.Add("状态", Sc(96));
            _list.ItemSelectionChanged += (s, e) => { if (e.IsSelected) LoadSelected(); };

            // 先加列表（Fill 最后填充），再加 top/bottom，否则表头会被盖住
            left.Controls.Add(_list);
            left.Controls.Add(tip);
            left.Controls.Add(btnBar);
            split.Panel1.Controls.Add(left);

            // 右侧编辑区
            var right = new Panel { Dock = DockStyle.Fill };
            var topBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = Sc(40),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(Sc(8), Sc(4), Sc(4), Sc(2))
            };
            _cmbLayout.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbLayout.Width = Sc(130);
            _cmbLayout.Items.AddRange(new object[] { "并列显示", "单视图" });
            _cmbLayout.SelectedIndex = 0;
            topBar.Controls.Add(new Label { Text = "视图", AutoSize = true, Margin = new Padding(Sc(4), Sc(6), Sc(4), 0) });
            topBar.Controls.Add(_cmbLayout);
            _chkAutostart = new CheckBox { Text = "开机自启动", AutoSize = true, Margin = new Padding(Sc(14), Sc(8), 0, 0) };
            _tips.SetToolTip(_chkAutostart, "写入当前用户 HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run，不需要管理员权限");
            _chkAutostart.CheckedChanged += (s, e) =>
            {
                if (_autostartSyncing) return;
                ApplyAutostart(_chkAutostart.Checked, true);
            };
            topBar.Controls.Add(_chkAutostart);
            // 全局暂停 + 红绿灯（所有配置一起停，勾后面那个点是当前状态）
            _chkGlobalPause = new CheckBox { Text = "全局暂停注入", AutoSize = true, Margin = new Padding(Sc(18), Sc(8), 0, 0) };
            _pauseLight = new Label { Text = "●", AutoSize = true, Margin = new Padding(Sc(4), Sc(5), 0, 0) };
            _pauseLight.Font = new Font(Font.FontFamily, Math.Max(10f, Font.Size + 2f), FontStyle.Regular, GraphicsUnit.Point);
            _tips.SetToolTip(_chkGlobalPause, "所有配置一起停止注入（键盘 / 鼠标都不再输出）");
            _chkGlobalPause.CheckedChanged += (s, e) =>
            {
                _engine.SetPaused(_chkGlobalPause.Checked, "顶栏勾选");
                if (_pauseItem != null) _pauseItem.Checked = _chkGlobalPause.Checked;
                UpdatePauseUi();
            };
            topBar.Controls.Add(_chkGlobalPause);
            topBar.Controls.Add(_pauseLight);

            // 右边两个出口：只收起（继续在托盘跑）和彻底退出。
            // 用一段弹性空白把按钮顶到最右，窗口变宽时跟着重算宽度。
            var topSpacer = new Panel { Margin = Padding.Empty, Width = 0 };
            topBar.Controls.Add(topSpacer);
            _btnHideToTray = new Button
            {
                Text = "关闭到后台",
                AutoSize = true,
                Margin = new Padding(Sc(4), Sc(2), 0, 0)
            };
            _tips.SetToolTip(_btnHideToTray, "关掉这个窗口，程序继续在托盘里跑，注入不断（等同点标题栏的 ×）");
            _btnHideToTray.Click += (s, e) => HideToTray();
            topBar.Controls.Add(_btnHideToTray);
            _btnExitApp = new Button
            {
                Text = "退出",
                AutoSize = true,
                Margin = new Padding(Sc(6), Sc(2), 0, 0)
            };
            _tips.SetToolTip(_btnExitApp, "完全退出：停止注入、移除托盘图标。下次要双击 exe 重新打开");
            _btnExitApp.Click += (s, e) => { _reallyExit = true; Close(); };
            topBar.Controls.Add(_btnExitApp);
            topBar.SizeChanged += (s, e) =>
            {
                int used = topBar.Padding.Horizontal;
                foreach (Control c in topBar.Controls)
                {
                    if (c == topSpacer) continue;
                    used += c.Width + c.Margin.Horizontal;
                }
                topSpacer.Width = Math.Max(0, topBar.ClientSize.Width - used - Sc(6));
            };

            var table = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true, Padding = new Padding(Sc(8)) };
            _configTable = table;
            // 标签列按最长标签定宽，避免写死 132 时短标签右边留出一大块空白
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            int row = 0;
            _txtName.Width = Sc(300); _txtProcess.Width = Sc(300);
            AddRow(table, ref row, "显示名", _txtName);
            _cmbMatchMode.Items.AddRange(new object[] { "指定进程（游戏）", "指定窗口", "桌面", "任意全屏应用（兜底）" });
            _cmbMatchMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbMatchMode.Width = Sc(200);
            _tips.SetToolTip(_cmbMatchMode, "「指定窗口」= 进程名和窗口名都要对上才生效（同一个程序开了多个窗口、或启动器和游戏同进程时用）");
            AddRow(table, ref row, "匹配方式", _cmbMatchMode);
            // 进程名：右边加「选窗口…」，直接从当前窗口里挑，省得去任务管理器找进程名
            var procRow = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Height = Sc(26) };
            _btnPickWindow = new Button { Text = "选窗口…", Dock = DockStyle.Right, Width = Sc(84) };
            _btnPickWindow.Click += (s, e) => OnPickWindow();
            _txtProcess.Dock = DockStyle.Fill;
            procRow.Controls.Add(_txtProcess);
            procRow.Controls.Add(_btnPickWindow);
            AddRow(table, ref row, "进程名(通配 *)", procRow);
            // 程序路径：进程跑起来时自动记下，右边「启动应用」在它没在跑时出现
            var pathRow = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Height = Sc(26) };
            _txtExePath = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, TabStop = false };
            _btnLaunch = new Button { Text = "启动应用", Dock = DockStyle.Right, Width = Sc(84), Visible = false };
            _btnLaunch.Click += (s, e) => OnLaunchApp();
            pathRow.Controls.Add(_txtExePath);
            pathRow.Controls.Add(_btnLaunch);
            AddRow(table, ref row, "程序路径", pathRow);
            // 可选：再用窗口名限定一层（同一个进程开多个窗口时用得上，留空就只看进程）
            _txtWindowTitle.Dock = DockStyle.Fill;
            var titleRow = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Height = Sc(26) };
            titleRow.Controls.Add(_txtWindowTitle);
            _tips.SetToolTip(_txtWindowTitle, "留空 = 只按进程匹配；填了就要窗口名也对上才生效。支持末尾 * 和多选（用 , ; | 分隔）");
            AddRow(table, ref row, "窗口名(可留空，通配 *)", titleRow);
            _chkEnabled.Text = "启用"; _chkEnabled.Checked = true;
            AddRow(table, ref row, "启用", _chkEnabled);
            _chkNoInject.Text = "游戏自带手柄，不注入";
            AddRow(table, ref row, "不注入", _chkNoInject);

            var schemeHeader = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                // 窗口变窄时让「拷贝键位…」换行而不是被面板边缘裁掉
                WrapContents = true,
                Margin = new Padding(0)
            };
            schemeHeader.Controls.Add(new Label { Text = "映射方案", AutoSize = true, Margin = new Padding(0, Sc(6), Sc(10), 0) });
            _cmbMappingSource.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbMappingSource.Width = Sc(230);
            _lblMappingSource.Text = "实时跟随";
            _lblMappingSource.AutoSize = true;
            _lblMappingSource.Margin = new Padding(0, Sc(6), Sc(4), 0);
            schemeHeader.Controls.Add(_lblMappingSource);
            schemeHeader.Controls.Add(_cmbMappingSource);
            var copyBtn = new Button { Text = "拷贝键位…", AutoSize = true, Margin = new Padding(Sc(8), 0, 0, 0) };
            copyBtn.Click += (s, e) => OnCopyMapping();
            schemeHeader.Controls.Add(copyBtn);
            AddRow(table, ref row, "方案来源", schemeHeader);
            _chkCaptureMode.Text = "捕获一个";
            _chkCaptureMode.AutoSize = true;
            var keyHeader = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                WrapContents = true,
                Margin = new Padding(0)
            };
            keyHeader.Controls.Add(_chkCaptureMode);
            var helpBtn = new Button { Text = "键位说明 ?", AutoSize = true, Margin = new Padding(Sc(10), 0, 0, 0) };
            helpBtn.Click += (s, e) => ShowKeyHelp();
            keyHeader.Controls.Add(helpBtn);
            AddRow(table, ref row, "键位录入", keyHeader);
            var suggestions = new List<string>();
            for (char c = 'A'; c <= 'Z'; c++) suggestions.Add(c.ToString());
            for (char c = '0'; c <= '9'; c++) suggestions.Add(c.ToString());
            suggestions.AddRange(new[]
            {
                "Esc", "Shift", "LShift", "RShift", "Space", "Tab", "Enter", "Ctrl", "Alt", "Backspace", "Menu",
                "Up", "Down", "ArrowLeft", "ArrowRight",
                "Num0", "Num1", "Num2", "Num3", "Num4", "Num5", "Num6", "Num7", "Num8", "Num9",
                "NumDot", "NumDiv", "NumMul", "NumSub", "NumAdd", "NumLock",
                "MouseLeft", "MouseRight", "MouseMiddle", "MouseX1", "MouseX2", "WheelUp", "WheelDown",
                "SetEnable", "SetDisable", "TriggerEnable", "TogglePause", "Pass"
            });
            KeyTextBox.SetSuggestions(suggestions);

            foreach (var bn in Mapping.ButtonNames)
            {
                if (IsDpadButton(bn)) continue;   // 十字键放到「十字键作用」下面
                var tb = AddKeyRow(table, ref row, bn);
                _schemeControls[bn] = tb;
            }

            // 组合键：绕开读不到的键（比如分享键）。两个键同时按住够时长才触发。
            _tips.SetToolTip(_txtPauseCombo,
                "两个按键名用 + 连接，@ 后面是按住秒数，例如 Start+Back@1（菜单键 + 视图键按住 1 秒）\r\n"
                + "触发的是全局开关：停掉 / 恢复全部映射注入。留空 = 关闭。");
            _schemeControls["PauseCombo"] = _txtPauseCombo;
            AddRow(table, ref row, "全局开关组合键\n（例：Start+Back@1）", _txtPauseCombo);

            // 十字键作用紧挨着四个方向的单独配置，方便对照
            _cmbDpad.Items.AddRange(new object[] { "无", "WASD", "方向键", "WASD + 方向键", "自定义（用下面四行）" });
            _cmbDpad.DropDownStyle = ComboBoxStyle.DropDownList;
            _schemeControls["Dpad"] = _cmbDpad;
            AddRow(table, ref row, "十字键作用", _cmbDpad);
            foreach (var bn in new[] { "DUp", "DDown", "DLeft", "DRight" })
            {
                var tb = AddKeyRow(table, ref row, bn);
                _schemeControls[bn] = tb;
            }

            _slDeadzone = new SliderBox(0, 0.6, 2, Sc(76), Sc(26));
            _schemeControls["Deadzone"] = _slDeadzone;
            AddRow(table, ref row, "死区（0–0.6）", _slDeadzone);
            // 每根摇杆只选一个作用，避免「开关 + 下拉」重复表达
            var stickRoles = new object[] { "无", "鼠标", "滚轮", "移动（WASD）", "移动（方向键）", "移动（WASD+方向键）" };
            _cmbLeftStick.Items.AddRange(stickRoles);
            _cmbLeftStick.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbRightStick.Items.AddRange(stickRoles);
            _cmbRightStick.DropDownStyle = ComboBoxStyle.DropDownList;
            _schemeControls["LeftStick"] = _cmbLeftStick;
            _schemeControls["RightStick"] = _cmbRightStick;
            AddRow(table, ref row, "左摇杆作用", _cmbLeftStick);
            AddRow(table, ref row, "右摇杆作用", _cmbRightStick);

            _cmbMouseMode.Items.AddRange(new object[] { "触摸板（相对移动）", "绝对定位（像手柄光标）" });
            _cmbMouseMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _schemeControls["Relative"] = _cmbMouseMode;
            _slMouseSpeed = new SliderBox(100, 3000, 0, Sc(76), Sc(26));
            _schemeControls["MouseSpeed"] = _slMouseSpeed;
            AddRow(table, ref row, "鼠标模式", _cmbMouseMode);
            AddRow(table, ref row, "鼠标速度（像素/秒）", _slMouseSpeed);

            _slWheelSpeed = new SliderBox(1, 20, 0, Sc(76), Sc(26));
            _schemeControls["WheelSpeed"] = _slWheelSpeed;
            AddRow(table, ref row, "滚轮速度（格/秒）", _slWheelSpeed);

            _configScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            _configScroll.Controls.Add(table);
            _visual.Dock = DockStyle.Fill;
            _viewTabs.Dock = DockStyle.Fill;
            _viewTabs.TabPages.Add(_configTab);
            _viewTabs.TabPages.Add(_mapTab);
            _rightHost.Dock = DockStyle.Fill;
            _rightHost.Controls.Add(_splitRight);
            _rightHost.Controls.Add(_viewTabs);
            right.Controls.Add(_rightHost);
            right.Controls.Add(topBar);

            // 底部：最近配置切换记录，固定只露三行，其余滚动
            _bottomBar = new Panel { Dock = DockStyle.Bottom, Height = Sc(98) };
            var bottom = _bottomBar;
            var recentLabel = new Label
            {
                Text = "最近状态变化（时间 / 配置切换或前台窗口变化）",
                Dock = DockStyle.Top,
                Height = Sc(24),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(Sc(8), 0, 0, 0)
            };
            _recentSwitches.Dock = DockStyle.Fill;
            _recentSwitches.View = View.Details;
            // 带列名，但点列头不排序；列宽可拖，拖完由 FitRecentColumns 平衡，保证不出横向滚动条
            _recentSwitches.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _recentSwitches.FullRowSelect = true;
            _recentSwitches.MultiSelect = false;
            _recentSwitches.HideSelection = false;
            _recentSwitches.Scrollable = true;
            _recentSwitches.Font = new Font(Font.FontFamily, Math.Max(8f, Font.Size - 1f), FontStyle.Regular, GraphicsUnit.Point);
            _recentSwitches.Columns.Add("时间", Sc(64));
            _recentSwitches.Columns.Add("变化", Sc(190));
            _recentSwitches.Columns.Add("窗口", Sc(240));
            _recentSwitches.ColumnWidthChanged += (s, e) =>
            {
                // 用户拖列头就记住，之后不再自动改列宽（想让「窗口」列更宽就随便拖）
                if (_recentColsArmed && _recentSwitches.Columns.Count == 3)
                {
                    bool ours = _recentSwitches.Columns[0].Width == _recentApplied[0]
                             && _recentSwitches.Columns[1].Width == _recentApplied[1]
                             && _recentSwitches.Columns[2].Width == _recentApplied[2];
                    if (!ours) _recentColsUserResized = true;
                }
                ScheduleRecentRefresh();
            };
            _recentSwitches.Resize += (s, e) => { FitRecentColumns(); FitRecentHeight(); };
            // 高度按「标签 + 列头 + 恰好 3 行」算；窗口显示后再按真实列头高度校正（FitRecentHeight）
            int rowH = _recentSwitches.Font.Height + Sc(6);
            bottom.Height = Sc(24) + rowH * 4 + Sc(4);
            // 手柄连接状态：底部常驻一个小灯，绿灯=已连接，灰灯=未连接
            _padStatus = new Label { Text = "● 手柄未连接", AutoSize = true, ForeColor = Color.Gray, Margin = Padding.Empty };
            var padHost = new Panel { Dock = DockStyle.Right };
            padHost.Controls.Add(_padStatus);
            padHost.Width = Sc(10) + _padStatus.PreferredSize.Width + Sc(8);
            padHost.Layout += (s, e) =>
            {
                padHost.SuspendLayout();
                _padStatus.Location = new Point(Sc(6), Math.Max(0, (padHost.ClientSize.Height - _padStatus.Height) / 2));
                padHost.ResumeLayout();
            };
            bottom.Controls.Add(_recentSwitches);
            bottom.Controls.Add(recentLabel);
            bottom.Controls.Add(padHost);
            Controls.Add(bottom);
            // 并列模式下「编辑区 | 映射图」；单视图时由 TabControl 承载两个页面。
            _splitRight.Dock = DockStyle.Fill;
            _splitRight.FixedPanel = FixedPanel.Panel1;
            _splitRight.Panel1.Controls.Add(_configScroll);
            _splitRight.Panel2.Controls.Add(_visual);
            _viewTabs.Visible = false;
            _splitRight.Visible = true;
            // 并列模式：收起/展开映射图做成分隔条上的小把手，底栏那个按钮只留给单视图
            _btnSplitToggle = new Button
            {
                Text = "▶",
                FlatStyle = FlatStyle.Flat,
                Width = Sc(15),
                Height = Sc(52),
                TabStop = false,
                Margin = Padding.Empty,
                Cursor = Cursors.Hand,
                Font = new Font(Font.FontFamily, Math.Max(7f, Font.Size - 2f), FontStyle.Regular, GraphicsUnit.Point),
                BackColor = Color.FromArgb(0xED, 0xF0, 0xF4)
            };
            _btnSplitToggle.FlatAppearance.BorderSize = 0;
            _btnSplitToggle.FlatAppearance.MouseOverBackColor = Color.FromArgb(0xDB, 0xE2, 0xEA);
            var splitTip = new ToolTip();
            _btnSplitToggle.Click += (s, e) => ToggleMap();
            _btnSplitToggle.MouseEnter += (s, e) =>
                splitTip.SetToolTip(_btnSplitToggle, _splitRight.Panel2Collapsed ? "展开映射图" : "收起映射图");
            _rightHost.Controls.Add(_btnSplitToggle);
            _splitRight.SplitterMoved += (s, e) => PlaceSplitToggle();
            _splitRight.SizeChanged += (s, e) => PlaceSplitToggle();
            split.Panel2.Controls.Add(right);
            RefreshMappingSources();
            UpdatePauseUi();
            UpdateAutostartUi();

            // 映射图兼当手柄检测器：定时读一次手柄，按下的键/摇杆位置实时画出来
            _padTimer = new System.Windows.Forms.Timer { Interval = 33 };
            _padTimer.Tick += (s, e) => PollPadForVisual();
            _padTimer.Start();

            WireEvents();
        }

        private static bool IsDpadButton(string bn) => bn == "DUp" || bn == "DDown" || bn == "DLeft" || bn == "DRight";

        private static bool AnyDpadButtonSet(Mapping map)
        {
            foreach (var id in new[] { "DUp", "DDown", "DLeft", "DRight" })
            {
                string v = map.GetButton(id);
                if (!string.IsNullOrEmpty(v) && !string.Equals(v, "None", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static string ButtonLabel(string bn)
        {
            switch (bn)
            {
                case "L3": return "按键 L3（左摇杆按下）";
                case "R3": return "按键 R3（右摇杆按下）";
                case "Guide": return "按键 Guide（Xbox 键）";
                case "LB": return "按键 LB（左肩键）";
                case "RB": return "按键 RB（右肩键）";
                case "LT": return "按键 LT（左扳机）";
                case "RT": return "按键 RT（右扳机）";
                case "DUp": return "按键 DUp（十字键上）";
                case "DDown": return "按键 DDown（十字键下）";
                case "DLeft": return "按键 DLeft（十字键左）";
                case "DRight": return "按键 DRight（十字键右）";
                case "Start": return "按键 Start（菜单）";
                case "Back": return "按键 Back（视图）";
                default: return "按键 " + bn;
            }
        }

        private void AddRow(TableLayoutPanel t, ref int row, string label, Control c)
        {
            t.RowCount = row + 1;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var l = new Label { Text = label, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Anchor = AnchorStyles.Left, Padding = new Padding(0, Sc(6), Sc(10), 0) };
            t.Controls.Add(l, 0, row);
            c.Margin = new Padding(0, Sc(3), 0, Sc(3));
            // 输入框铺满整格：高 DPI 下固定宽度会超出列宽，被面板边缘裁掉
            if (c is TextBox || c is ComboBox || c is SliderBox || c is Panel) c.Dock = DockStyle.Fill;
            else c.Anchor = AnchorStyles.Left;
            t.Controls.Add(c, 1, row);
            row++;
        }

        // 方案字段按是否不注入、是否跟随来源统一启用/禁用；来源选择本身始终可用。
        private bool CanEditMapping()
        {
            int i = SelectedIndex;
            // 桌面配置同样可以改按键；只有「不注入」或正在跟随来源时才锁定
            return i >= 0 && !_profiles[i].NoInject
                && string.IsNullOrEmpty(_profiles[i].MappingSource);
        }

        private void SetMappingControlsEnabled(bool on)
        {
            foreach (var c in _schemeControls.Values) c.Enabled = on;
        }

        private void UpdateMappingControlsEnabled()
        {
            int i = SelectedIndex;
            bool canEdit = CanEditMapping();
            SetMappingControlsEnabled(canEdit);
            UpdateDpadMoveUi();
            UpdateStickUi();
            _cmbMappingSource.Enabled = i >= 0;
            _lblMappingSource.Enabled = i >= 0;
            _lblMappingSource.Text = i >= 0 && !string.IsNullOrEmpty(_profiles[i].MappingSource)
                ? "实时跟随：" + _profiles[i].MappingSource + "（方案控件已锁定）"
                : "实时跟随";
            _chkCaptureMode.Enabled = canEdit;
            if (!canEdit && _chkCaptureMode.Checked) _chkCaptureMode.Checked = false;
        }

        private static string RoleValue(int index) => index >= 0 && index < RoleValues.Length ? RoleValues[index] : StickRoles.None;

        private static int RoleIndex(string role)
        {
            int i = Array.IndexOf(RoleValues, StickRoles.Normalize(role));
            return i < 0 ? 0 : i;
        }

        // 摇杆作用互斥：同为鼠标或同为滚轮时，后选的那根生效，另一根回到「无」
        private void ApplyStickRole(bool left, int index)
        {
            if (SelectedIndex < 0) return;
            var map = _profiles[SelectedIndex].Map;
            string l = StickRoles.Of(map, true);
            string r = StickRoles.Of(map, false);
            if (left) l = RoleValue(index); else r = RoleValue(index);
            if ((l == StickRoles.Mouse && r == StickRoles.Mouse) || (l == StickRoles.Wheel && r == StickRoles.Wheel))
            {
                if (left) r = StickRoles.None; else l = StickRoles.None;
            }
            map.LeftStick = l;
            map.RightStick = r;
            StickRoles.SyncLegacy(map);
            Save();
            LoadSelected();
        }

        private void UpdateStickUi()
        {
            if (SelectedIndex < 0) return;
            var map = _profiles[SelectedIndex].Map;
            bool mouse = StickRoles.Of(map, true) == StickRoles.Mouse || StickRoles.Of(map, false) == StickRoles.Mouse;
            bool wheel = StickRoles.Of(map, true) == StickRoles.Wheel || StickRoles.Of(map, false) == StickRoles.Wheel;
            bool canEdit = CanEditMapping();
            _cmbMouseMode.Enabled = canEdit && mouse;
            _slMouseSpeed.Enabled = canEdit && mouse;
            _slWheelSpeed.Enabled = canEdit && wheel;
        }

        private void UpdateDpadMoveUi()
        {
            bool custom = _cmbDpad != null && _cmbDpad.SelectedIndex == 4;
            bool canEdit = CanEditMapping();
            foreach (var id in new[] { "DUp", "DDown", "DLeft", "DRight" })
            {
                if (_btnBoxes.TryGetValue(id, out var tb)) tb.Enabled = canEdit && custom;
                if (_captureBtns.TryGetValue(id, out var cb)) cb.Enabled = canEdit && custom;
            }
        }

        private void RefreshMappingSources()
        {
            string selected = _cmbMappingSource.SelectedItem as string;
            _loading = true;
            _cmbMappingSource.Items.Clear();
            _cmbMappingSource.Items.Add("（独立方案）");
            int target = SelectedIndex;
            for (int i = 0; i < _profiles.Count; i++)
            {
                var p = _profiles[i];
                if (i == target || !string.IsNullOrEmpty(p.MappingSource)) continue;
                if (_cmbMappingSource.Items.Contains(p.Name)) continue;
                _cmbMappingSource.Items.Add(p.Name);
            }
            if (selected != null && _cmbMappingSource.Items.Contains(selected)) _cmbMappingSource.SelectedItem = selected;
            else _cmbMappingSource.SelectedIndex = 0;
            _loading = false;
        }

        private void WireEvents()
        {
            _cmbLayout.SelectedIndexChanged += (s, e) => ApplyLayoutMode();
            _txtName.TextChanged += (s, e) =>
            {
                if (_loading || SelectedIndex < 0) return;
                string oldName = _profiles[SelectedIndex].Name;
                string newName = _txtName.Text;
                if (string.IsNullOrWhiteSpace(newName))
                {
                    _loading = true;
                    _txtName.Text = oldName;
                    _loading = false;
                    return;
                }
                _profiles[SelectedIndex].Name = newName;
                bool isIndependent = string.IsNullOrEmpty(_profiles[SelectedIndex].MappingSource);
                if (isIndependent)
                {
                    foreach (var p in _profiles)
                        if (string.Equals(p.MappingSource, oldName, StringComparison.OrdinalIgnoreCase)) p.MappingSource = newName;
                }
                Save();
                RefreshMappingSources();
                UpdateMappingControlsEnabled();
            };
            _txtProcess.TextChanged += (s, e) => { if (_loading) return; if (SelectedIndex >= 0) { _profiles[SelectedIndex].ProcessName = _txtProcess.Text; Save(); UpdateLaunchButton(); } };
            _txtWindowTitle.TextChanged += (s, e) => { if (_loading) return; if (SelectedIndex >= 0) { _profiles[SelectedIndex].WindowTitle = _txtWindowTitle.Text; Save(); } };
            _cmbMatchMode.SelectedIndexChanged += (s, e) =>
            {
                if (_loading) return;
                if (SelectedIndex < 0) return;
                var p = _profiles[SelectedIndex];
                bool wasIndependent = string.IsNullOrEmpty(p.MappingSource);
                p.MatchMode = ModeFromIndex(_cmbMatchMode.SelectedIndex);
                if (string.Equals(p.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase))
                {
                    p.MappingSource = "";
                    _cmbMappingSource.SelectedItem = "（独立方案）";
                }
                else if (!wasIndependent)
                {
                    var desktop = _profiles.Find(x => string.Equals(x.MatchMode, "Desktop", StringComparison.OrdinalIgnoreCase));
                    if (desktop != null) p.MappingSource = desktop.Name;
                }
                UpdateMatchModeUi(p.MatchMode);
                RefreshMappingSources();
                UpdateMappingControlsEnabled();
                // 切成桌面/全屏后要挪到列表顶部；按对象重新选中，避免索引错位选到别的配置
                NormalizeProfileOrder();
                RefreshListKeeping(p);
                Save();
            };
            _chkEnabled.CheckedChanged += (s, e) => { if (_loading) return; if (SelectedIndex >= 0) { _profiles[SelectedIndex].Enabled = _chkEnabled.Checked; Save(); } };
            _chkNoInject.CheckedChanged += (s, e) =>
            {
                if (_loading) return;
                if (SelectedIndex < 0) return;
                _profiles[SelectedIndex].NoInject = _chkNoInject.Checked;
                UpdateMappingControlsEnabled();
                Save();
            };
            foreach (var kv in _btnBoxes)
            {
                var bn = kv.Key;
                kv.Value.TextChanged += (s, e) => { if (_loading) return; if (SelectedIndex >= 0 && CanEditMapping()) { _profiles[SelectedIndex].Map.SetButton(bn, kv.Value.Text); Save(); } };
                kv.Value.KeyDown += OnMappingKeyDown;
                kv.Value.KeyUp += OnMappingKeyUp;
                kv.Value.LostFocus += (s, e) =>
                {
                    // 焦点在键位框之间移动不能取消捕获（「捕获一个」要挨个跳）；
                    // 真点到别的控件去了才收掉
                    if (!_chkCaptureMode.Checked || _armedBox != null) return;
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed || !_chkCaptureMode.Checked) return;
                        foreach (var b in _keyOrder)
                            if (b.Focused) return;
                        CancelCapture();
                    }));
                };
            }
            _cmbMappingSource.SelectedIndexChanged += (s, e) =>
            {
                if (_loading || SelectedIndex < 0) return;
                var p = _profiles[SelectedIndex];
                string source = _cmbMappingSource.SelectedItem as string;
                string next = string.Equals(source, "（独立方案）", StringComparison.Ordinal) ? "" : (source ?? "");
                if (string.Equals(p.MappingSource ?? "", next, StringComparison.OrdinalIgnoreCase)) return;
                if (next.Length > 0 && string.IsNullOrEmpty(p.MappingSource))
                    p.Map = ProfileMapping.EffectiveMap(p, _profiles).Clone();
                p.MappingSource = next;
                Save();
                LoadSelected();
            };
            _slDeadzone.ValueChanged += (s, e) => { if (_loading || !CanEditMapping() || SelectedIndex < 0) return; _profiles[SelectedIndex].Map.Deadzone = _slDeadzone.Value; Save(); };
            _txtPauseCombo.TextChanged += (s, e) =>
            {
                UpdatePauseComboHint();
                if (_loading || !CanEditMapping() || SelectedIndex < 0) return;
                _profiles[SelectedIndex].Map.PauseCombo = _txtPauseCombo.Text.Trim();
                Save();
            };
            _cmbLeftStick.SelectedIndexChanged += (s, e) => { if (_loading || !CanEditMapping()) return; ApplyStickRole(true, _cmbLeftStick.SelectedIndex); };
            _cmbRightStick.SelectedIndexChanged += (s, e) => { if (_loading || !CanEditMapping()) return; ApplyStickRole(false, _cmbRightStick.SelectedIndex); };
            _cmbDpad.SelectedIndexChanged += (s, e) =>
            {
                if (_loading || !CanEditMapping()) return;
                if (SelectedIndex < 0) return;
                var map = _profiles[SelectedIndex].Map;
                switch (_cmbDpad.SelectedIndex)
                {
                    case 1: map.DpadMove = true; map.MoveKeys = "wasd"; break;
                    case 2: map.DpadMove = true; map.MoveKeys = "arrows"; break;
                    case 3: map.DpadMove = true; map.MoveKeys = "both"; break;
                    default: map.DpadMove = false; break; // 无 / 自定义
                }
                Save();
                UpdateDpadMoveUi();
            };
            _cmbMouseMode.SelectedIndexChanged += (s, e) => { if (_loading || !CanEditMapping()) return; if (SelectedIndex >= 0) { _profiles[SelectedIndex].Map.RelativeMouse = _cmbMouseMode.SelectedIndex == 0; Save(); } };
            _slMouseSpeed.ValueChanged += (s, e) => { if (_loading || !CanEditMapping() || SelectedIndex < 0) return; _profiles[SelectedIndex].Map.MouseSpeed = _slMouseSpeed.Value; Save(); };
            _slWheelSpeed.ValueChanged += (s, e) => { if (_loading || !CanEditMapping() || SelectedIndex < 0) return; _profiles[SelectedIndex].Map.WheelSpeed = _slWheelSpeed.Value; Save(); };
            _chkCaptureMode.CheckedChanged += (s, e) =>
            {
                if (_chkCaptureMode.Checked)
                {
                    _captureTarget = null;
                    InstallMouseCaptureHook();
                    _chkCaptureMode.Text = "捕获中：按一个自动跳到下一个（Esc 退出）";
                }
                else CancelCapture();
            };
            foreach (var tb in _btnBoxes.Values)
                tb.Enter += (s, e) => { if (_chkCaptureMode.Checked && CanEditMapping()) { _captureTarget = tb; } };
            _chkCaptureMode.Text = "捕获一个";
        }

        private void ShowKeyHelp()
        {
            using (var f = new Form
            {
                Text = "键位说明",
                Width = Sc(600),
                Height = Sc(560),
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
                ShowIcon = false
            })
            {
                var tb = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    WordWrap = false,
                    ScrollBars = ScrollBars.Both,
                    Dock = DockStyle.Fill,
                    Font = new Font("Microsoft YaHei UI", 9f),
                    Text = KeyHelpText
                };
                var bar = new Panel { Dock = DockStyle.Bottom, Height = Sc(46) };
                var close = new Button { Text = "关闭", Dock = DockStyle.Right, Width = Sc(96), DialogResult = DialogResult.OK };
                var copy = new Button { Text = "复制全部", Dock = DockStyle.Right, Width = Sc(96) };
                copy.Click += (s, e) =>
                {
                    try { Clipboard.SetText(tb.Text); } catch { }
                };
                bar.Controls.Add(close);
                bar.Controls.Add(copy);
                f.Controls.Add(tb);
                f.Controls.Add(bar);
                f.AcceptButton = close;
                f.CancelButton = close;
                f.ShowDialog(this);
            }
        }
    }
}
