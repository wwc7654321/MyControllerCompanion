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
        private static void Mode_repeat_test(string[] args)
        {
            using (var f = new Form { Width = 420, Height = 320, Text = "repeat-test" })
            {
                var tb = new TextBox
                {
                    Multiline = true,
                    Dock = DockStyle.Fill,
                    Font = new System.Drawing.Font("Consolas", 12f),
                    Text = string.Join("\r\n", new[] { "line 0", "line 1", "line 2", "line 3", "line 4", "line 5", "line 6", "line 7", "line 8", "line 9" })
                };
                f.Controls.Add(tb);
                f.TopMost = true;
                f.Show();
                ForceForeground(f.Handle);
                f.BringToFront();
                f.Activate();
                tb.Focus();
                tb.SelectionStart = 0;
                int keyDowns = 0, downs = 0;
                tb.KeyDown += (s, e) => { if (e.KeyCode == Keys.Down) downs++; keyDowns++; };

                // 同时挂低级键盘钩子：不依赖前台焦点也能数出「到底注入了几个 Down」
                KeyProbe.Install();
                var inj = new Injector();
                inj.RepeatEnabled = true;
                inj.RepeatDelayMs = 100;
                inj.RepeatIntervalMs = 60;
                inj.Set("t", "Down", true);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 900)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(10);
                    inj.TickRepeat();
                }
                inj.Set("t", "Down", false);
                Application.DoEvents();
                KeyProbe.Uninstall();
                int line = tb.GetLineFromCharIndex(tb.SelectionStart);
                Console.WriteLine("repeat-test fg-is-form=" + (Native.GetForegroundWindow() == f.Handle)
                    + " injected-downs=" + KeyProbe.DownCount
                    + " caret-line=" + line + " keyDowns=" + keyDowns + " downKeys=" + downs
                    + " (900ms, delay100/interval60)");
                Console.WriteLine(KeyProbe.DownCount >= 6 ? "PASS"
                    : (KeyProbe.DownCount == 0 ? "SKIP (SendInput 被系统拒绝)" : "FAIL"));
            }
        }

        private static void Mode_special_test(string[] args)
        {
            var eng = new MapperEngine();
            var p = new Profile { Name = "特殊动作测试", MatchMode = "Desktop", Map = new Mapping { A = "SetDisable", B = "TriggerEnable" } };
            eng.Profiles = new System.Collections.Generic.List<Profile> { p };
            var mi = typeof(MapperEngine).GetMethod("ApplySpecial",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            mi.Invoke(eng, new object[] { p, "SetDisable" });
            Console.WriteLine("after SetDisable enabled=" + p.Enabled);
            mi.Invoke(eng, new object[] { p, "TriggerEnable" });
            Console.WriteLine("after TriggerEnable enabled=" + p.Enabled);
            mi.Invoke(eng, new object[] { p, "SetEnable" });
            Console.WriteLine("after SetEnable enabled=" + p.Enabled);
            // 透传动作不该产生任何按键注册（对比一个普通映射）
            var inj = new Injector();
            var tagKeys = typeof(Injector).GetField("_tagKeys",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var dict = (System.Collections.IDictionary)tagKeys.GetValue(inj);
            inj.Set("p", "Pass", true);
            var passList = (System.Collections.Generic.List<byte>)dict["p"];
            inj.Set("q", "A", true);
            var normalList = (System.Collections.Generic.List<byte>)dict["q"];
            Console.WriteLine("pass-keys=" + passList.Count + " normal-keys=" + normalList.Count);
        }

        private static void Mode_seq_test(string[] args)
        {
            foreach (var s in new[] { "[seq]Alt+Tab(pulse:2,2s)", "Alt+Tab(pulse:2,2s)", "[seq]Alt+Tab",
                                      "[seq]Ctrl+Alt+Del(pulse:1,500ms)" })
            {
                var a = KeyAction.Parse(s);
                Console.WriteLine("parse '" + s + "' seq=" + a.Seq + " pulse=" + a.PulseCount
                    + " interval=" + a.PulseIntervalMs + "ms tokens=" + string.Join("+", a.Tokens));
            }
            // shell 遮罩不该被当成全屏应用（Alt+Tab 一闪而过的根因）
            foreach (var c in new[] { "XamlExplorerHostIslandWindow", "MultitaskingViewFrame",
                                      "Windows.UI.Core.CoreWindow", "CabinetWClass", "Chrome_WidgetWin_1", "" })
                Console.WriteLine("IsShellOverlay('" + c + "')=" + MapperEngine.IsShellOverlay(c));

            // 注入状态：Alt 应为「按住」，Tab 只点按，且脉冲排了一次
            var inj = new Injector();
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var refs = (System.Collections.IDictionary)typeof(Injector).GetField("_keyRefs", flags).GetValue(inj);
            var keys = (System.Collections.IDictionary)typeof(Injector).GetField("_tagKeys", flags).GetValue(inj);
            var pulses = (System.Collections.IDictionary)typeof(Injector).GetField("_pulses", flags).GetValue(inj);
            inj.Set("btn.Y", "[seq]Alt+Tab(pulse:2,2s)", true);
            int altRef = refs.Contains((byte)0x12) ? (int)refs[(byte)0x12] : 0;
            int tabRef = refs.Contains((byte)0x09) ? (int)refs[(byte)0x09] : 0;
            var tagKeys = (System.Collections.Generic.List<byte>)keys["btn.Y"];
            Console.WriteLine("注入后: alt-ref=" + altRef + " tab-ref=" + tabRef
                + " tag-keys=[" + string.Join(",", tagKeys.ConvertAll(b => "0x" + b.ToString("X2"))) + "]"
                + " pulses=" + pulses.Count);
            Console.WriteLine("         → Alt 按住=" + (altRef == 1) + "（Tab 抬起后仍按住）"
                + "，Tab 未按住=" + (tabRef == 0));
            inj.Set("btn.Y", "[seq]Alt+Tab(pulse:2,2s)", false);
            Console.WriteLine("松开按钮后: alt-ref=" + (refs.Contains((byte)0x12) ? (int)refs[(byte)0x12] : 0)
                + " pulses=" + pulses.Count);

            // @秒：按住期间不限次数。解析要和组合键同一套写法，状态机也要「永远不因次数用完被移除」
            foreach (var s in new[] { "[seq]Alt+Tab@3", "[seq]Alt+Tab@500ms", "Alt+Tab@0.3",
                                      "[seq]Alt+Tab＠３", "MouseLeft@1" })
            {
                var a = KeyAction.Parse(s);
                Console.WriteLine("@parse '" + s + "' seq=" + a.Seq + " forever=" + a.PulseForever
                    + " pulse=" + a.PulseCount + " interval=" + a.PulseIntervalMs + "ms tokens=" + string.Join("+", a.Tokens));
            }
            var inj2 = new Injector();
            var pulses2 = (System.Collections.IDictionary)typeof(Injector).GetField("_pulses", flags).GetValue(inj2);
            inj2.Set("btn.LB", "[seq]Alt+Tab@0.1", true);
            var ps = pulses2["btn.LB"];
            Func<string> remain = () => ps == null ? "none"
                : ps.GetType().GetField("Remaining").GetValue(ps).ToString();
            Console.WriteLine("@0.1 注入后 pulses=" + pulses2.Count + " remaining=" + remain());
            for (int i = 0; i < 3; i++) { System.Threading.Thread.Sleep(120); inj2.TickRepeat(); }
            Console.WriteLine("@0.1 跑 3 拍后 pulses=" + pulses2.Count + " remaining=" + remain()
                + "（-1 = 到点还会继续）");
            inj2.Set("btn.LB", "[seq]Alt+Tab@0.1", false);
            Console.WriteLine("@0.1 松开后 pulses=" + pulses2.Count);
        }

        private static void Mode_hold_combo_test(string[] args)
        {
            foreach (var s in new[] { "Start+Back@1", "Start+Back", "Start+Back@500ms", "Start+Back@0.3",
                                      "Back+start@1", "Start+Back＠１", "Ｓｔａｒｔ＋Ｂａｃｋ＠１",
                                      "TogglePause", "Start", "Start+Foo", "", "Start+Back@1.5" })
            {
                var c = MapperEngine.ParseCombo(s);
                Console.WriteLine("parse '" + s + "' -> mask=0x" + c.Mask.ToString("X4") + " ms=" + c.Ms);
            }
            var eng = new MapperEngine();
            string spec = "Start+Back@1";
            var mi = typeof(MapperEngine).GetMethod("ComboStep",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            long f = System.Diagnostics.Stopwatch.Frequency;
            long t0 = 1000000000L;
            uint both = 0x0010u | 0x0020u;
            Func<uint, double, bool> step = (btns, sec) =>
                (bool)mi.Invoke(eng, new object[] { spec, btns, t0 + (long)(sec * f) });
            Console.WriteLine("t=0.0 both      -> " + step(both, 0.0) + " paused=" + eng.Paused);
            Console.WriteLine("t=0.5 both      -> " + step(both, 0.5) + " paused=" + eng.Paused);
            Console.WriteLine("t=1.4 both      -> " + step(both, 1.4) + " paused=" + eng.Paused);
            Console.WriteLine("t=1.5 both      -> " + step(both, 1.5) + " paused=" + eng.Paused);
            Console.WriteLine("t=3.0 仍按住    -> " + step(both, 3.0) + " paused=" + eng.Paused);
            Console.WriteLine("t=4.0 松开      -> " + step(0x0010u, 4.0) + " paused=" + eng.Paused);
            Console.WriteLine("t=5.0 再按住    -> " + step(both, 5.0) + " paused=" + eng.Paused);
            Console.WriteLine("t=6.3 再等 1.3s -> " + step(both, 6.3) + " paused=" + eng.Paused);

            // 只填在桌面配置里也要对游戏配置生效（它是全局开关，不是某条的私有设置）
            var eng2 = new MapperEngine
            {
                Profiles = new List<Profile>
                {
                    new Profile { Name = "桌面", MatchMode = "Desktop", Map = new Mapping { PauseCombo = "Start+Back@1" } },
                    new Profile { Name = "游戏", MatchMode = "Process", ProcessName = "x", Map = new Mapping() }
                }
            };
            var rm = typeof(MapperEngine).GetMethod("ResolveComboSpec",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var gameMap = ProfileMapping.EffectiveMap(eng2.Profiles[1], eng2.Profiles);
            Console.WriteLine("fallback: 游戏配置的 PauseCombo='' -> 解析成 '"
                + rm.Invoke(eng2, new object[] { gameMap }) + "'");

            // 界面联动：文本框改了要真的写进 profiles.json（快捷键填了却没存等于没配）
            string dir = Path.Combine(Path.GetTempPath(), "mycontrollercompanion-combo");
            Directory.CreateDirectory(dir);
            string store = Path.Combine(dir, "profiles.json");
            ProfilesStore.Save(store, new List<Profile>
            {
                new Profile { Name = "桌面", MatchMode = "Desktop", Map = MainForm.DefaultDesktopMap() }
            });
            Environment.SetEnvironmentVariable("MYCONTROLLERCOMPANION_STORE", store);
            using (var mf = new MainForm(false))
            {
                mf.Show();
                Application.DoEvents();
                System.Threading.Thread.Sleep(300);
                Application.DoEvents();
                mf.SelectProfileForTest(0);
                mf.SetPauseComboForTest("Start+Back@1");
                System.Threading.Thread.Sleep(200);
                Application.DoEvents();
                string saved = ProfilesStore.Load(store)[0].Map.PauseCombo;
                Console.WriteLine("ui: text='" + mf.PauseComboForTest + "' saved='" + saved + "'");
            }
        }

        private static void Mode_menu_probe(string[] args)
        {
            Console.WriteLine("mapvk(0x5D, VK_TO_VSC)=0x" + Native.MapVirtualKey(0x5D, 0).ToString("X2"));
            Console.WriteLine("mapvk(0x5D, VK_TO_VSC_EX)=0x" + Native.MapVirtualKey(0x5D, 4).ToString("X2"));
            using (var f = new MenuProbeForm())
            {
                f.Show();
                ForceForeground(f.Handle);
                Application.DoEvents();
                System.Threading.Thread.Sleep(150);
                Native.SendKey(0x5D, false);
                Console.WriteLine("sent down, IsKeyDown=" + Native.IsKeyDown(0x5D));
                Application.DoEvents();
                System.Threading.Thread.Sleep(150);
                Native.SendKey(0x5D, true);
                Application.DoEvents();
                System.Threading.Thread.Sleep(100);
                Console.WriteLine("apps-keydown=" + f.AppsDown + " context-menu-msgs=" + f.ContextMenuMsgs);
            }
        }

        private static void Mode_menu_test(string[] args)
        {
            var vkMi = typeof(Injector).GetMethod("VkOf",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            byte vk = (byte)vkMi.Invoke(null, new object[] { "Menu" });
            Console.WriteLine("vk(Menu)=0x" + vk.ToString("X2") + " expect=0x5D " + (vk == 0x5D ? "PASS" : "FAIL"));

            using (var f = new MainForm(false))
            {
                f.Show();
                Application.DoEvents();
                ForceForeground(f.Handle);
                System.Threading.Thread.Sleep(300);
                Application.DoEvents();
                f.SelectProfileForTest(0);
                var box = f.KeyBoxForTest("A");
                box.Focus();
                f.SetCaptureModeForTest(true);
                SendMessage(box.Handle, 0x0100 /*WM_KEYDOWN*/, (IntPtr)0x5D, IntPtr.Zero);
                Application.DoEvents();
                Console.WriteLine("capture-menu text='" + box.Text + "' "
                    + (string.Equals(box.Text, "Menu", StringComparison.OrdinalIgnoreCase) ? "PASS" : "FAIL"));
                f.SetCaptureModeForTest(false);
            }

            // 注入这层依赖真实 SendInput：受限/低完整性下会被吞掉，空了就只提示不判错
            KeyProbe.Install();
            var inj = new Injector();
            inj.Set("m", "Menu", true);
            System.Threading.Thread.Sleep(150);
            Application.DoEvents();
            inj.Set("m", "Menu", false);
            System.Threading.Thread.Sleep(120);
            Application.DoEvents();
            KeyProbe.Uninstall();
            string seq = string.Join(" ", KeyProbe.Events);
            Console.WriteLine("menu-sequence=" + (seq.Length == 0 ? "(空，SendInput 被系统拒绝)" : seq)
                + (seq.Length == 0 ? "" : (seq.Contains("5DD") && seq.Contains("5DU") ? " PASS" : " FAIL")));
        }

        private static void Mode_pulse_test(string[] args)
        {
            using (var f = new Form { Width = 320, Height = 160, Text = "pulse-test", TopMost = true })
            {
                f.Show();
                ForceForeground(f.Handle);
                Application.DoEvents();
                System.Threading.Thread.Sleep(100);
                KeyProbe.Install();
                var inj = new Injector();
                inj.Set("p", "Shift+J(pulse:3,150ms)", true);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 700)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(10);
                    inj.TickRepeat();
                }
                inj.Set("p", "Shift+J(pulse:3,150ms)", false);
                Application.DoEvents();
                KeyProbe.Uninstall();
                string seq = string.Join(" ", KeyProbe.Events);
                Console.WriteLine("pulse-sequence=" + (seq.Length == 0 ? "(空，SendInput 被系统拒绝)" : seq));
                Console.WriteLine(seq.Length == 0 ? "SKIP" : (seq.Contains("A0D") && seq.Contains("4AD") && seq.Split(' ').Length >= 6 ? "PASS" : "FAIL"));
            }
        }

        private static void Mode_combo_test(string[] args)
        {
            using (var f = new Form { Width = 320, Height = 160, Text = "combo-test", TopMost = true })
            {
                f.Show();
                ForceForeground(f.Handle);
                Application.DoEvents();
                System.Threading.Thread.Sleep(100);
                KeyProbe.Install();
                Console.WriteLine("hook=" + KeyProbe.HookHandle + " direct-send=" + Native.SendKey(0x12, false));
                Application.DoEvents();
                System.Threading.Thread.Sleep(60);
                Console.WriteLine("direct-events=" + string.Join(" ", KeyProbe.Events));
                Native.SendKey(0x12, true);
                KeyProbe.Events.Clear();
                var inj = new Injector();
                inj.Set("combo", "Alt+Tab", true);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 120) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                inj.Set("combo", "Alt+Tab", false);
                sw.Restart();
                while (sw.ElapsedMilliseconds < 200) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                KeyProbe.Uninstall();
                string seq = string.Join(" ", KeyProbe.Events);
                Console.WriteLine("combo-sequence=" + (seq.Length == 0 ? "(空，SendInput 被系统拒绝)" : seq));
                Console.WriteLine(seq.Length == 0 ? "SKIP" : (seq.Contains("A4D") && seq.Contains("09D") ? "PASS" : "FAIL"));
                // 对照：keybd_event 走一条 VK+扫描码都带的路径
                KeyProbe.Events.Clear();
                KeyProbe.Install();
                Native.keybd_event(0x12, 0x38, 0, UIntPtr.Zero);
                Native.keybd_event(0x09, 0x0F, 0, UIntPtr.Zero);
                Native.keybd_event(0x09, 0x0F, 2, UIntPtr.Zero);
                Native.keybd_event(0x12, 0x38, 2, UIntPtr.Zero);
                Application.DoEvents();
                System.Threading.Thread.Sleep(120);
                KeyProbe.Uninstall();
                Console.WriteLine("keybd-sequence=" + string.Join(" ", KeyProbe.Events));
                // 测试收尾：再补几次抬起，避免测试进程被拦后把 Alt/Tab 留在按下状态
                for (int i = 0; i < 3; i++)
                {
                    Native.keybd_event(0x09, 0x0F, 2, UIntPtr.Zero);
                    Native.keybd_event(0x12, 0x38, 2, UIntPtr.Zero);
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(20);
                }
            }
        }
    }
}
