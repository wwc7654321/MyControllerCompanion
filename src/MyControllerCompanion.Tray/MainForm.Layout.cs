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
        // 第一次真正以正常尺寸显示时算一次布局：分栏、列宽、窗口位置。
        // 最小化启动走 OnShown 会被跳过，所以在 Resize 里补一次，否则还原后列宽/分栏全是默认值。
        private void ApplyInitialLayout()
        {
            if (_layoutDone) return;
            _layoutDone = true;
            Log("layout: dpi=" + DeviceDpi + " scale=" + _scale + " client=" + ClientSize.Width + "x" + ClientSize.Height);
            try
            {
                // 屏幕放不下就缩到工作区大小（有些机器 100% 缩放的笔记本只有 1366x768）
                var wa = Screen.FromControl(this).WorkingArea;
                if (Width > wa.Width - 20 || Height > wa.Height - 40)
                {
                    Width = Math.Max(Math.Min(Width, wa.Width - 24), MinimumSize.Width);
                    Height = Math.Max(Math.Min(Height, wa.Height - 48), MinimumSize.Height);
                }

                // 高 DPI 下窗口按物理像素算得很宽，默认位置可能把右/下边挤出屏幕，居中放并保证整窗可见
                Location = new Point(
                    wa.Left + Math.Max(0, (wa.Width - Width) / 2),
                    wa.Top + Math.Max(0, (wa.Height - Height) / 2));
                Log("placed: " + Bounds + " in " + wa);

                // 主分栏宽度按实际像素分配：列表 | 右侧内容
                SetSplit(_split, Sc(240), Sc(500), (int)(_split.Width * 0.22f));
                SetSplit(_splitRight, Sc(380), Sc(380), (int)(_split.Panel2.Width * 0.52f));
                PlaceSplitToggle();

                // 列宽按可用宽度分配：「匹配」「状态」固定，剩下的都给名称
                int avail = _list.Width;
                _colMode.Width = Sc(50);
                _colState.Width = Sc(96);
                _colName.Width = Math.Max(Sc(96), avail - _colMode.Width - _colState.Width - Sc(28));

                FitRecentColumns();
                FitRecentHeight();
            }
            catch { }
            if (_startMapCollapsed) ToggleMap();
        }

        // 收起/展开右侧手柄映射图：收起时「收窄窗口」去掉映射图那一段宽度，编辑区不拉伸；
        // 展开时把宽度还回来、恢复分割位置
        private void SetMapCollapsed(bool collapse)
        {
            if (_cmbLayout.SelectedIndex == 1 || collapse == _mapCollapsed) return;
            if (collapse)
            {
                _mapSplitBeforeCollapse = _splitRight.SplitterDistance;
                _mapWidthBeforeCollapse = Math.Max(0, _splitRight.Width - _splitRight.SplitterDistance);
                _widthBeforeMapCollapse = Width;
                MinimumSize = new Size(Sc(700), Sc(420));
                // 收起后右侧只剩编辑区：先把主分栏右半的最小宽度放松，
                // 否则窗口缩到 700 时主分栏仍要求右半 ≥500，布局会被裁掉、把手也会跑到窗口外
                SetSplit(_split, Sc(240), Sc(260), _split.SplitterDistance);
                Width = Math.Max(MinimumSize.Width, Width - _mapWidthBeforeCollapse);
                _splitRight.Panel2Collapsed = true;
                _mapCollapsed = true;
            }
            else
            {
                // 展开时把并列视图的最小宽度也还回来，否则之后拖动窗口会卡在收起时的 700
                MinimumSize = new Size(Sc(820), Sc(420));
                // 按收起前的宽度还原（别用「当前宽度 + 映射图宽度」：窗口被最小宽度夹过时会越撑越宽）
                var wa = Screen.FromControl(this).WorkingArea;
                int target = Math.Max(_widthBeforeMapCollapse, MinimumSize.Width);
                Width = Math.Min(target, Math.Max(MinimumSize.Width, wa.Width - Sc(20)));
                SetSplit(_split, Sc(240), Sc(500), _split.SplitterDistance);
                _splitRight.Panel2Collapsed = false;
                _mapCollapsed = false;
                SetSplit(_splitRight, Sc(300), Sc(260), _mapSplitBeforeCollapse);
            }
            PlaceSplitToggle();
            // 窗口宽度/分栏位置是异步重排的，等这一轮布局跑完再摆一次把手
            try { BeginInvoke(new Action(PlaceSplitToggle)); } catch { }
        }

        // 并列模式的小把手：贴在分隔条中间，点一下收起/展开右侧映射图。
        // 收起后没有分隔条了，就贴在内容区右边缘，保证还能点回来。
        private void PlaceSplitToggle()
        {
            if (_btnSplitToggle == null || _splitRight == null || _rightHost == null) return;
            bool split = _cmbLayout.SelectedIndex != 1 && _splitRight.Visible;
            _btnSplitToggle.Visible = split;
            if (!split) return;
            int x = _splitRight.Panel2Collapsed || _splitRight.SplitterDistance <= 0
                ? _splitRight.ClientSize.Width
                : _splitRight.SplitterDistance;
            int y = (_splitRight.ClientSize.Height - _btnSplitToggle.Height) / 2;
            _btnSplitToggle.Text = _splitRight.Panel2Collapsed ? "◀" : "▶";
            try { _rightHost.Controls.SetChildIndex(_btnSplitToggle, 0); } catch { }
            int px = _splitRight.Left + x - _btnSplitToggle.Width / 2;
            // 收起时 x 正好是内容区右边缘，半个按钮会超出父容器被裁掉，往里收一下
            px = Math.Max(0, Math.Min(px, _rightHost.ClientSize.Width - _btnSplitToggle.Width));
            _btnSplitToggle.Location = new Point(px, _splitRight.Top + Math.Max(0, y));
        }

        // 只有并列模式有「收起/展开映射图」：入口是分隔条上的小把手。
        // 单视图靠顶部 Tab 切换配置/映射图，不需要额外按钮。
        private void ToggleMap()
        {
            if (_cmbLayout.SelectedIndex == 1) return;
            SetMapCollapsed(!_mapCollapsed);
            Log("map panel " + (_mapCollapsed ? "collapsed" : "expanded")
                + " form=" + Width + " splitRight=" + _splitRight.Width
                + " editor=" + _splitRight.Panel1.Width + " map=" + (_splitRight.Panel2Collapsed ? 0 : _splitRight.Panel2.Width));
        }

        // SplitContainer 的最小宽度和分割位置互相约束，宽度不够时先放宽最小宽度，避免抛异常
        private void SetSplit(SplitContainer sc, int min1, int min2, int want)
        {
            int w = sc.Width;
            if (w <= 0) return;
            int gap = Sc(30);
            if (w < min1 + min2 + gap)
            {
                min1 = Math.Max(Sc(60), (w - gap) / 3);
                min2 = Math.Max(Sc(60), (w - gap) / 3);
            }
            int lo = Math.Min(min1, w - gap);
            int hi = Math.Max(lo, w - min2 - Sc(4));
            int d = Math.Max(lo, Math.Min(hi, want));
            string err = "";
            try { sc.Panel1MinSize = lo; } catch (Exception e) { err += " p1min:" + e.Message; }
            try { sc.Panel2MinSize = Math.Max(Sc(25), Math.Min(min2, w - lo - Sc(4))); } catch (Exception e) { err += " p2min:" + e.Message; }
            try { sc.SplitterDistance = d; } catch (Exception e) { Log("setsplit failed: " + e.Message); }
        }

        private void ApplyLayoutMode()
        {
            bool single = _cmbLayout.SelectedIndex == 1;
            if (single)
            {
                if (_mapCollapsed)
                {
                    // 单视图不显示并列分栏，但回到并列时映射图还得有位置，先把收起时减掉的宽度还回来
                    MinimumSize = new Size(Sc(820), Sc(420));
                    Width += _mapWidthBeforeCollapse;
                    _splitRight.Panel2Collapsed = false;
                    _mapCollapsed = false;
                }
                _splitRight.Panel1.Controls.Remove(_configScroll);
                _splitRight.Panel2.Controls.Remove(_visual);
                _configTab.Controls.Add(_configScroll);
                _mapTab.Controls.Add(_visual);
                _rightHost.Controls.Add(_viewTabs);
                _viewTabs.SelectedIndex = 0;
                _viewTabs.Visible = true;
                _splitRight.Visible = false;
            }
            else
            {
                _configTab.Controls.Remove(_configScroll);
                _mapTab.Controls.Remove(_visual);
                _viewTabs.Visible = false;
                _rightHost.Controls.Remove(_viewTabs);
                _splitRight.Panel1.Controls.Add(_configScroll);
                _splitRight.Panel2.Controls.Add(_visual);
                _splitRight.Visible = true;
            }
            ApplyWidthForLayout(single);
            if (!single && !_mapCollapsed && _splitRight.Width > Sc(200))
                SetSplit(_splitRight, Sc(300), Sc(260), (int)(_splitRight.Width * 0.52f));
            PlaceSplitToggle();
        }

        // 单视图只显示一侧内容，窗口可以明显收窄，最小宽度也比并列视图小；
        // 切回并列时恢复原来的宽度，避免把映射图挤没。
        private void ApplyWidthForLayout(bool single)
        {
            var wa = Screen.FromControl(this).WorkingArea;
            if (single)
            {
                if (!_singleWidthSaved)
                {
                    _widthBeforeSingle = Width;
                    _singleWidthSaved = true;
                }
                MinimumSize = new Size(Sc(600), Sc(420));
                // 主分栏右半的最小宽度要一起放开，否则窗口缩到 600 时 SplitContainer 会把宽度顶回去
                SetSplit(_split, Sc(180), Sc(360), _split.SplitterDistance);
                // 单视图只放一侧内容，明显窄于默认并列窗口，切换时才有「换视图」的观感
                int target = Math.Max(MinimumSize.Width, Sc(750));
                target = Math.Min(target, Math.Max(MinimumSize.Width, wa.Width - Sc(40)));
                target = Math.Min(target, Math.Max(MinimumSize.Width, _widthBeforeSingle));
                if (Width > target) Width = target;
                Log("width single: form=" + Width + " min=" + MinimumSize.Width
                    + " left=" + _split.Panel1.Width + " right=" + _split.Panel2.Width);
            }
            else
            {
                MinimumSize = new Size(Sc(820), Sc(420));
                SetSplit(_split, Sc(240), Sc(500), _split.SplitterDistance);
                if (_singleWidthSaved)
                {
                    _singleWidthSaved = false;
                    int restored = Math.Max(MinimumSize.Width, _widthBeforeSingle);
                    if (Width < restored) Width = restored;
                }
                Log("width split: form=" + Width + " min=" + MinimumSize.Width);
            }
        }
    }
}
