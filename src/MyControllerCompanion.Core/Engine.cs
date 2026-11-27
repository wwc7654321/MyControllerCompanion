using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace MyControllerCompanion.Core
{
    // 按键注入器：按「来源标签」计引用，避免共用键互相抵消。
    // 以前 X=J、B=J+K 时，B 每帧的「松开」会把 X 正按着的 J 一起松开，J 就在 up/down 之间抖，
    // 游戏采样不到稳定按下（表现就是手柄没反应）。现在同一个键被多个按钮共用时，
    // 只有最后一个引用释放才真的 keyup。
    public sealed class Injector
    {
        private readonly bool[] _down = new bool[256];
        private readonly bool[] _mouseDown = new bool[5]; // 0 left, 1 right, 2 middle, 3 X1, 4 X2
        private readonly Dictionary<byte, int> _keyRefs = new Dictionary<byte, int>();
        private readonly Dictionary<int, int> _mouseRefs = new Dictionary<int, int>();
        private readonly Dictionary<string, bool> _tagState = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<byte>> _tagKeys = new Dictionary<string, List<byte>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<int>> _tagMouse = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        // 长按重复：按键持续按住时按系统键盘节奏补发 keydown（SendInput 只发一次，不会自己重复）
        private readonly Dictionary<byte, long> _repeatDue = new Dictionary<byte, long>();
        private sealed class PulseState { public byte Vk; public int Remaining; public int Interval; public long Next; }
        private readonly Dictionary<string, PulseState> _pulses = new Dictionary<string, PulseState>(StringComparer.OrdinalIgnoreCase);
        private readonly List<KeyValuePair<byte, long>> _pendingUps = new List<KeyValuePair<byte, long>>();
        private bool _repeatEnabled = true;
        private int _repeatDelayMs = 500;
        private int _repeatIntervalMs = 33;

        public bool RepeatEnabled
        {
            get => _repeatEnabled;
            set
            {
                _repeatEnabled = value;
                if (!value) _repeatDue.Clear();
            }
        }
        public int RepeatDelayMs { get => _repeatDelayMs; set => _repeatDelayMs = Math.Max(50, value); }
        public int RepeatIntervalMs { get => _repeatIntervalMs; set => _repeatIntervalMs = Math.Max(5, value); }

        private static long MsToTicks(int ms) => ms * Stopwatch.Frequency / 1000;

        private const byte VK_ESC = 0x1B, VK_SHIFT = 0x10, VK_SPACE = 0x20, VK_TAB = 0x09;
        private const byte VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;

        private static readonly char[] Sep = new[] { '+', '&' };

        // 诊断用：每次真正按下/松开一个键都记一行，确认「引擎收到了手柄」还是「注入没发出去」
        public Action<string> Log;

        private static byte VkOf(string action)
        {
            var a = (action ?? "").Trim().ToUpperInvariant();
            switch (a)
            {
                case "ESC":
                case "ESCAPE": return VK_ESC;
                case "SHIFT": return VK_SHIFT;
                case "LSHIFT":
                case "LEFT": return VK_LSHIFT;
                case "RSHIFT":
                case "RIGHTSHIFT": return VK_RSHIFT;
                case "SPACE": return VK_SPACE;
                case "TAB": return VK_TAB;
                case "ENTER": return 0x0D;
                case "CTRL": return 0x11;
                case "ALT": return 0x12;
                case "BACKSPACE": return 0x08;
                // 方向键；「LEFT」已历史映射为左 Shift，这里用 UP/DOWN/ARROW* 名称补方向键
                case "UP":
                case "ARROWUP": return 0x26;
                case "DOWN":
                case "ARROWDOWN": return 0x28;
                case "ARROWLEFT": return 0x25;
                case "ARROWRIGHT": return 0x27;
                // 键盘右侧的「菜单键」（右键菜单），有些键盘叫 Application
                case "MENU":
                case "APPS":
                case "CONTEXTMENU": return 0x5D;
                case "NUMLOCK": return 0x90;
                case "NUMDIV": return 0x6F;
                case "NUMMUL": return 0x6A;
                case "NUMSUB": return 0x6D;
                case "NUMADD": return 0x6B;
                case "NUMENTER": return 0x0D;
                case "NUMDOT": return 0x6E;
                case "NUM0": return 0x60;
                case "NUM1": return 0x61;
                case "NUM2": return 0x62;
                case "NUM3": return 0x63;
                case "NUM4": return 0x64;
                case "NUM5": return 0x65;
                case "NUM6": return 0x66;
                case "NUM7": return 0x67;
                case "NUM8": return 0x68;
                case "NUM9": return 0x69;
            }
            if (a.Length == 1)
            {
                char ch = a[0];
                if (ch >= 'A' && ch <= 'Z') return (byte)ch;
                if (ch >= '0' && ch <= '9') return (byte)ch;
            }
            return 0;
        }

        private void SetKey(byte vk, bool want)
        {
            if (_down[vk] == want) return;
            _down[vk] = want;
            if (!want) _repeatDue.Remove(vk);
            bool ok = Native.SendKey(vk, !want);   // up = !want
            if (!ok) Log?.Invoke("sendinput rejected -> keybd_event vk=0x" + vk.ToString("X2"));
            // 回读按键状态：verify=down 说明键真的按下去了（游戏不认就是游戏的问题）；
            // verify=notdown 说明在系统层就被丢了（UIPI/前台变化），改映射没用。
            if (want)
                Log?.Invoke("inject key down vk=0x" + vk.ToString("X2")
                    + " verify=" + (Native.IsKeyDown(vk) ? "down" : "notdown"));
            else
                Log?.Invoke("inject key up vk=0x" + vk.ToString("X2"));
        }

        private void SetMouse(int which, bool want)
        {
            if (which < 0 || which >= _mouseDown.Length) return;
            if (_mouseDown[which] == want) return;
            _mouseDown[which] = want;
            if (which == 0) Native.mouse_event(want ? Native.MOUSEEVENTF_LEFTDOWN : Native.MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
            else if (which == 1) Native.mouse_event(want ? Native.MOUSEEVENTF_RIGHTDOWN : Native.MOUSEEVENTF_RIGHTUP, 0, 0, 0, UIntPtr.Zero);
            else if (which == 2) Native.mouse_event(want ? Native.MOUSEEVENTF_MIDDLEDOWN : Native.MOUSEEVENTF_MIDDLEUP, 0, 0, 0, UIntPtr.Zero);
            else
            {
                uint button = which == 3 ? 1u : 2u;   // XBUTTON1 / XBUTTON2
                Native.mouse_event(want ? Native.MOUSEEVENTF_XDOWN : Native.MOUSEEVENTF_XUP, 0, 0, button, UIntPtr.Zero);
            }
            Log?.Invoke("inject mouse " + (which == 0 ? "left" : which == 1 ? "right" : which == 2 ? "middle" : "x" + which) + (want ? " down" : " up"));
        }

        private void RefKey(byte vk, bool want)
        {
            int c;
            _keyRefs.TryGetValue(vk, out c);
            c += want ? 1 : -1;
            if (c < 0) c = 0;
            _keyRefs[vk] = c;
            SetKey(vk, c > 0);
        }

        private void RefMouse(int which, bool want)
        {
            int c;
            _mouseRefs.TryGetValue(which, out c);
            c += want ? 1 : -1;
            if (c < 0) c = 0;
            _mouseRefs[which] = c;
            SetMouse(which, c > 0);
        }

        private List<byte> KeysOf(string tag)
        {
            List<byte> l;
            if (!_tagKeys.TryGetValue(tag, out l)) { l = new List<byte>(); _tagKeys[tag] = l; }
            return l;
        }

        private List<int> MiceOf(string tag)
        {
            List<int> l;
            if (!_tagMouse.TryGetValue(tag, out l)) { l = new List<int>(); _tagMouse[tag] = l; }
            return l;
        }

        // 先把这个来源上一帧占用的键/鼠标还回去，再按本帧的要求重新占用
        // 组合键要逆序释放：Alt+Tab 必须先松 Tab 再松 Alt，否则系统视为取消的组合键（Alt+Tab 不切换）
        private void ClearTag(string tag)
        {
            _pulses.Remove(tag);
            var keys = KeysOf(tag);
            for (int i = keys.Count - 1; i >= 0; i--) RefKey(keys[i], false);
            keys.Clear();
            var mice = MiceOf(tag);
            foreach (var m in mice) RefMouse(m, false);
            mice.Clear();
        }

        // 按钮动作：spec 支持组合键、[seq] 顺序前缀、末尾 (pulse:N,间隔)；pulse:0=长按连发
        public void Set(string tag, string spec, bool want)
        {
            bool prev;
            _tagState.TryGetValue(tag, out prev);
            if (prev == want) return;
            _tagState[tag] = want;
            ClearTag(tag);
            if (!want || string.IsNullOrEmpty(spec)) return;
            // 显式透传：不注入，手柄信号原样留给游戏
            if (KeyAction.IsPass(spec)) return;

            var act = KeyAction.Parse(spec);
            if (act.Tokens.Count == 0) return;

            bool tapLast = act.PulseCount > 0 || (act.Seq && !act.HasPulse && act.Tokens.Count > 1);
            int holdCount = tapLast ? act.Tokens.Count - 1 : act.Tokens.Count;
            for (int i = 0; i < holdCount; i++) HoldToken(tag, act.Tokens[i]);

            if (tapLast)
            {
                string last = act.Tokens[act.Tokens.Count - 1];
                byte vk = VkOf(last);
                if (vk != 0)
                {
                    Tap(vk);
                    if (act.PulseCount > 0)
                        _pulses[tag] = new PulseState
                        {
                            Vk = vk,
                            Remaining = act.PulseCount - 1,
                            Interval = act.PulseIntervalMs,
                            Next = Stopwatch.GetTimestamp() + MsToTicks(act.PulseIntervalMs)
                        };
                }
                else HoldToken(tag, last);
                return;
            }

            for (int i = holdCount; i < act.Tokens.Count; i++) HoldToken(tag, act.Tokens[i]);
            // pulse:0：最后一个键长按连发（其余键保持按住）
            if (act.PulseCount == 0)
            {
                byte vk = VkOf(act.Tokens[act.Tokens.Count - 1]);
                if (vk != 0) _repeatDue[vk] = Stopwatch.GetTimestamp() + MsToTicks(_repeatDelayMs);
            }
        }

        private void HoldToken(string tag, string token)
        {
            string a = (token ?? "").Trim();
            if (a.Length == 0 || a.Equals("None", StringComparison.OrdinalIgnoreCase)) return;
            if (a.Equals("MouseLeft", StringComparison.OrdinalIgnoreCase)) { RefMouse(0, true); MiceOf(tag).Add(0); return; }
            if (a.Equals("MouseRight", StringComparison.OrdinalIgnoreCase)) { RefMouse(1, true); MiceOf(tag).Add(1); return; }
            if (a.Equals("MouseMiddle", StringComparison.OrdinalIgnoreCase)
                || a.Equals("MouseMid", StringComparison.OrdinalIgnoreCase)
                || a.Equals("MMB", StringComparison.OrdinalIgnoreCase)) { RefMouse(2, true); MiceOf(tag).Add(2); return; }
            if (a.Equals("MouseX1", StringComparison.OrdinalIgnoreCase)
                || a.Equals("MouseBack", StringComparison.OrdinalIgnoreCase)
                || a.Equals("X1", StringComparison.OrdinalIgnoreCase)) { RefMouse(3, true); MiceOf(tag).Add(3); return; }
            if (a.Equals("MouseX2", StringComparison.OrdinalIgnoreCase)
                || a.Equals("MouseForward", StringComparison.OrdinalIgnoreCase)
                || a.Equals("X2", StringComparison.OrdinalIgnoreCase)) { RefMouse(4, true); MiceOf(tag).Add(4); return; }
            if (a.Equals("WheelUp", StringComparison.OrdinalIgnoreCase)) { Native.mouse_event(Native.MOUSEEVENTF_WHEEL, 0, 0, 120, UIntPtr.Zero); return; }
            if (a.Equals("WheelDown", StringComparison.OrdinalIgnoreCase)) { Native.mouse_event(Native.MOUSEEVENTF_WHEEL, 0, 0, unchecked((uint)-120), UIntPtr.Zero); return; }
            byte vk = VkOf(a);
            if (vk == 0) { Log?.Invoke("unknown action: " + a); return; }
            RefKey(vk, true);
            KeysOf(tag).Add(vk);
        }

        // 移动键这类直接给虚拟键的场景
        public void SetVk(string tag, byte vk, bool want)
        {
            bool prev;
            _tagState.TryGetValue(tag, out prev);
            if (prev == want) return;
            _tagState[tag] = want;
            ClearTag(tag);
            if (want)
            {
                RefKey(vk, true);
                KeysOf(tag).Add(vk);
                // 移动键保持按住：按方向键/字母键的长按语义重复（菜单里能连续移动）
                _repeatDue[vk] = Stopwatch.GetTimestamp() + MsToTicks(_repeatDelayMs);
            }
        }

        private void Tap(byte vk)
        {
            Native.SendKey(vk, false);
            _pendingUps.Add(new KeyValuePair<byte, long>(vk, Stopwatch.GetTimestamp() + MsToTicks(25)));
            Log?.Invoke("pulse tap vk=0x" + vk.ToString("X2"));
        }

        // 每帧调用：到点的持续按键补发一次 keydown，模拟系统键盘长按重复
        public void TickRepeat()
        {
            long now = Stopwatch.GetTimestamp();
            // 点按（pulse:N）：按下后约 25ms 补抬起
            for (int i = _pendingUps.Count - 1; i >= 0; i--)
            {
                if (now < _pendingUps[i].Value) continue;
                Native.SendKey(_pendingUps[i].Key, true);
                _pendingUps.RemoveAt(i);
            }
            // pulse:N：按住期间按间隔点按最后一个键
            if (_pulses.Count > 0)
            {
                List<string> done = null;
                foreach (var kv in _pulses)
                {
                    if (now < kv.Value.Next) continue;
                    if (!_tagState.TryGetValue(kv.Key, out bool pressed) || !pressed) { (done ??= new List<string>()).Add(kv.Key); continue; }
                    Tap(kv.Value.Vk);
                    kv.Value.Remaining--;
                    kv.Value.Next = now + MsToTicks(kv.Value.Interval);
                    if (kv.Value.Remaining <= 0) (done ??= new List<string>()).Add(kv.Key);
                }
                if (done != null) foreach (var t in done) _pulses.Remove(t);
            }
            if (_repeatDue.Count == 0) return;
            List<byte> due = null;
            foreach (var kv in _repeatDue)
            {
                if (now < kv.Value) continue;
                (due ??= new List<byte>()).Add(kv.Key);
            }
            if (due == null) return;
            foreach (var vk in due)
            {
                if (!_down[vk]) { _repeatDue.Remove(vk); continue; }
                Native.SendKey(vk, false);   // 只补 keydown，不改变按下状态
                long next = _repeatDue[vk] + MsToTicks(_repeatIntervalMs);
                if (next < now) next = now + MsToTicks(_repeatIntervalMs);
                _repeatDue[vk] = next;
            }
        }

        public void ReleaseAll()
        {
            bool any = false;
            foreach (var kv in _keyRefs) if (kv.Value > 0) { any = true; break; }
            if (any) Log?.Invoke("release all (was holding keys)");
            foreach (var vk in new List<byte>(_keyRefs.Keys)) { _keyRefs[vk] = 0; SetKey(vk, false); }
            _keyRefs.Clear();
            _mouseRefs.Clear();
            SetMouse(0, false);
            SetMouse(1, false);
            SetMouse(2, false);
            SetMouse(3, false);
            SetMouse(4, false);
            _tagState.Clear();
            _tagKeys.Clear();
            _tagMouse.Clear();
            _repeatDue.Clear();
            _pulses.Clear();
            _pendingUps.Clear();
            // 不要再无差别补发修饰键 keyup：Alt+Tab 切换配置会触发这里，
            // 把用户物理按住的 Alt 一起松掉，导致真实键盘无法「按住 Alt 点 Tab」。
        }
    }

    public sealed class MapperEngine
    {
        public volatile List<Profile> Profiles = new List<Profile>();
        public volatile bool Paused;
        public event Action<string> Log;
        // 手柄上按「暂停开关」改的是同一个 Paused，界面要跟着同步勾选框和红绿灯
        public event Action<bool> PausedChanged;

        public void TogglePause(string why = null)
        {
            SetPaused(!Paused, why);
        }

        // 唯一的暂停入口：顶栏勾选、托盘菜单、手柄按键都走这里，
        // 这样界面同步和屏幕提示只需要挂一个事件，不会漏掉某条路径。
        public void SetPaused(bool on, string why = null)
        {
            if (Paused == on) return;
            Paused = on;
            Emit("pause " + (Paused ? "on（全部映射停止注入）" : "off（恢复注入）")
                + (string.IsNullOrEmpty(why) ? "" : " via " + why));
            try { PausedChanged?.Invoke(Paused); } catch { }
        }

        public volatile bool PadConnected;
        public volatile string ForegroundProcess = "";
        public volatile string ActiveProfileName = "";
        // 标题栏显示用：不注入的配置也会给出名字（带「（不注入）」）；ActiveProfileName 只表示真正在注入的配置
        public volatile string ActiveDisplayName = "";

        private Thread _t;
        private readonly Injector _inj = new Injector();

        public Mapping EffectiveMap(Profile profile) => ProfileMapping.EffectiveMap(profile, Profiles);

        // 按钮特殊动作：不注入按键，而是切换本配置的启用状态
        public event Action<Profile, bool> ProfileEnabledChanged;
        private static readonly (string Name, uint Mask)[] SpecialButtons =
        {
            ("A", 0x1000), ("B", 0x2000), ("X", 0x4000), ("Y", 0x8000),
            ("LB", 0x0100), ("RB", 0x0200), ("Start", 0x0010), ("Back", 0x0020),
            ("L3", 0x0040), ("R3", 0x0080), ("Guide", 0x0400),
            ("DUp", 0x0001), ("DDown", 0x0002), ("DLeft", 0x0004), ("DRight", 0x0008),
        };
        private static readonly bool _guideSupported = XInputLib.HasGuideSupport;

        public static bool IsSpecialAction(string spec)
        {
            string a = (spec ?? "").Trim().ToLowerInvariant();
            return a == "setenable" || a == "setdisable" || a == "trigenable" || a == "toggleenable" || a == "triggerenable"
                || IsPauseToggleAction(a);
        }

        // 全局开关：按一下停掉所有映射注入，再按一下恢复（等于顶栏「全局暂停注入」）。
        // 暂停期间引擎仍然读手柄，所以这个按钮在暂停状态下也能把它按回来。
        public static bool IsPauseToggleAction(string spec)
        {
            string a = (spec ?? "").Trim().ToLowerInvariant();
            return a == "togglepause" || a == "pause" || a == "暂停" || a == "暂停开关";
        }

        private static bool IsReEnableAction(string spec)
        {
            string a = (spec ?? "").Trim().ToLowerInvariant();
            return a == "setenable" || a == "trigenable" || a == "toggleenable" || a == "triggerenable";
        }

        private static string InjectSpec(string spec) => IsSpecialAction(spec) ? "None" : spec;

        private void ApplySpecial(Profile p, string action)
        {
            if (p == null) return;
            string a = (action ?? "").Trim().ToLowerInvariant();
            bool on = p.Enabled;
            if (a == "setenable") on = true;
            else if (a == "setdisable") on = false;
            else on = !on; // TriggerEnable / ToggleEnable
            if (on == p.Enabled) return;
            p.Enabled = on;
            if (!on) _needReEnableWatch = HasReEnableAction(p.Map);
            Emit("special " + action + " -> " + p.Name + (on ? " 已启用" : " 已禁用（透传手柄）"));
            try { ProfileEnabledChanged?.Invoke(p, on); } catch { }
        }

        private void HandleSpecialButtons(Profile active, Mapping m, uint prev, uint now)
        {
            if (active == null || m == null) return;
            foreach (var b in SpecialButtons)
            {
                if ((now & b.Mask) == 0 || (prev & b.Mask) != 0) continue;
                string spec = m.GetButton(b.Name);
                if (IsPauseToggleAction(spec)) { TogglePause(b.Name); continue; }
                if (IsSpecialAction(spec)) ApplySpecial(active, spec);
            }
        }

        // 配置被禁用后引擎不再注入，但还要能用手柄按键重新启用：透传期间单独盯这几个按钮
        private uint _passBtns;
        // 暂停期间用来盯「暂停开关」那个键的上一帧按键位
        private uint _pauseBtns;

        // 当前按键位（含 Guide 的 0x0400）：暂停时也要读手柄，否则开关只能开不能关
        private static uint ReadButtons()
        {
            XINPUT_STATE st;
            if (XInputLib.Get(0, out st) != 0) return 0;
            uint b = st.Gamepad.wButtons;
            if (_guideSupported)
            {
                XINPUT_STATE ex;
                if (XInputLib.GetEx(0, out ex) == 0) b |= ex.Gamepad.wButtons & 0x0400u;
            }
            return b;
        }

        // 暂停状态下继续盯「暂停开关」：按一下恢复注入
        private void WatchPauseToggle(Profile p)
        {
            Mapping m = p != null ? ProfileMapping.EffectiveMap(p, Profiles) : null;
            if (m == null) { _pauseBtns = 0; return; }
            uint now = ReadButtons();
            foreach (var b in SpecialButtons)
            {
                if ((now & b.Mask) == 0 || (_pauseBtns & b.Mask) != 0) continue;
                if (IsPauseToggleAction(m.GetButton(b.Name)))
                {
                    _pauseBtns = now;
                    TogglePause(b.Name);
                    return;
                }
            }
            _pauseBtns = now;
        }

        // ---- 组合键（按住 N 秒触发全局开关）----
        // 写法：Start+Back@1 → 两个按钮同时按住 1 秒。按时长而不是按下沿触发，
        // 所以不会误触；松开任意一个就重置，按住不放也只触发一次。
        public static (uint Mask, int Ms) ParseCombo(string spec)
        {
            string s = NormalizeDigits(spec);
            if (s.Length == 0) return (0u, 0);
            int ms = 1000;
            int at = s.IndexOfAny(new[] { '@', '/', '：', ':' });
            if (at > 0)
            {
                string dur = s.Substring(at + 1).Trim();
                s = s.Substring(0, at).Trim();
                double sec;
                if (dur.EndsWith("ms", StringComparison.OrdinalIgnoreCase))
                {
                    int msv;
                    if (int.TryParse(dur.Substring(0, dur.Length - 2).Trim(), out msv)) ms = msv;
                }
                else if (dur.EndsWith("s", StringComparison.OrdinalIgnoreCase))
                {
                    if (double.TryParse(dur.Substring(0, dur.Length - 1).Trim(),
                        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sec))
                        ms = (int)Math.Round(sec * 1000);
                }
                else if (double.TryParse(dur, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out sec))
                {
                    ms = (int)Math.Round(sec * 1000);
                }
            }
            if (ms < 100) ms = 100;
            uint mask = 0;
            int count = 0;
            foreach (var raw in s.Split(new[] { '+', ',', '&', ' ', '　' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string name = raw.Trim();
                bool hit = false;
                foreach (var b in SpecialButtons)
                {
                    if (!string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                    mask |= b.Mask;
                    count++;
                    hit = true;
                    break;
                }
                if (!hit) return (0u, 0);   // 名字写错就整体不生效，别只认半个
            }
            if (count < 2) return (0u, 0);  // 单个键请直接用该键的映射动作
            return (mask, ms);
        }

        // 中文输入法下很容易打出全角字符（＠＋１），统一折成半角再解析
        private static string NormalizeDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s.Trim())
            {
                if (c >= '！' && c <= '～') sb.Append((char)(c - 0xFEE0));
                else if (c == '　') sb.Append(' ');
                else if (c == '＠') sb.Append('@');
                else sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        private uint _comboMask;
        private int _comboMs;
        private long _comboSinceTick;
        private bool _comboFired;
        private string _comboBadSpec;   // 写错只报一次，不刷屏

        // 组合键是全局开关，所以只在桌面配置里填一次就够；当前配置自己填了就以它自己为准
        private string ResolveComboSpec(Mapping m)
        {
            string own = m != null ? m.PauseCombo : null;
            if (!string.IsNullOrWhiteSpace(own)) return own.Trim();
            var desk = FindByMode("Desktop");
            if (desk == null) return null;
            var dm = ProfileMapping.EffectiveMap(desk, Profiles);
            return dm != null ? (dm.PauseCombo ?? "").Trim() : null;
        }

        // 自检可直接喂 tick，避免依赖真实等待
        internal bool ComboStep(string spec, uint now, long tick)
        {
            var c = ParseCombo(spec);
            if (c.Mask == 0)
            {
                _comboMask = 0;
                _comboFired = false;
                string bad = (spec ?? "").Trim();
                if (bad.Length > 0 && bad != _comboBadSpec)
                {
                    _comboBadSpec = bad;
                    Emit("组合键写法无法识别：'" + bad + "'（要按键名，如 Start+Back@1；单个键请直接用该键的映射动作）");
                }
                return false;
            }
            _comboBadSpec = null;
            if (c.Mask != _comboMask || c.Ms != _comboMs)
            {
                _comboMask = c.Mask; _comboMs = c.Ms;
                _comboSinceTick = 0; _comboFired = false;
            }
            if ((now & _comboMask) != _comboMask)
            {
                _comboSinceTick = 0;   // 松开任何一个就重置计时
                _comboFired = false;
                return false;
            }
            if (_comboSinceTick == 0) { _comboSinceTick = tick; return false; }
            if (_comboFired) return false;
            double heldMs = (tick - _comboSinceTick) * 1000.0 / Stopwatch.Frequency;
            if (heldMs < _comboMs) return false;
            _comboFired = true;
            TogglePause("组合键 " + (spec ?? "").Trim());
            return true;
        }

        private void WatchPauseCombo(Mapping m, uint now)
        {
            ComboStep(ResolveComboSpec(m), now, Stopwatch.GetTimestamp());
        }

        // 只有「被禁用的配置正作为前台」且它的映射里配了启用动作时才轮询手柄
        private bool _needReEnableWatch;

        private static bool HasReEnableAction(Mapping m)
        {
            if (m == null) return false;
            foreach (var b in SpecialButtons)
                if (IsReEnableAction(m.GetButton(b.Name))) return true;
            return false;
        }

        // 界面上改了映射或启用状态时调用：下一帧按最新条件重算是否需要监听重新启用
        private volatile bool _watchConditionsDirty;
        public void RefreshWatchConditions() => _watchConditionsDirty = true;

        private bool ComputeWatchConditions(string kind, Profile passProfile)
        {
            // 只认当前前台匹配到的「已禁用」配置；别的配置在桌面上按按钮不应影响它
            return string.Equals(kind, "disabled", StringComparison.Ordinal)
                && passProfile != null && HasReEnableAction(passProfile.Map);
        }
        private void WatchReEnable(Profile p)
        {
            if (p == null) return;
            XINPUT_STATE st;
            if (XInputLib.Get(0, out st) != 0) { _passBtns = 0; return; }
            uint now = st.Gamepad.wButtons;
            foreach (var b in SpecialButtons)
            {
                if ((now & b.Mask) == 0 || (_passBtns & b.Mask) != 0) continue;
                string spec = p.Map.GetButton(b.Name);
                if (IsReEnableAction(spec)) { ApplySpecial(p, spec); break; }
            }
            _passBtns = now;
        }

        public void Start()
        {
            if (_t != null) return;
            _selfIntegrity = Native.IntegrityLevel();
            _inj.Log = Emit;
            _t = new Thread(Loop) { IsBackground = true };
            _t.Start();
        }

        public void Stop()
        {
            var t = _t; _t = null;
            try { t?.Join(500); } catch { }
            _inj.ReleaseAll();
        }

        private void Emit(string s) { try { Log?.Invoke(s); } catch { } }

        // 「按窗口/进程匹配」的两种模式：Process（进程为准，窗口可选）、Window（窗口为准，进程可选）
        private static bool IsProcessMode(Profile pr)
        {
            var m = pr.MatchMode ?? "";
            return m.Length == 0
                || m.Equals("Process", StringComparison.OrdinalIgnoreCase)
                || m.Equals("Window", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsWindowMode(Profile pr)
        {
            return string.Equals(pr.MatchMode ?? "", "Window", StringComparison.OrdinalIgnoreCase);
        }

        private Profile FindByMode(string mode)
        {
            foreach (var pr in Profiles)
            {
                if (pr.Enabled && string.Equals(pr.MatchMode, mode, StringComparison.OrdinalIgnoreCase)) return pr;
            }
            return null;
        }

        public static string ClassOf(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return "";
                var sb = new StringBuilder(256);
                Native.GetClassName(hwnd, sb, sb.Capacity);
                return sb.ToString();
            }
            catch { return ""; }
        }

        public static string WindowTitleOf(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return "（无标题窗口）";
                var sb = new StringBuilder(512);
                Native.GetWindowText(hwnd, sb, sb.Capacity);
                string title = sb.ToString().Trim();
                return title.Length == 0 ? "（无标题窗口）" : title;
            }
            catch { return "（标题读取失败）"; }
        }

        // 桌面（explorer 的 Progman/WorkerW）或无前台窗口，视为「桌面」
        public static bool IsDesktopWindow(IntPtr hwnd, string procName)
        {
            if (hwnd == IntPtr.Zero) return true;
            if (!string.Equals(procName, "explorer", StringComparison.OrdinalIgnoreCase)) return false;
            var cls = ClassOf(hwnd);
            return cls == "Progman" || cls == "WorkerW" || cls == "SHELLDLL_DefView";
        }

        // Win11 的任务切换器 / 任务视图是 explorer 的 XAML 岛窗口：铺满屏幕、无边框。
        // 它们不是「用户正在操作的窗口」，不该参与配置匹配。按 Alt+Tab 时前台会短暂变成它，
        // 若照常匹配就会切到全屏（或兜底桌面）配置 → 配置切换时松开所有键 → 正按着的 Alt 被放开
        // → 切换器立刻关闭。表现就是「Alt+Tab 弹窗一闪而过」。
        public static bool IsShellOverlay(string cls)
        {
            if (string.IsNullOrEmpty(cls)) return false;
            return cls == "XamlExplorerHostIslandWindow"   // Win11 任务切换器 / 任务视图 / 小组件
                || cls == "MultitaskingViewFrame"          // Win10 任务视图
                || cls == "Windows.UI.Core.CoreWindow"     // 通用 XAML 岛宿主（Action Center 等）
                || cls == "Shell_TrayWnd";                 // 任务栏
        }

        // 全屏 = 窗口矩形盖住显示器，且客户区紧贴窗口矩形（没有边框/标题栏），客户区也盖住显示器。
        // 只看“盖住显示器”会把 Edge/Chrome 的最大化窗口算进来：它们自绘标题栏，客户区从 (0,0) 起。
        // 但最大化窗口的窗口矩形比客户区大一圈（实测 Edge 四边各约 13px 不可见边框），
        // 用「窗口矩形 - 客户区」的差就能把这类带边框的最小化窗口排除；无边框全屏两者完全重合。
        public static bool IsFullscreen(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return false;
                // shell 自己的遮罩层虽然铺满屏幕，但不是「全屏应用」
                if (IsShellOverlay(ClassOf(hwnd))) return false;
                RECT r;
                if (!Native.GetWindowRect(hwnd, out r)) return false;
                var mi = new MONITORINFO();
                mi.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(MONITORINFO));
                IntPtr mon = Native.MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
                if (mon == IntPtr.Zero || !Native.GetMonitorInfo(mon, ref mi)) return false;
                const int tol = 1; // DWM 取整误差
                bool winCovers = r.Left <= mi.rcMonitor.Left + tol && r.Top <= mi.rcMonitor.Top + tol
                    && r.Right >= mi.rcMonitor.Right - tol && r.Bottom >= mi.rcMonitor.Bottom - tol;
                if (!winCovers) return false;
                RECT c = Native.GetClientScreenRect(hwnd);
                // 四边都必须是 0 边框；带标题栏/可缩放边框的窗口（含最大化浏览器）在这里被排除
                bool noFrame = c.Left - r.Left <= tol && c.Top - r.Top <= tol
                    && r.Right - c.Right <= tol && r.Bottom - c.Bottom <= tol;
                if (!noFrame) return false;
                return c.Left <= mi.rcMonitor.Left + tol && c.Top <= mi.rcMonitor.Top + tol
                    && c.Right >= mi.rcMonitor.Right - tol && c.Bottom >= mi.rcMonitor.Bottom - tol;
            }
            catch { return false; }
        }

        private static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }

        private string _lastKind = "";
        private long _lastMouseLog;

        // 本进程自己的 pid：前台窗口属于自己时走「只注入鼠标」模式
        private static readonly uint _selfPid = (uint)Process.GetCurrentProcess().Id;
        private string _selfIntegrity = "unknown";
        private bool _mouseOnly;

        private static int RankOf(string il)
        {
            switch (il)
            {
                case "Low": return 1;
                case "Medium": return 2;
                case "High": return 3;
                case "System": return 4;
                default: return 0;
            }
        }

        private static bool IsHigherIntegrity(string target, string self)
        {
            int t = RankOf(target), s = RankOf(self);
            return t > 0 && s > 0 && t > s;
        }

        // 切窗口/关窗口这类系统快捷键不往输入框里送字符，自己窗口在最前时也放行
        private static bool IsSystemShortcut(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return false;
            var parts = spec.Split(new[] { '+', '&' }, StringSplitOptions.RemoveEmptyEntries);
            bool alt = false, tab = false, f4 = false;
            foreach (var raw in parts)
            {
                string a = raw.Trim().ToUpperInvariant();
                if (a == "ALT") alt = true;
                else if (a == "TAB") tab = true;
                else if (a == "F4") f4 = true;
            }
            return alt && (tab || f4);
        }

        // 鼠标类动作（含滚轮）：这些在自己窗口里注入是安全的，键盘动作不是
        private static bool IsMouseAction(string spec)        {
            if (string.IsNullOrEmpty(spec)) return false;
            foreach (var raw in spec.Split(new[] { '+', '&' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var a = raw.Trim();
                if (a.Equals("MouseLeft", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("MouseRight", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("MouseMiddle", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("MouseMid", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("MMB", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("MouseX1", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("MouseX2", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("MouseBack", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("MouseForward", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("X1", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("X2", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("WheelUp", StringComparison.OrdinalIgnoreCase)) return true;
                if (a.Equals("WheelDown", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool Match(string procName, string pattern) => ProcMatch.NameMatches(procName, pattern);

        private void Loop()
        {
            Profile lastProfile = null;
            bool wasActive = false;
            bool lastPad = false;
            uint lastBtns = 0;
            int lastLt = 0, lastRt = 0;
            float aimX = 0f, aimY = 0f;
            bool aimInit = false;
            float relAccX = 0f, relAccY = 0f;
            double wheelAccX = 0, wheelAccY = 0;
            string lastEffectiveDisplay = "";
            string lastForegroundTitle = "";
            bool haveSwitchBaseline = false;
            long lastTick = Stopwatch.GetTimestamp();

            while (_t != null)
            {
                try
                {
                    long nowTick = Stopwatch.GetTimestamp();
                    float dt = (float)((nowTick - lastTick) / (double)Stopwatch.Frequency);
                    lastTick = nowTick;
                    if (dt < 0f) dt = 0f;
                    if (dt > 0.1f) dt = 0.1f;

                    IntPtr fg = Native.GetForegroundWindow();
                    uint pid;
                    Native.GetWindowThreadProcessId(fg, out pid);
                    string procName = "";
                    try { procName = Process.GetProcessById((int)pid).ProcessName; } catch { }
                    ForegroundProcess = procName;

                    string foregroundTitle = WindowTitleOf(fg);
                    // 匹配顺序：具体进程 → 本程序自己的窗口 → 真桌面 → 任意全屏 → 普通窗口（兜底用桌面配置）
                    Profile p = null;
                    string kind = "none";
                    // 命中的进程配置若标了「不注入」（游戏自带手柄），就彻底放过它，连兜底也不走
                    bool passthrough = false;
                    Profile passProfile = null;   // 命中的「不注入」配置，标题栏要显示它的名字
                    // 自己的窗口在最前时也算「有目标」，否则边调配置边用手柄当鼠标根本做不到
                    bool selfFg = pid == _selfPid;
                    // 任务切换器这类 shell 遮罩不参与匹配：保持上一次的配置，正在按住的键也不动。
                    // 否则按下 Alt+Tab 的瞬间前台变成切换器 → 配置切换 → 松键 → 切换器被关掉。
                    bool shellOverlay = IsShellOverlay(ClassOf(fg)) && lastProfile != null;
                    if (shellOverlay)
                    {
                        // 保持上一次的配置：不切换、也就不会松键
                        p = lastProfile;
                        kind = string.IsNullOrEmpty(_lastKind) ? "desktop" : _lastKind;
                    }
                    if (!shellOverlay)
                    foreach (var pr in Profiles)
                    {
                        if (!IsProcessMode(pr)) continue;
                        if (IsWindowMode(pr))
                        {
                            // 窗口模式：窗口名必须对上；进程名可留空，填了就还要进程也对上
                            if (string.IsNullOrWhiteSpace(pr.WindowTitle) || !Match(foregroundTitle, pr.WindowTitle)) continue;
                            if (!string.IsNullOrWhiteSpace(pr.ProcessName) && !Match(procName, pr.ProcessName)) continue;
                        }
                        else
                        {
                            if (!Match(procName, pr.ProcessName)) continue;
                            // 进程配置可以再加一层窗口名限定（留空则只看进程）
                            if (!string.IsNullOrWhiteSpace(pr.WindowTitle) && !Match(foregroundTitle, pr.WindowTitle)) continue;
                        }
                        // 被「禁用」的进程配置 = 透传给手柄（游戏自己读手柄），不再回退到桌面配置
                        if (!pr.Enabled) { passthrough = true; kind = "disabled"; passProfile = pr; }
                        else if (pr.NoInject) { passthrough = true; kind = "passthrough"; passProfile = pr; }
                        else { p = pr; kind = "process"; }
                        break;
                    }
                    if (p == null && !passthrough && selfFg)
                    {
                        p = FindByMode("Desktop");
                        if (p != null) kind = "self";
                    }
                    if (p == null && !passthrough && IsDesktopWindow(fg, procName))
                    {
                        p = FindByMode("Desktop");
                        if (p != null) kind = "desktop";
                    }
                    if (p == null && !passthrough && IsFullscreen(fg))
                    {
                        p = FindByMode("Fullscreen");
                        if (p != null) kind = "fullscreen";
                    }
                    // 兜底：既不是已知进程也不是全屏的普通窗口（浏览器、聊天、资源管理器窗口…）
                    // 也用桌面配置。否则在这些窗口里手柄完全没反应，用户只会以为程序坏了。
                    if (p == null && !passthrough)
                    {
                        p = FindByMode("Desktop");
                        if (p != null) kind = "window";
                    }
                    ActiveProfileName = p == null ? "" : p.Name;
                    ActiveDisplayName = p != null ? p.Name
                        : (passthrough && passProfile != null
                            ? passProfile.Name + (string.Equals(kind, "disabled", StringComparison.Ordinal) ? "（已禁用·透传）" : "（不注入）")
                            : "");

                    string effectiveDisplay = ActiveDisplayName ?? "";
                    DateTime sampledAt = DateTime.Now;
                    bool profileChanged = !string.Equals(effectiveDisplay, lastEffectiveDisplay, StringComparison.Ordinal);
                    bool windowChanged = !string.Equals(foregroundTitle, lastForegroundTitle, StringComparison.Ordinal);
                    if (!haveSwitchBaseline)
                    {
                        // 首次采样只是启动基线，不伪装成刚发生的配置切换。
                        haveSwitchBaseline = true;
                    }
                    else
                    {
                        if (profileChanged)
                        {
                            Emit("切换记录：配置 " + (string.IsNullOrEmpty(lastEffectiveDisplay) ? "无" : lastEffectiveDisplay)
                                + " → " + (string.IsNullOrEmpty(effectiveDisplay) ? "无" : effectiveDisplay)
                                + "；窗口「" + lastForegroundTitle + "」→「" + foregroundTitle + "」"
                                + "；sample=" + sampledAt.ToString("HH:mm:ss.fff"));
                        }
                        else if (windowChanged)
                        {
                            Emit("切换记录：前台窗口「" + lastForegroundTitle + "」→「" + foregroundTitle + "」"
                                + "（配置仍为「" + (string.IsNullOrEmpty(effectiveDisplay) ? "无" : effectiveDisplay) + "」）"
                                + "；sample=" + sampledAt.ToString("HH:mm:ss.fff"));
                        }
                    }
                    lastEffectiveDisplay = effectiveDisplay;
                    lastForegroundTitle = foregroundTitle;

                    if (kind != _lastKind)
                    {
                        _lastKind = kind;
                        string targetIl = Native.ProcessIntegrity(pid);
                        Emit("match=" + kind + " front=" + procName + " class=" + ClassOf(fg) + " fs=" + IsFullscreen(fg)
                            + " il=" + targetIl + " self=" + _selfIntegrity
                            + (passthrough ? "（游戏自带手柄，本程序不注入）" : ""));
                        // 用户可能在界面里取消「启用」或改映射：这里同步一次是否需要监听重新启用
                        _needReEnableWatch = ComputeWatchConditions(kind, passProfile);
                        // 光标移动是全局的，键鼠"送进窗口"却受 UIPI 管：目标比我们高时会出现
                        // 「鼠标能动、按键全无反应」这种极难归因的表现，必须直接喊出来。
                        if (IsHigherIntegrity(targetIl, _selfIntegrity))
                            Emit("WARN 目标进程完整性 " + targetIl + " 高于本进程 " + _selfIntegrity
                                + "：键鼠注入会被 UIPI 丢弃（鼠标光标能动属于正常现象），请以管理员身份运行本程序");
                    }

                    // 映射/启用状态在界面里被改过：即使前景没变也要重算监听条件
                    if (_watchConditionsDirty)
                    {
                        _watchConditionsDirty = false;
                        _needReEnableWatch = ComputeWatchConditions(kind, passProfile);
                    }

                    if (Paused || p == null)
                    {
                        if (wasActive || lastProfile != null)
                        {
                            _inj.ReleaseAll();
                            aimInit = false;
                            relAccX = relAccY = 0f;
                            wasActive = false;
                            lastProfile = null;
                        }
                        // 不注入时也要能用手柄的 SetEnable/TriggerEnable 重新启用：
                        // 匹配到被禁用的进程配置时盯它；否则盯最近一次被禁用的配置（桌面/全屏）。
                        // 只有「确实有禁用配置 + 它的映射里配了启用动作」才读手柄，避免无谓轮询。
                        // 只有被禁用的那条配置自己在前台时才监听重新启用：
                        // 在桌面上按按钮不会去改游戏配置的启用状态（各自独立、状态持久化）。
                        if (!Paused && _needReEnableWatch && string.Equals(kind, "disabled", StringComparison.Ordinal) && passProfile != null)
                            WatchReEnable(passProfile);
                        // 暂停中仍要监听「暂停开关」，否则按下去就再也开不回来（只能回界面点顶栏）
                        if (Paused)
                        {
                            WatchPauseToggle(p);
                            WatchPauseCombo(p != null ? ProfileMapping.EffectiveMap(p, Profiles) : null, ReadButtons());
                        }
                        Thread.Sleep(60);
                        continue;
                    }

                    if (p != lastProfile)
                    {
                        _inj.ReleaseAll();
                        aimInit = false;
                        relAccX = relAccY = 0f;
                        lastProfile = p;
                        Mapping activeMap = ProfileMapping.EffectiveMap(p, Profiles);
                        Emit("profile switch -> " + p.Name
                            + " (aim=" + activeMap.AimWithRightStick
                            + " roles=" + StickRoles.Of(activeMap, true) + "/" + StickRoles.Of(activeMap, false)
                            + " rel=" + activeMap.RelativeMouse
                            + " speed=" + activeMap.MouseSpeed
                            + " wheel=" + activeMap.WheelStick + "/" + activeMap.WheelSpeed
                            + " repeat=" + activeMap.KeyRepeat
                            + " dz=" + activeMap.Deadzone + ")");
                    }
                    wasActive = true;

                    // 自己窗口在最前：只给鼠标，键盘一律不注入，免得按键漏进配置输入框
                    bool mouseOnly = kind == "self";
                    if (mouseOnly != _mouseOnly)
                    {
                        _mouseOnly = mouseOnly;
                        if (mouseOnly)
                        {
                            _inj.ReleaseAll();
                            Emit("self foreground -> mouse only (键盘不注入)");
                        }
                        else
                        {
                            Emit("self foreground -> off");
                        }
                    }

                    XINPUT_STATE st;
                    bool pad = XInputLib.Get(0, out st) == 0;
                    PadConnected = pad;
                    if (pad != lastPad)
                    {
                        lastPad = pad;
                        Emit("pad " + (pad ? "connected" : "disconnected") + " front=" + procName);
                    }
                    if (!pad)
                    {
                        _inj.ReleaseAll();
                        Thread.Sleep(16);
                        continue;
                    }

                    var m = ProfileMapping.EffectiveMap(p, Profiles);
                    uint btns = st.Gamepad.wButtons;
                    // Guide 位只有 XInputGetStateEx 会给；拿不到就当没按
                    if (_guideSupported)
                    {
                        XINPUT_STATE ex;
                        if (XInputLib.GetEx(0, out ex) == 0) btns |= ex.Gamepad.wButtons & 0x0400u;
                    }
                    uint prevBtns = lastBtns;
                    // 特殊动作（SetEnable/SetDisable/TriggerEnable）按按下沿触发，不产生键注入
                    HandleSpecialButtons(p, m, prevBtns, btns);
                    // 组合键（按住 N 秒）：按时长触发，和上面按下沿的动作互不影响
                    WatchPauseCombo(m, btns);
                    // 只记按键/扳机的变化，避免摇杆每帧刷屏：能看出「引擎是否真收到手柄输入」
                    if (btns != lastBtns || st.Gamepad.bLeftTrigger != lastLt || st.Gamepad.bRightTrigger != lastRt)
                    {
                        lastBtns = btns;
                        lastLt = st.Gamepad.bLeftTrigger;
                        lastRt = st.Gamepad.bRightTrigger;
                        Emit("pad btns=0x" + btns.ToString("X4") + " LT=" + st.Gamepad.bLeftTrigger + " RT=" + st.Gamepad.bRightTrigger
                            + " LX=" + st.Gamepad.sThumbLX + " LY=" + st.Gamepad.sThumbLY
                            + " RX=" + st.Gamepad.sThumbRX + " RY=" + st.Gamepad.sThumbRY);
                    }
                    float lx = st.Gamepad.sThumbLX / 32767f;
                    float ly = st.Gamepad.sThumbLY / 32767f;
                    float rxRaw = st.Gamepad.sThumbRX / 32767f;
                    float ryRaw = st.Gamepad.sThumbRY / 32767f;

                    // ---- 摇杆作用：移动 / 鼠标 / 滚轮（每根摇杆独立选）----
                    string roleL = StickRoles.Of(m, true);
                    string roleR = StickRoles.Of(m, false);
                    bool lMove = roleL == StickRoles.Wasd || roleL == StickRoles.Arrows || roleL == StickRoles.Both;
                    bool rMove = roleR == StickRoles.Wasd || roleR == StickRoles.Arrows || roleR == StickRoles.Both;
                    bool lUp = false, lDown = false, lLeft = false, lRight = false;
                    bool rUp = false, rDown = false, rLeft = false, rRight = false;
                    if (!mouseOnly && lMove)
                    {
                        if (ly > m.Deadzone) lUp = true;
                        if (ly < -m.Deadzone) lDown = true;
                        if (lx > m.Deadzone) lRight = true;
                        if (lx < -m.Deadzone) lLeft = true;
                    }
                    if (!mouseOnly && rMove)
                    {
                        if (ryRaw > m.Deadzone) rUp = true;
                        if (ryRaw < -m.Deadzone) rDown = true;
                        if (rxRaw > m.Deadzone) rRight = true;
                        if (rxRaw < -m.Deadzone) rLeft = true;
                    }
                    // 十字键自己的移动输出仍按「十字键作用」里的键位设置
                    bool dpadUp = false, dpadDown = false, dpadLeft = false, dpadRight = false;
                    if (!mouseOnly && m.DpadMove)
                    {
                        dpadUp = (btns & 0x0001) != 0;
                        dpadDown = (btns & 0x0002) != 0;
                        dpadLeft = (btns & 0x0004) != 0;
                        dpadRight = (btns & 0x0008) != 0;
                    }

                    string mk = (m.MoveKeys ?? "wasd").Trim().ToLowerInvariant();
                    bool useWasd = mk != "arrows";
                    bool useArrows = mk == "arrows" || mk == "both";
                    bool wasdUp = (lUp && (roleL == StickRoles.Wasd || roleL == StickRoles.Both))
                        || (rUp && (roleR == StickRoles.Wasd || roleR == StickRoles.Both)) || (dpadUp && useWasd);
                    bool wasdDown = (lDown && (roleL == StickRoles.Wasd || roleL == StickRoles.Both))
                        || (rDown && (roleR == StickRoles.Wasd || roleR == StickRoles.Both)) || (dpadDown && useWasd);
                    bool wasdLeft = (lLeft && (roleL == StickRoles.Wasd || roleL == StickRoles.Both))
                        || (rLeft && (roleR == StickRoles.Wasd || roleR == StickRoles.Both)) || (dpadLeft && useWasd);
                    bool wasdRight = (lRight && (roleL == StickRoles.Wasd || roleL == StickRoles.Both))
                        || (rRight && (roleR == StickRoles.Wasd || roleR == StickRoles.Both)) || (dpadRight && useWasd);
                    bool arrUp = (lUp && (roleL == StickRoles.Arrows || roleL == StickRoles.Both))
                        || (rUp && (roleR == StickRoles.Arrows || roleR == StickRoles.Both)) || (dpadUp && useArrows);
                    bool arrDown = (lDown && (roleL == StickRoles.Arrows || roleL == StickRoles.Both))
                        || (rDown && (roleR == StickRoles.Arrows || roleR == StickRoles.Both)) || (dpadDown && useArrows);
                    bool arrLeft = (lLeft && (roleL == StickRoles.Arrows || roleL == StickRoles.Both))
                        || (rLeft && (roleR == StickRoles.Arrows || roleR == StickRoles.Both)) || (dpadLeft && useArrows);
                    bool arrRight = (lRight && (roleL == StickRoles.Arrows || roleL == StickRoles.Both))
                        || (rRight && (roleR == StickRoles.Arrows || roleR == StickRoles.Both)) || (dpadRight && useArrows);
                    SetKey(0x57, wasdUp); SetKey(0x53, wasdDown); SetKey(0x41, wasdLeft); SetKey(0x44, wasdRight);
                    SetKey(0x26, arrUp); SetKey(0x28, arrDown); SetKey(0x25, arrLeft); SetKey(0x27, arrRight);

                    // ---- 摇杆 → 滚轮（上下 = 鼠标滚轮，左右 = 横向滚轮）----
                    string wheelSide = roleL == StickRoles.Wheel ? "left" : roleR == StickRoles.Wheel ? "right" : null;
                    bool wheelActive = !mouseOnly && m.WheelSpeed > 0 && wheelSide != null;
                    if (wheelActive)
                    {
                        float wx = wheelSide == "left" ? lx : rxRaw;
                        float wy = wheelSide == "left" ? ly : ryRaw;
                        float wmag = (float)Math.Sqrt(wx * wx + wy * wy);
                        if (wmag > m.Deadzone)
                        {
                            float nwx = wx / Math.Max(wmag, 0.0001f);
                            float nwy = wy / Math.Max(wmag, 0.0001f);
                            float wt = Clamp01((wmag - (float)m.Deadzone) / Math.Max(0.0001f, 1f - (float)m.Deadzone));
                            wheelAccX += nwx * m.WheelSpeed * wt * dt;
                            wheelAccY += nwy * m.WheelSpeed * wt * dt;
                            int nx2 = (int)wheelAccX;
                            int ny2 = (int)wheelAccY;
                            if (nx2 != 0)
                            {
                                wheelAccX -= nx2;
                                Native.mouse_event(Native.MOUSEEVENTF_HWHEEL, 0, 0, unchecked((uint)(nx2 * 120)), UIntPtr.Zero);
                            }
                            if (ny2 != 0)
                            {
                                wheelAccY -= ny2;
                                Native.mouse_event(Native.MOUSEEVENTF_WHEEL, 0, 0, unchecked((uint)(ny2 * 120)), UIntPtr.Zero);
                            }
                        }
                        else
                        {
                            wheelAccX = wheelAccY = 0;
                        }
                    }

                    // ---- 摇杆 → 鼠标（由摇杆作用决定；选鼠标就不会同时是滚轮）----
                    // 注意：自己窗口在最前时（mouseOnly）键盘/滚轮停，但鼠标必须继续能动
                    string mouseSide = roleL == StickRoles.Mouse ? "left" : roleR == StickRoles.Mouse ? "right" : null;
                    if (mouseSide != null)
                    {
                        float rx = mouseSide == "left" ? lx : rxRaw;
                        float ry = mouseSide == "left" ? ly : ryRaw;
                        float mag = (float)Math.Sqrt(rx * rx + ry * ry);
                        if (mag > m.Deadzone)
                        {
                            float nx = rx / Math.Max(mag, 0.0001f);
                            float ny = ry / Math.Max(mag, 0.0001f);
                            float t = Clamp01((mag - (float)m.Deadzone) / Math.Max(0.0001f, 1f - (float)m.Deadzone));

                            if (m.RelativeMouse)
                            {
                                float speed = (float)m.MouseSpeed * t * t;
                                relAccX += nx * speed * dt;
                                relAccY -= ny * speed * dt;
                                int dx = (int)relAccX, dy = (int)relAccY;
                                relAccX -= dx; relAccY -= dy;
                                if (dx != 0 || dy != 0)
                                {
                                    // 相对移动没有返回值可看：注入被 UIPI 丢弃时 mouse_event 照样"成功"。
                                    // 唯一可靠证据是光标坐标有没有真的变，所以这里前后各读一次。
                                    POINT before;
                                    bool okBefore = Native.GetCursorPos(out before);
                                    Native.mouse_event(Native.MOUSEEVENTF_MOVE, dx, dy, 0, UIntPtr.Zero);
                                    long nowTick2 = Stopwatch.GetTimestamp();
                                    if (nowTick2 - _lastMouseLog > Stopwatch.Frequency / 2)
                                    {
                                        _lastMouseLog = nowTick2;
                                        POINT after;
                                        bool okAfter = Native.GetCursorPos(out after);
                                        bool moved = okBefore && okAfter && (after.X != before.X || after.Y != before.Y);
                                        Emit("mouse dx=" + dx + " dy=" + dy + " mag=" + mag.ToString("F2")
                                            + " t=" + t.ToString("F2") + " cursor=" + (moved ? "moved" : "STUCK")
                                            + " " + before.X + "," + before.Y + "->" + after.X + "," + after.Y);
                                        if (!moved)
                                            Emit("WARN 光标没动：注入被系统拦截（完整性/前台门控），或已在屏幕边缘");
                                    }
                                }
                            }
                            else
                            {
                                RECT r;
                                if (Native.GetWindowRect(fg, out r))
                                {
                                    int cx = (r.Left + r.Right) / 2;
                                    int cy = (r.Top + r.Bottom) / 2;
                                    float radius = (float)(m.AimRadiusMin + (m.AimRadiusMax - m.AimRadiusMin) * t);
                                    float tx = cx + nx * radius;
                                    float ty = cy - ny * radius;
                                    tx = Math.Max(r.Left + m.AimMargin, Math.Min(r.Right - m.AimMargin, tx));
                                    ty = Math.Max(r.Top + m.AimMargin, Math.Min(r.Bottom - m.AimMargin, ty));

                                    if (!aimInit)
                                    {
                                        POINT cp;
                                        if (Native.GetCursorPos(out cp)) { aimX = cp.X; aimY = cp.Y; }
                                        else { aimX = tx; aimY = ty; }
                                        aimInit = true;
                                    }
                                    float a = Clamp01((float)(m.AimSmoothingMin + (m.AimSmoothingMax - m.AimSmoothingMin) * t * t));
                                    if (a >= 0.999f) { aimX = tx; aimY = ty; }
                                    else { aimX += (tx - aimX) * a; aimY += (ty - aimY) * a; }
                                    Native.SetCursorPos((int)Math.Round(aimX), (int)Math.Round(aimY));
                                }
                            }
                        }
                    }

                    // ---- 按键 ----
                    // mouseOnly（自己窗口在最前）时只放行鼠标类动作，键盘动作一律按住不放
                    bool Allow(string spec) { return !mouseOnly || IsMouseAction(spec) || IsSystemShortcut(spec); }
                    _inj.Set("btn.A", InjectSpec(m.A), (btns & 0x1000) != 0 && Allow(m.A));
                    _inj.Set("btn.B", InjectSpec(m.B), (btns & 0x2000) != 0 && Allow(m.B));
                    _inj.Set("btn.X", InjectSpec(m.X), (btns & 0x4000) != 0 && Allow(m.X));
                    _inj.Set("btn.Y", InjectSpec(m.Y), (btns & 0x8000) != 0 && Allow(m.Y));
                    _inj.Set("btn.LB", InjectSpec(m.LB), (btns & 0x0100) != 0 && Allow(m.LB));
                    _inj.Set("btn.RB", InjectSpec(m.RB), (btns & 0x0200) != 0 && Allow(m.RB));
                    _inj.Set("btn.LT", InjectSpec(m.LT), st.Gamepad.bLeftTrigger > 60 && Allow(m.LT));
                    _inj.Set("btn.RT", InjectSpec(m.RT), st.Gamepad.bRightTrigger > 60 && Allow(m.RT));
                    _inj.Set("btn.Start", InjectSpec(m.Start), (btns & 0x0010) != 0 && Allow(m.Start));
                    _inj.Set("btn.Back", InjectSpec(m.Back), (btns & 0x0020) != 0 && Allow(m.Back));
                    _inj.Set("btn.L3", InjectSpec(m.L3), (btns & 0x0040) != 0 && Allow(m.L3));
                    _inj.Set("btn.R3", InjectSpec(m.R3), (btns & 0x0080) != 0 && Allow(m.R3));
                    _inj.Set("btn.Guide", InjectSpec(m.Guide), (btns & 0x0400) != 0 && Allow(m.Guide));
                    // 十字键勾了「也当移动键」时，方向由移动输出键接管，个体映射暂停（界面会置灰）
                    bool dpadAsMove = m.DpadMove;
                    _inj.Set("btn.DUp", InjectSpec(m.DUp), !dpadAsMove && (btns & 0x0001) != 0 && Allow(m.DUp));
                    _inj.Set("btn.DDown", InjectSpec(m.DDown), !dpadAsMove && (btns & 0x0002) != 0 && Allow(m.DDown));
                    _inj.Set("btn.DLeft", InjectSpec(m.DLeft), !dpadAsMove && (btns & 0x0004) != 0 && Allow(m.DLeft));
                    _inj.Set("btn.DRight", InjectSpec(m.DRight), !dpadAsMove && (btns & 0x0008) != 0 && Allow(m.DRight));

                    _inj.TickRepeat();

                    Thread.Sleep(m.PollMs);
                }
                catch (Exception e)
                {
                    Emit("loop error: " + e.Message);
                    Thread.Sleep(50);
                }
            }
            _inj.ReleaseAll();
        }

        private void SetKey(byte vk, bool want)
        {
            // 直接注入：不经过 Injector 实例的按下状态去重会重复发，这里用一个独立字段
            _inj.SetVk("move." + vk.ToString("X2"), vk, want);
        }
    }

    // ini 读写：sidecar 模式保持同目录 MyControllerCompanion.ini 兼容
    public static class Ini
    {
        public static Profile Read(string dir, Action<string> log)
        {
            var p = new Profile();
            var path = Path.Combine(dir, "MyControllerCompanion.ini");
            if (!File.Exists(path))
            {
                WriteDefault(path, p);
                log?.Invoke("created default ini: " + path);
                return p;
            }
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '[') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim();
                string v = line.Substring(eq + 1).Trim();
                int semi = v.IndexOf(';'); if (semi >= 0) v = v.Substring(0, semi).Trim();
                int hash = v.IndexOf('#'); if (hash >= 0) v = v.Substring(0, hash).Trim();
                try
                {
                    var m = p.Map;
                    switch (k.ToLowerInvariant())
                    {
                        case "processname": p.ProcessName = v; break;
                        case "windowtitle": p.WindowTitle = v; break;
                        case "matchmode": p.MatchMode = v; break;
                        case "noinject": p.NoInject = bool.Parse(v); break;
                        case "enabled": p.Enabled = bool.Parse(v); break;
                        case "gameexe": p.GameExe = v; break;
                        case "name": p.Name = v; break;
                        case "leftstick": m.LeftStick = v; break;
                        case "rightstick": m.RightStick = v; break;
                        case "mousestick": m.MouseStick = v; break;
                        case "pollms": m.PollMs = int.Parse(v); break;
                        case "deadzone": m.Deadzone = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                        case "movekeys": m.MoveKeys = v; break;
                        case "dpadmove": m.DpadMove = bool.Parse(v); break;
                        case "stickmove": m.StickMove = bool.Parse(v); break;
                        case "aimwithrightstick": m.AimWithRightStick = bool.Parse(v); break;
                        case "relativemouse": m.RelativeMouse = bool.Parse(v); break;
                        case "mousespeed": m.MouseSpeed = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                        case "wheelstick": m.WheelStick = v; break;
                        case "wheelspeed": m.WheelSpeed = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                        case "keyrepeat": m.KeyRepeat = bool.Parse(v); break;
                        case "aimsmoothingmin": m.AimSmoothingMin = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                        case "aimsmoothingmax": m.AimSmoothingMax = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                        case "aimradiusmin": m.AimRadiusMin = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                        case "aimradiusmax": m.AimRadiusMax = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture); break;
                        case "aimmargin": m.AimMargin = int.Parse(v); break;
                        case "pausecombo": m.PauseCombo = v; break;
                        default:
                            foreach (var bn in Mapping.ButtonNames)
                            {
                                if (string.Equals(k, bn, StringComparison.OrdinalIgnoreCase)) { m.SetButton(bn, v); break; }
                            }
                            break;
                    }
                }
                catch (Exception e) { log?.Invoke("bad config line: " + line + " (" + e.Message + ")"); }
            }
            // 新字段 LeftStick/RightStick 与旧开关保持一致，引擎/示意图都用同一套推导
            StickRoles.SyncLegacy(p.Map);
            return p;
        }

        public static void WriteDefault(string path, Profile p)
        {
            var m = p.Map;
            var sb = new StringBuilder();
            sb.AppendLine("# MyControllerCompanion 手柄映射（改完重开本程序生效）");
            sb.AppendLine("# 动作可填：任意字母(A-Z)/数字(0-9)、Esc、Space、Shift、Tab、Enter、Ctrl、Alt、MouseLeft、MouseRight、WheelUp、WheelDown、None；组合键写 J+K");
            sb.AppendLine("[General]");
            sb.AppendLine("ProcessName = " + p.ProcessName + "   ; 进程名，末尾 * 表示前缀通配");
            sb.AppendLine("WindowTitle = " + (p.WindowTitle ?? "") + "   ; 可选：窗口名再限定一层（留空=只看进程），末尾 * 通配");
            sb.AppendLine("MatchMode = " + (string.IsNullOrEmpty(p.MatchMode) ? "Process" : p.MatchMode) + "   ; Process=按进程 / Window=按窗口名 / Desktop / Fullscreen");
            sb.AppendLine("Enabled = " + p.Enabled + "   ; false = 这条配置停用");
            sb.AppendLine("NoInject = " + p.NoInject + "   ; true = 命中后完全不注入（游戏自带手柄）");
            sb.AppendLine("GameExe = " + p.GameExe + "   ; 游戏 exe 完整路径；填了就会监控它，游戏退出后本程序自动退出");
            sb.AppendLine("PollMs = " + m.PollMs);
            sb.AppendLine("Deadzone = " + m.Deadzone.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("MoveKeys = " + m.MoveKeys + "   ; wasd / arrows / both");
            sb.AppendLine("DpadMove = " + m.DpadMove);
            sb.AppendLine("StickMove = " + m.StickMove);
            sb.AppendLine("AimWithRightStick = " + m.AimWithRightStick);
            sb.AppendLine("RelativeMouse = " + m.RelativeMouse + "   ; true=右摇杆相对移动，false=绝对定位");
            sb.AppendLine("MouseSpeed = " + m.MouseSpeed.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("WheelStick = " + m.WheelStick + "   ; none / left / right：哪个摇杆滚轮（上下+左右）");
            sb.AppendLine("LeftStick = " + m.LeftStick + "   ; none / mouse / wheel / wasd / arrows / both（留空则按旧开关推导）");
            sb.AppendLine("RightStick = " + m.RightStick);
            sb.AppendLine("MouseStick = " + m.MouseStick + "   ; right / left：哪根摇杆控鼠标（旧的兼容字段）");
            sb.AppendLine("WheelSpeed = " + m.WheelSpeed.ToString(System.Globalization.CultureInfo.InvariantCulture) + "   ; 推满时每秒滚轮格数");
            sb.AppendLine("KeyRepeat = " + m.KeyRepeat + "   ; 长按键盘键是否自动重复");
            sb.AppendLine("AimSmoothingMin = " + m.AimSmoothingMin.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("AimSmoothingMax = " + m.AimSmoothingMax.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("AimRadiusMin = " + m.AimRadiusMin.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("AimRadiusMax = " + m.AimRadiusMax.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("AimMargin = " + m.AimMargin);
            sb.AppendLine("PauseCombo = " + m.PauseCombo + "   ; 组合键按住 N 秒切换全局开关，如 Start+Back@1（留空=关闭）");
            sb.AppendLine();
            sb.AppendLine("[Buttons]");
            foreach (var bn in Mapping.ButtonNames) sb.AppendLine(bn + " = " + m.GetButton(bn));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }
    }
}


namespace MyControllerCompanion.Core
{
    // 进程名匹配（支持 , ; | 分隔多个模式，* 结尾表示前缀通配）
    public static class ProcMatch
    {
        public static bool NameMatches(string procName, string pattern)
        {
            if (string.IsNullOrEmpty(procName) || string.IsNullOrEmpty(pattern)) return false;
            foreach (var raw in pattern.Split(new[] { ',', ';', '|' }))
            {
                var n = raw.Trim();
                if (n.Length == 0) continue;
                if (procName.Equals(n, StringComparison.OrdinalIgnoreCase)) return true;
                if (n.EndsWith("*") && procName.StartsWith(n.Substring(0, n.Length - 1), StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }

    public static class WindowTools
    {
        private static string NameOfPid(uint pid)
        {
            try { return System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; }
            catch { return ""; }
        }

        private static bool IsOwnProcess(string name)
        {
            return name.Equals("MyControllerCompanion", StringComparison.OrdinalIgnoreCase)
                || name.Equals("MyControllerCompanion", StringComparison.OrdinalIgnoreCase);
        }

        // 枚举所有「有可见窗口」的进程名（用窗口反查 pid，比 Process.GetProcesses 权限要求低）
        public static System.Collections.Generic.List<string> GetWindowedProcessNames()
        {
            var list = new System.Collections.Generic.List<string>();
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Native.EnumWindows((h, l) =>
                {
                    try
                    {
                        if (!Native.IsWindowVisible(h)) return true;
                        RECT r;
                        if (!Native.GetWindowRect(h, out r)) return true;
                        if (r.Right - r.Left < 50 || r.Bottom - r.Top < 50) return true;
                        uint pid;
                        Native.GetWindowThreadProcessId(h, out pid);
                        var name = NameOfPid(pid);
                        if (name.Length == 0 || IsOwnProcess(name)) return true;
                        if (seen.Add(name)) list.Add(name);
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return list;
        }

        // 一个可见窗口：标题 + 进程名 + exe 路径（「选窗口」列表用）
        public struct WindowEntry
        {
            public string Title;
            public string Process;
            public string ExePath;
        }

        // 枚举桌面上当前可见的窗口（有标题、够大、不是自己）
        public static System.Collections.Generic.List<WindowEntry> GetWindows()
        {
            var list = new System.Collections.Generic.List<WindowEntry>();
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Native.EnumWindows((h, l) =>
                {
                    try
                    {
                        if (!Native.IsWindowVisible(h)) return true;
                        RECT r;
                        if (!Native.GetWindowRect(h, out r)) return true;
                        if (r.Right - r.Left < 80 || r.Bottom - r.Top < 80) return true;
                        uint pid;
                        Native.GetWindowThreadProcessId(h, out pid);
                        var name = NameOfPid(pid);
                        if (name.Length == 0 || IsOwnProcess(name)) return true;
                        string title;
                        var sb = new StringBuilder(512);
                        Native.GetWindowText(h, sb, sb.Capacity);
                        title = sb.ToString().Trim();
                        if (title.Length == 0) return true;
                        if (!seen.Add(name + "\u0001" + title)) return true;
                        string exe = "";
                        try { exe = System.Diagnostics.Process.GetProcessById((int)pid).MainModule.FileName; } catch { }
                        list.Add(new WindowEntry { Title = title, Process = name, ExePath = exe });
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return list;
        }

        // 找目标进程的主窗口
        public static IntPtr FindWindow(string processPattern)
        {
            IntPtr found = IntPtr.Zero;
            IntPtr best = IntPtr.Zero;
            long bestArea = 0;
            try
            {
                Native.EnumWindows((h, l) =>
                {
                    try
                    {
                        if (!Native.IsWindowVisible(h)) return true;
                        RECT r;
                        if (!Native.GetWindowRect(h, out r)) return true;
                        long area = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
                        if (area < 50 * 50) return true;
                        uint pid;
                        Native.GetWindowThreadProcessId(h, out pid);
                        var name = NameOfPid(pid);
                        if (name.Length == 0 || IsOwnProcess(name)) return true;
                        if (!ProcMatch.NameMatches(name, processPattern)) return true;
                        // 取面积最大的那个窗口（主窗口通常最大）
                        if (area > bestArea) { bestArea = area; best = h; }
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
                found = best;
            }
            catch { }
            return found;
        }

        public static bool IsRunning(string processPattern)
        {
            return FindWindow(processPattern) != IntPtr.Zero;
        }

        // 把目标窗口切到前台（最小化先还原）
        public static bool Activate(string processPattern, out string message)
        {
            message = "";
            IntPtr hwnd = FindWindow(processPattern);
            if (hwnd == IntPtr.Zero)
            {
                message = "没找到该游戏的可切换窗口（进程没运行，或窗口还没创建）";
                return false;
            }
            try
            {
                if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, 9 /* SW_RESTORE */);
                else Native.ShowWindow(hwnd, 5 /* SW_SHOW */);

                // 前台权限：临时把本线程输入挂到当前前台线程
                uint dummy;
                uint fgThread = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out dummy);
                uint curThread = Native.GetCurrentThreadId();
                bool attached = false;
                try { if (fgThread != 0 && fgThread != curThread) attached = Native.AttachThreadInput(curThread, fgThread, true); } catch { }

                Native.SetForegroundWindow(hwnd);
                if (attached) { try { Native.AttachThreadInput(curThread, fgThread, false); } catch { } }
                if (Native.GetForegroundWindow() != hwnd) { try { Native.SwitchToThisWindow(hwnd, true); } catch { } }

                if (Native.GetForegroundWindow() == hwnd) { message = "已切到目标窗口"; return true; }
                message = "已尝试切换，但系统拒绝把窗口提到前台";
                return false;
            }
            catch (Exception e)
            {
                message = "切换失败: " + e.Message;
                return false;
            }
        }
    }
}
