using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Tray
{
    public static partial class Program
    {
        private static void Mode_dialog_test(string[] args)
        {
            var list = ProfilesStore.Load(ProfilesStore.DefaultFile());
            Application.Run(new CopyMappingDialog(list.Count > 0 ? list[0].Name : "测试配置", list));
        }

        private static void Mode_launch_test(string[] args)
        {
            string dir = Path.Combine(Path.GetTempPath(), "mycontrollercompanion-launch-test");
            Directory.CreateDirectory(dir);
            string store = Path.Combine(dir, "profiles.json");
            // whoami 不带参数会立刻自己退出，不弹窗口，返回值里有 pid 就能证明进程真被拉起
            string target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "whoami.exe");

            var list = new List<Profile>
            {
                new Profile { Name = "桌面", MatchMode = "Desktop", Map = MainForm.DefaultDesktopMap() },
                new Profile { Name = "示例游戏", MatchMode = "Process", ProcessName = "hello", ExePath = target, Map = MainForm.DefaultDesktopMap() }
            };
            // 自己起一个记事本当「正跑着的进程」：路径拿得到，结束时也能直接关掉
            System.Diagnostics.Process sample = null;
            string sampleProc = "", sampleExe = "";
            try
            {
                string notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
                sample = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = notepad, UseShellExecute = true });
                for (int i = 0; i < 50 && sample != null; i++)
                {
                    sample.Refresh();
                    if (sample.MainWindowHandle != IntPtr.Zero) break;
                    System.Threading.Thread.Sleep(100);
                }
                sampleProc = "notepad";
                sampleExe = sample.MainModule.FileName;
            }
            catch (Exception ex) { Console.WriteLine("sample-spawn-failed: " + ex.Message); }
            if (sampleProc.Length > 0)
                list.Add(new Profile { Name = "自动记录", MatchMode = "Process", ProcessName = sampleProc, ExePath = "", Map = MainForm.DefaultDesktopMap() });
            list.Add(new Profile { Name = "路径失效", MatchMode = "Process", ProcessName = "nope", ExePath = Path.Combine(dir, "missing.exe"), Map = MainForm.DefaultDesktopMap() });
            int idxLaunch = list.FindIndex(x => x.Name == "示例游戏");
            int idxAuto = list.FindIndex(x => x.Name == "自动记录");
            int idxMissing = list.FindIndex(x => x.Name == "路径失效");
            ProfilesStore.Save(store, list);
            Environment.SetEnvironmentVariable("MYCONTROLLERCOMPANION_STORE", store);

            using (var f = new MainForm(false))
            {
                f.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(700);
                Application.DoEvents();
                f.SelectProfileForTest(idxLaunch);
                Application.DoEvents();
                Console.WriteLine("launch-btn(before)=" + f.LaunchButtonForTest);
                Console.WriteLine("proc-row=" + f.ProcRowForTest);
                System.Threading.Thread.Sleep(400);
                Application.DoEvents();
                Console.WriteLine("proc-row(late)=form=" + f.Width + " " + f.ProcRowForTest);
                SaveShotClient(f, Path.Combine(dir, "launch.png"));
                Console.WriteLine("launch-now=" + f.LaunchNowForTest());
                if (idxAuto >= 0)
                {
                    f.SelectProfileForTest(idxAuto);
                    Application.DoEvents();
                    Console.WriteLine("auto-record(before)=" + f.LaunchButtonForTest);
                    System.Threading.Thread.Sleep(1300);
                    Application.DoEvents();
                    Console.WriteLine("auto-record(after)=" + f.LaunchButtonForTest);
                    Console.WriteLine("auto-record(expect)='" + sampleExe + "'");
                }
                else Console.WriteLine("auto-record=SKIP (样本进程没起来)");
                f.SelectProfileForTest(idxMissing);
                Application.DoEvents();
                Console.WriteLine("launch-btn(missing)=" + f.LaunchButtonForTest);
                f.SelectProfileForTest(0);
                Application.DoEvents();
                Console.WriteLine("launch-btn(desktop)=" + f.LaunchButtonForTest);
            }
            try { if (sample != null && !sample.HasExited) sample.Kill(); } catch { }
        }

        private static void Mode_minimize_test(string[] args)
        {
            using (var f = new MainForm(false))
            {
                f.WindowState = FormWindowState.Minimized;
                f.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(400);
                Application.DoEvents();
                Console.WriteLine("minimized: " + f.MinimizeStateForTest + " layoutDone=" + f.LayoutDoneForTest);
                f.WindowState = FormWindowState.Normal;
                Application.DoEvents();
                System.Threading.Thread.Sleep(500);
                Application.DoEvents();
                Console.WriteLine("restored: " + f.MinimizeStateForTest + " layoutDone=" + f.LayoutDoneForTest);
                Console.WriteLine("recent: " + f.RecentLayoutForTest);
                SaveShotClient(f, Path.Combine(Path.GetTempPath(), "minimize-restored.png"));
            }
        }

        private static void Mode_screenshot(string[] args)
        {
            string dir = args.Length >= 2 ? args[1] : Directory.GetCurrentDirectory();
            Directory.CreateDirectory(dir);
            using (var f = new MainForm(false))
            {
                f.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(700);
                Application.DoEvents();
                f.SelectProfileForTest(0);
                Application.DoEvents();
                System.Threading.Thread.Sleep(120);
                Application.DoEvents();
                SaveShotClient(f, Path.Combine(dir, "screenshot.png"));
                Console.WriteLine("button-rows=" + f.ButtonRowNamesForTest);
                // 按键行在配置表末尾：滚到底再截一张，确认新加的键位行真的建出来了
                f.ScrollConfigToBottomForTest();
                Application.DoEvents();
                System.Threading.Thread.Sleep(120);
                Application.DoEvents();
                SaveShotClient(f, Path.Combine(dir, "config-bottom.png"));
                // 手柄按下时的实时高亮：A + 十字键右 + LB，LT 压到一半，左右摇杆各推一边
                f.SetLiveForTest(0x1000 | 0x0008 | 0x0100, 200, 0, 20000, 12000, -18000, -15000);
                Application.DoEvents();
                System.Threading.Thread.Sleep(150);
                Application.DoEvents();
                var map = f.MapBoundsInClient;
                if (map.Width > 0 && map.Height > 0)
                    SaveShotClient(f, Path.Combine(dir, "map.png"), map);
                Console.WriteLine("screenshot dir=" + dir + " profiles=" + f.ProfileCountForTest);
            }
        }

        private static void Mode_layout_test(string[] args)
        {
            using (var f = new MainForm(false))
            {
                f.Show();
                Application.DoEvents();
                // 等状态定时器跑完一次，标题栏才会带上手柄/生效配置
                System.Threading.Thread.Sleep(700);
                Application.DoEvents();
                Console.WriteLine("split: width=" + f.Width + " min=" + f.MinimumSize.Width + " title=" + f.Text);
                Console.WriteLine("recent: " + f.RecentLayoutForTest);
                Console.WriteLine("proc-row: " + f.ProcRowForTest);
                var dm = MainForm.DefaultDesktopMap();
                var fm = MainForm.DefaultFullscreenMap();
                Console.WriteLine("defaults: desktop(A=" + dm.A + " Y=" + dm.Y + " move=" + dm.MoveKeys
                    + " dpad=" + dm.DpadMove + " speed=" + dm.MouseSpeed + " guide=" + dm.Guide + ")"
                    + " full(A=" + fm.A + " Y=" + fm.Y + " move=" + fm.MoveKeys + " repeat=" + fm.KeyRepeat + ")");
                // 手柄检测器：塞一份假输入（A + 十字键右 + LB，LT 200，左右摇杆各推一边）
                f.SetLiveForTest(0x1000 | 0x0008 | 0x0100, 200, 0, 20000, 12000, -18000, -15000);
                SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-live.png"));
                Console.WriteLine("split-toggle(before)=" + f.SplitToggleForTest);
                f.ClickSplitToggleForTest();
                Console.WriteLine("split-toggle(after collapse)=" + f.SplitToggleForTest + " width=" + f.Width);
                SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-map-collapsed.png"));
                f.ClickSplitToggleForTest();
                Console.WriteLine("split-toggle(after expand)=" + f.SplitToggleForTest + " width=" + f.Width);
                f.SelectProfileForTest(Math.Min(2, f.ProfileCountForTest - 1));
                f.SetMatchModeForTest(0);
                Console.WriteLine("match-mode(process): " + f.MatchModeUiForTest);
                f.SetMatchModeForTest(1);
                Console.WriteLine("match-mode(window): " + f.MatchModeUiForTest);
                f.SelectProfileForTest(0);
                f.FeedHistoryForTest(
                    "切换记录：配置 桌面 → 全屏默认应用；窗口「UnityPlayer.exe」→「SampleGame.exe」；sample=12:01:02",
                    "切换记录：配置 SampleGame.exe → 一个名字特别特别长的自定义配置方案；窗口「SampleGame.exe」→「AnotherGame.exe」；sample=12:03:04",
                    "切换记录：前台窗口「桌面」→「MyControllerCompanion 手柄映射 — 桌面 · 手柄已连接 · 前台: Code」；sample=12:05:06",
                    "切换记录：配置 桌面 → 全屏默认应用；窗口「a.exe」→「b.exe」；sample=12:07:08");
                Console.WriteLine("recent-after-feed: " + f.RecentLayoutForTest);
                f.DragRecentColumnForTest(2, 1500);
                Console.WriteLine("recent-after-drag: " + f.RecentLayoutForTest);
                f.Width += 200;
                Application.DoEvents();
                System.Threading.Thread.Sleep(60);
                Application.DoEvents();
                Console.WriteLine("recent-after-resize: " + f.RecentLayoutForTest);
                f.Width -= 200;
                Application.DoEvents();
                Console.WriteLine("sliders(before)=" + f.SlidersForTest + " disk=" + f.SavedSliderValuesForTest());
                f.DragSliderForTest("deadzone", 0.35);
                f.DragSliderForTest("mouse", 1500);
                f.TypeSliderForTest("wheel", "12");
                Console.WriteLine("sliders(after)=" + f.SlidersForTest + " disk=" + f.SavedSliderValuesForTest());
                SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-recent.png"));
                Console.WriteLine("profiles=" + f.ProfileCountForTest + " first=" + f.ProfileNameForTest(0));
                SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-split.png"));
                f.SetLayoutModeForTest(1);
                Console.WriteLine("single: width=" + f.Width + " min=" + f.MinimumSize.Width);
                SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-single.png"));
                f.Width = 100;
                Application.DoEvents();
                Console.WriteLine("single-clamped: width=" + f.Width);
                SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-single-min.png"));
                f.SetLayoutModeForTest(0);
                Console.WriteLine("back: width=" + f.Width + " min=" + f.MinimumSize.Width);
                SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-back.png"));
                Console.WriteLine("delete-enabled(desktop)=" + f.DeleteEnabledForTest);
                if (f.ProfileCountForTest > 2)
                {
                    f.SelectProfileForTest(2);
                    Console.WriteLine("delete-enabled(process)=" + f.DeleteEnabledForTest);
                }
                f.SelectProfileForTest(0);
                Console.WriteLine("desktop-A-enabled=" + f.MappingFieldEnabledForTest("A")
                    + " before=" + f.MappingTextForTest("A"));
                f.SetMappingTextForTest("A", "F13");
                Console.WriteLine("desktop-A after-edit: ui=" + f.MappingTextForTest("A")
                    + " disk=" + f.SavedDesktopAForTest());
                Console.WriteLine("stick-roles(desktop)=" + f.StickRolesForTest());
                f.SetCaptureModeForTest(true);
                Console.WriteLine("mouse-hook-on=" + f.MouseHookInstalledForTest);
                f.SetCaptureModeForTest(false);
                Console.WriteLine("mouse-hook-off=" + f.MouseHookInstalledForTest);
                f.ScrollConfigToBottomForTest();
                SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-stick-settings.png"));
                f.SetWheelStickForTest(2);
                Console.WriteLine("wheel-saved(desktop)=" + f.SavedWheelForTest());
                Console.WriteLine("autostart(before)=" + f.AutostartEnabledForTest);
                f.SetAutostartForTest(true);
                Console.WriteLine("autostart(enabled)=" + f.AutostartEnabledForTest);
                f.SetAutostartForTest(false);
                Console.WriteLine("autostart(disabled)=" + f.AutostartEnabledForTest
                    + " error='" + f.AutostartErrorForTest + "'");
                Console.WriteLine("pad-status=" + f.PadStatusTextForTest);
                Console.WriteLine("dpad-DDown-enabled(base)=" + f.DpadFieldEnabledForTest("DDown"));
                f.SetDpadMoveForTest(true);
                Console.WriteLine("dpad-DDown-enabled(dpad-move)=" + f.DpadFieldEnabledForTest("DDown"));
                f.SetDpadMoveForTest(false);
                Console.WriteLine("dpad-DDown-enabled(restored)=" + f.DpadFieldEnabledForTest("DDown"));
                Console.WriteLine("pause-light(running)=" + f.PauseLightForTest);
                Console.WriteLine("button-rows=" + f.ButtonRowNamesForTest);
                f.SetPausedForTest(true);
                Console.WriteLine("pause-light(paused)=" + f.PauseLightForTest + " checked=" + f.PauseCheckedForTest);
                SaveShot(f, Path.Combine(Directory.GetCurrentDirectory(), "layout-paused.png"));
                f.SetPausedForTest(false);
            }
        }

        private static void Mode_dropdown_test(string[] args)
        {
            using (var f = new MainForm(false))
            {
                f.Show();
                Application.DoEvents();
                ForceForeground(f.Handle);
                System.Threading.Thread.Sleep(400);
                Application.DoEvents();
                f.SelectProfileForTest(0);
                KeyTextBox.TraceEnabled = true;
                var box = f.KeyBoxForTest("A");
                if (box == null) { Console.WriteLine("box=null"); return; }
                box.Focus();
                Console.WriteLine("box-focused=" + box.Focused + " form-active=" + (Form.ActiveForm == f));
                box.Text = "En";
                box.SelectionStart = box.Text.Length;
                Application.DoEvents();
                var lb = KeyTextBox.ListForTest;
                Console.WriteLine("visible=" + KeyTextBox.VisibleForTest + " items=" + lb.Items.Count
                    + " first=" + (lb.Items.Count > 0 ? lb.Items[0].ToString() : "-"));
                if (lb.Items.Count > 0)
                {
                    int x = 6, y = Math.Max(4, lb.ItemHeight / 2);
                    IntPtr lp = (IntPtr)((y << 16) | (x & 0xFFFF));
                    SendMessage(lb.Handle, 0x0201, (IntPtr)1, lp);
                    Application.DoEvents();
                    Console.WriteLine("after-down: visible=" + KeyTextBox.VisibleForTest + " text='" + box.Text + "'");
                    SendMessage(lb.Handle, 0x0202, IntPtr.Zero, lp);
                    Application.DoEvents();
                    Console.WriteLine("after-up: visible=" + KeyTextBox.VisibleForTest
                        + " text='" + box.Text + "' box-focused=" + box.Focused
                        + " list-focused=" + lb.Focused);
                }

                // 第二轮：走真实鼠标事件（SetCursorPos + mouse_event），连激活/聚焦整条链一起验
                box.Focus();
                box.Text = "En";
                box.SelectionStart = box.Text.Length;
                Application.DoEvents();
                Console.WriteLine("real: visible=" + KeyTextBox.VisibleForTest + " text='" + box.Text + "'");
                if (KeyTextBox.VisibleForTest && lb.Items.Count > 0)
                {
                    var r = lb.GetItemRectangle(0);
                    var sp = lb.PointToScreen(new System.Drawing.Point(5, r.Top + Math.Max(2, r.Height / 2)));
                    SetCursorPos(sp.X, sp.Y);
                    var ck = new POINT();
                    GetCursorPos(out ck);
                    if (ck.X != sp.X || ck.Y != sp.Y)
                    {
                        // 受限/低完整性下 SetCursorPos 会被吞掉，这时绝不能乱发鼠标事件，
                        // 否则点到的是光标真实所在位置的别的窗口
                        Console.WriteLine("real: skipped (SetCursorPos blocked, cursor=" + ck.X + "," + ck.Y + ")");
                    }
                    else
                    {
                        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);   // LEFTDOWN
                        System.Threading.Thread.Sleep(80);
                        Application.DoEvents();
                        Console.WriteLine("real-down: visible=" + KeyTextBox.VisibleForTest + " text='" + box.Text + "'");
                        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);   // LEFTUP
                        System.Threading.Thread.Sleep(150);
                        Application.DoEvents();
                        Console.WriteLine("real-up: visible=" + KeyTextBox.VisibleForTest
                            + " text='" + box.Text + "' box-focused=" + box.Focused);
                    }
                }

                // 第三轮：点界面空白处应当收起（走消息队列，能经过 IMessageFilter）
                box.Focus();
                box.Text = "En";
                box.SelectionStart = box.Text.Length;
                Application.DoEvents();
                bool shownBefore = KeyTextBox.VisibleForTest;
                IntPtr bg = (IntPtr)((300 << 16) | 300);
                PostMessage(f.Handle, 0x0201, (IntPtr)1, bg);
                Application.DoEvents();
                System.Threading.Thread.Sleep(50);
                Application.DoEvents();
                Console.WriteLine("click-away: before=" + shownBefore + " after=" + KeyTextBox.VisibleForTest);

                // 第四轮：整框模板（[seq]Alt+Tab）点选后应当整框替换
                box.Focus();
                box.Text = "Alt+Ta";
                box.SelectionStart = box.Text.Length;
                Application.DoEvents();
                int tplIndex = -1;
                for (int i = 0; i < lb.Items.Count; i++)
                    if (lb.Items[i].ToString().IndexOf("[seq]", StringComparison.Ordinal) >= 0) { tplIndex = i; break; }
                Console.WriteLine("template: visible=" + KeyTextBox.VisibleForTest + " items=" + lb.Items.Count
                    + " index=" + tplIndex);
                if (KeyTextBox.VisibleForTest && tplIndex >= 0)
                {
                    var r2 = lb.GetItemRectangle(tplIndex);
                    int yy = r2.Top + Math.Max(2, r2.Height / 2);
                    IntPtr lp2 = (IntPtr)((yy << 16) | (6 & 0xFFFF));
                    SendMessage(lb.Handle, 0x0201, (IntPtr)1, lp2);
                    Application.DoEvents();
                    SendMessage(lb.Handle, 0x0202, IntPtr.Zero, lp2);
                    Application.DoEvents();
                    Console.WriteLine("template-result: text='" + box.Text + "' visible=" + KeyTextBox.VisibleForTest);
                }

                // 第五轮：捕获模式下，空框按退格 → 不直接填值，弹「Backspace」候选
                f.SetCaptureModeForTest(true);
                box.Focus();
                box.Text = "";
                Application.DoEvents();
                SendMessage(box.Handle, 0x0100 /*WM_KEYDOWN*/, (IntPtr)0x08 /*VK_BACK*/, IntPtr.Zero);
                Application.DoEvents();
                Console.WriteLine("backspace-capture: visible=" + KeyTextBox.VisibleForTest
                    + " items=" + lb.Items.Count + " first=" + (lb.Items.Count > 0 ? lb.Items[0].ToString() : "-")
                    + " text='" + box.Text + "'");
                if (KeyTextBox.VisibleForTest && lb.Items.Count > 0)
                {
                    IntPtr lp3 = (IntPtr)((Math.Max(4, lb.ItemHeight / 2) << 16) | (6 & 0xFFFF));
                    SendMessage(lb.Handle, 0x0201, (IntPtr)1, lp3);
                    Application.DoEvents();
                    SendMessage(lb.Handle, 0x0202, IntPtr.Zero, lp3);
                    Application.DoEvents();
                    Console.WriteLine("backspace-pick: text='" + box.Text + "' visible=" + KeyTextBox.VisibleForTest);
                }
                f.SetCaptureModeForTest(false);

                // 第六轮：✋ 单独捕获（只填这一框，失焦后按钮弹起）
                Console.WriteLine("capture-buttons=" + f.CaptureButtonCountForTest + " boxes=" + f.BoxCountForTest);
                var boxB = f.KeyBoxForTest("B");
                f.ClickCaptureButtonForTest("B");
                Console.WriteLine("after-click-B: " + f.CaptureStateForTest());
                SendMessage(boxB.Handle, 0x0100 /*WM_KEYDOWN*/, (IntPtr)'Z', IntPtr.Zero);
                SendMessage(boxB.Handle, 0x0101 /*WM_KEYUP*/, (IntPtr)'Z', IntPtr.Zero);
                Application.DoEvents();
                Console.WriteLine("captured-B: text='" + boxB.Text + "' " + f.CaptureStateForTest());

                // 第七轮：全局「捕获一个」：按一个键，松开后跳到下一个框
                f.SetCaptureModeForTest(true);
                var boxA2 = f.KeyBoxForTest("A");
                boxA2.Focus();
                Application.DoEvents();
                SendMessage(boxA2.Handle, 0x0100, (IntPtr)'Q', IntPtr.Zero);
                SendMessage(boxA2.Handle, 0x0101, (IntPtr)'Q', IntPtr.Zero);
                Application.DoEvents();
                Console.WriteLine("capture-one: A='" + boxA2.Text + "' B='" + boxB.Text + "' " + f.CaptureStateForTest());
                f.SetCaptureModeForTest(false);
            }
        }

        private static void Mode_tray(string[] args)
        {
            RunApp(SettingsStore.Load(SettingsStore.DefaultFile()), false, true);
        }

        private static void Mode_windows_test(string[] args)
        {
            var ws = WindowTools.GetWindows();
            Console.WriteLine("windows=" + ws.Count);
            for (int i = 0; i < ws.Count && i < 10; i++)
                Console.WriteLine("  [" + i + "] " + ws[i].Process + " | " + ws[i].Title);
            // Ini 新字段（sidecar 也要吃到）：WindowTitle / MatchMode / NoInject / LeftStick / RightStick
            string iniDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mycontrollercompanion-ini");
            System.IO.Directory.CreateDirectory(iniDir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(iniDir, "MyControllerCompanion.ini"),
                "ProcessName = game*\r\nWindowTitle = *Boss*\r\nMatchMode = Window\r\nNoInject = true\r\n" +
                "LeftStick = arrows\r\nRightStick = mouse\r\nA = Pass\r\n", System.Text.Encoding.UTF8);
            var iniP = Ini.Read(iniDir, s => { });
            Console.WriteLine("ini: mode=" + iniP.MatchMode + " title=" + iniP.WindowTitle
                + " noinject=" + iniP.NoInject + " roles=" + StickRoles.Of(iniP.Map, true) + "/" + StickRoles.Of(iniP.Map, false)
                + " A=" + iniP.Map.A);

            using (var dlg = new WindowPickerDialog())
            {
                Console.WriteLine("picker-items=" + dlg.ItemCountForTest);
                dlg.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(200);
                Application.DoEvents();
                using (var bmp = new System.Drawing.Bitmap(dlg.Width, dlg.Height))
                {
                    dlg.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, dlg.Width, dlg.Height));
                    bmp.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "window-picker.png"),
                        System.Drawing.Imaging.ImageFormat.Png);
                    Console.WriteLine("picker-shot=" + System.IO.Path.Combine(System.IO.Path.GetTempPath(), "window-picker.png"));
                    dlg.Close();
                }
            }
        }
    }
}
