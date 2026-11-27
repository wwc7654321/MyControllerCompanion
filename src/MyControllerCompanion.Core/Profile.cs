using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace MyControllerCompanion.Core
{
    public sealed class Mapping
    {
        public double Deadzone { get; set; } = 0.22;
        public string MoveKeys { get; set; } = "wasd";          // wasd / arrows / both
        public bool DpadMove { get; set; } = true;
        public bool StickMove { get; set; } = true;
        public bool AimWithRightStick { get; set; } = true;   // 摇杆控鼠标总开关
        public string MouseStick { get; set; } = "right";      // right / left：哪个摇杆控鼠标（桌面配置用 left）
        public bool RelativeMouse { get; set; } = false;        // true=相对移动，false=绝对定位
        public double MouseSpeed { get; set; } = 900;           // 相对模式推满时每秒像素
        public string WheelStick { get; set; } = "none";        // 兼容旧字段：none / left / right：哪个摇杆滚轮（上下+左右）
        // 每根摇杆的作用：空=按旧字段推导；none/mouse/wheel/wasd/arrows/both
        public string LeftStick { get; set; } = "";
        public string RightStick { get; set; } = "";
        public double WheelSpeed { get; set; } = 8;             // 推满时每秒滚轮格数
        public bool KeyRepeat { get; set; } = true;             // 长按键盘键是否自动重复（像按住方向键）
        public double AimSmoothingMin { get; set; } = 0.03;
        public double AimSmoothingMax { get; set; } = 1.0;
        public double AimRadiusMin { get; set; } = 90;
        public double AimRadiusMax { get; set; } = 900;
        public int AimMargin { get; set; } = 40;
        // 组合键：这些按钮同时按住 N 秒后触发一次全局开关。写法 按键+按键@秒，例如 Start+Back@1。
        // 留空 = 不用组合键。分享键在很多驱动上读不到，组合键是绕开它的办法。
        public string PauseCombo { get; set; } = "";
        public int PollMs { get; set; } = 8;

        public string A { get; set; } = "Space";
        public string B { get; set; } = "Enter";
        public string X { get; set; } = "MouseLeft";
        public string Y { get; set; } = "E";
        public string LB { get; set; } = "WheelUp";
        public string RB { get; set; } = "WheelDown";
        public string LT { get; set; } = "LShift";
        public string RT { get; set; } = "MouseRight";
        public string Start { get; set; } = "Esc";
        public string Back { get; set; } = "Tab";
        public string L3 { get; set; } = "None";
        public string R3 { get; set; } = "None";
        public string Guide { get; set; } = "None";
        public string DUp { get; set; } = "None";
        public string DDown { get; set; } = "None";
        public string DLeft { get; set; } = "None";
        public string DRight { get; set; } = "None";

        public static readonly string[] ButtonNames = new[]
        {
            "A","B","X","Y","LB","RB","LT","RT","Start","Back","L3","R3","Guide","DUp","DDown","DLeft","DRight"
        };

        public string GetButton(string name) => (string)GetType().GetProperty(name).GetValue(this, null);

        public void SetButton(string name, string value) => GetType().GetProperty(name).SetValue(this, value, null);

        // 复制一份独立的映射方案（全部字段都是值类型/字符串，浅拷贝即足够；
        // 以后若加了 List/对象字段，这里必须改成逐项深拷贝）
        public Mapping Clone() => (Mapping)MemberwiseClone();
    }

    public sealed class Profile
    {
        public string Name { get; set; } = "";
        public string MatchMode { get; set; } = "Process";   // Process / Desktop / Fullscreen
        public string ProcessName { get; set; } = "";   // 可带 '*' 前缀通配
        public string WindowTitle { get; set; } = "";   // 可选：窗口名再限定一层（可带 '*'，留空=只看进程）
        public string ExePath { get; set; } = "";
        public string GameExe { get; set; } = "";   // sidecar 用：监控这个 exe 的进程，退了就自动退出
        public bool Enabled { get; set; } = true;
        // 游戏自带手柄支持时用：命中这条配置就完全不注入（也不回退到桌面/全屏兜底）
        public bool NoInject { get; set; } = false;
        // 非空时实时跟随指定独立来源配置的整套映射方案；来源名是配置列表中的唯一显示名
        public string MappingSource { get; set; } = "";
        public Mapping Map { get; set; } = new Mapping();
    }

    // 摇杆作用：鼠标 / 滚轮 / 移动键（WASD、方向键或两者）。
    // 新配置写 LeftStick/RightStick；旧配置没这两个字段时按原开关+下拉推导，保证老 profiles.json 行为不变。
    public static class StickRoles
    {
        public const string None = "none", Mouse = "mouse", Wheel = "wheel", Wasd = "wasd", Arrows = "arrows", Both = "both";

        public static string Normalize(string role)
        {
            switch ((role ?? "").Trim().ToLowerInvariant())
            {
                case "mouse": return Mouse;
                case "wheel": return Wheel;
                case "wasd": return Wasd;
                case "arrows": return Arrows;
                case "both": return Both;
                default: return None;
            }
        }

        public static string MoveRole(string moveKeys)
        {
            string k = (moveKeys ?? "wasd").Trim().ToLowerInvariant();
            return k == "arrows" ? Arrows : k == "both" ? Both : Wasd;
        }

        public static string Of(Mapping m, bool left)
        {
            if (m == null) return None;
            string explicitRole = left ? m.LeftStick : m.RightStick;
            if (!string.IsNullOrEmpty(explicitRole)) return Normalize(explicitRole);

            // 旧配置推导：滚轮优先于鼠标（与旧引擎一致）
            string wheel = (m.WheelStick ?? "none").Trim().ToLowerInvariant();
            bool aim = m.AimWithRightStick;
            bool mouseLeft = aim && string.Equals((m.MouseStick ?? "right").Trim(), "left", StringComparison.OrdinalIgnoreCase);
            bool mouseRight = aim && !mouseLeft;
            if (left)
            {
                if (wheel == "left") return Wheel;
                if (mouseLeft) return Mouse;
                if (m.StickMove) return MoveRole(m.MoveKeys);
            }
            else
            {
                if (wheel == "right") return Wheel;
                if (mouseRight) return Mouse;
            }
            return None;
        }

        // 把角色写回旧字段，供映射图/旧版本等仍读旧字段的代码使用
        public static void SyncLegacy(Mapping m)
        {
            if (m == null) return;
            string l = Of(m, true);
            string r = Of(m, false);
            m.StickMove = l == Wasd || l == Arrows || l == Both || r == Wasd || r == Arrows || r == Both;
            bool mouse = l == Mouse || r == Mouse;
            m.AimWithRightStick = mouse;
            if (mouse) m.MouseStick = l == Mouse ? "left" : "right";
            m.WheelStick = l == Wheel ? "left" : r == Wheel ? "right" : "none";
        }
    }

    public static class ProfileMapping
    {        // 实时跟随只允许指向独立来源；缺失/非法/循环来源时退回目标配置自身快照。
        public static Mapping EffectiveMap(Profile profile, IList<Profile> profiles)
        {
            if (profile == null) return null;
            string sourceName = profile.MappingSource ?? "";
            if (sourceName.Length == 0 || profiles == null) return profile.Map ?? new Mapping();
            foreach (var source in profiles)
            {
                if (!ReferenceEquals(source, profile)
                    && string.Equals(source.Name, sourceName, StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrEmpty(source.MappingSource))
                    return source.Map ?? new Mapping();
            }
            return profile.Map ?? new Mapping();
        }
    }

    // 动作语法：可选前缀 [seq]（顺序按），末尾可跟 (pulse:N,间隔) 或 @秒。
    //   (pulse:N,间隔) 点按 N 次就停；pulse:0 = 长按连发
    //   @秒            按住期间一直重复：按下立刻点一次，之后每 N 秒一次，松开才停
    public sealed class KeyAction
    {
        public bool Seq;
        public readonly List<string> Tokens = new List<string>();
        public int PulseCount = -1;         // -1 无；0 长按连发；>0 点按次数
        public bool PulseForever;           // @秒：按住期间不限次数
        public int PulseIntervalMs = 2000;
        public bool HasPulse => PulseCount >= 0 || PulseForever;

        // 透传：这个按钮不注入任何键/鼠标，让游戏自己去读手柄。
        // 行为上等于留空或 None，但写在框里能一眼看出「是故意放过的」，示意图里也会标成「透传」。
        public static bool IsPass(string spec)
        {
            var a = (spec ?? "").Trim();
            return a.Equals("Pass", StringComparison.OrdinalIgnoreCase)
                || a.Equals("Passthrough", StringComparison.OrdinalIgnoreCase)
                || a.Equals("Ignore", StringComparison.OrdinalIgnoreCase)
                || a == "透传";
        }

        public static KeyAction Parse(string spec)
        {
            var a = new KeyAction();
            string s = ActionSyntax.Normalize(spec);
            if (s.StartsWith("[seq]", StringComparison.OrdinalIgnoreCase)) { a.Seq = true; s = s.Substring(5).Trim(); }
            // 末尾 @秒：复用组合键的写法。按住期间每 N 秒触发一次，不限次数。
            var hold = System.Text.RegularExpressions.Regex.Match(s,
                @"@\s*([0-9]+(?:\.[0-9]+)?\s*(?:ms|s)?)\s*$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (hold.Success)
            {
                int ms;
                if (ActionSyntax.TryParseMs(hold.Groups[1].Value, out ms))
                {
                    a.PulseForever = true;
                    a.PulseIntervalMs = ms < 100 ? 100 : ms;
                    s = s.Substring(0, hold.Index).Trim();
                }
            }
            var m = System.Text.RegularExpressions.Regex.Match(s,
                @"\(\s*pulse\s*:\s*(\d+)\s*(?:,\s*(\d+)\s*(ms|s)?\s*)?\)\s*$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success)
            {
                // 显式写了次数就以它为准（@ 只当间隔读过）
                a.PulseForever = false;
                a.PulseCount = int.Parse(m.Groups[1].Value);
                if (m.Groups[2].Success)
                {
                    int v = int.Parse(m.Groups[2].Value);
                    a.PulseIntervalMs = (m.Groups[3].Success && m.Groups[3].Value.Equals("s", StringComparison.OrdinalIgnoreCase)) ? v * 1000 : v;
                }
                s = s.Substring(0, m.Index).Trim();
            }
            foreach (var raw in s.Split(new[] { '+', '&' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = raw.Trim();
                if (t.Length > 0 && !t.Equals("None", StringComparison.OrdinalIgnoreCase)) a.Tokens.Add(t);
            }
            return a;
        }
    }

    // 动作/组合键共用的写法解析：全角折半角、时长字符串换算毫秒
    public static class ActionSyntax
    {
        // 中文输入法下很容易打出全角字符（＠＋１），统一折成半角再解析
        public static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s.Trim())
            {
                if (c >= '！' && c <= '～') sb.Append((char)(c - 0xFEE0));
                else if (c == '　') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        // 时长写法：3 / 0.5 / 500ms / 2s
        public static bool TryParseMs(string text, out int ms)
        {
            ms = 0;
            string d = Normalize(text);
            if (d.Length == 0) return false;
            double v;
            if (d.EndsWith("ms", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(d.Substring(0, d.Length - 2).Trim(), out ms)) return false;
            }
            else if (d.EndsWith("s", StringComparison.OrdinalIgnoreCase))
            {
                if (!double.TryParse(d.Substring(0, d.Length - 1).Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v)) return false;
                ms = (int)Math.Round(v * 1000);
            }
            else
            {
                if (!double.TryParse(d, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v)) return false;
                ms = (int)Math.Round(v * 1000);
            }
            return ms >= 0;
        }
    }

    public sealed class AppSettings
    {
        public bool SingleInstance { get; set; } = true;
    }

    public static class SettingsStore
    {
        public static string DefaultFile() => Path.Combine(ProfilesStore.DefaultDir(), "settings.json");

        public static AppSettings Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
                    if (s != null) return s;
                }
            }
            catch { }
            return new AppSettings();
        }

        public static void Save(string path, AppSettings s)
        {
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }
    }

    public static class ProfilesStore
    {        private static string _dirCache;

        // 配置跟着软件走：优先放 exe 同目录（整个文件夹拷走即可带走配置）。
        // 只有 exe 目录写不进去（比如装在 Program Files）才退回 %APPDATA%\MyControllerCompanion。
        public static string DefaultDir()
        {
            if (_dirCache != null) return _dirCache;
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            if (IsWritable(exeDir)) { _dirCache = exeDir; return _dirCache; }
            try
            {
                var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyControllerCompanion");
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                _dirCache = d;
            }
            catch
            {
                _dirCache = exeDir;
            }
            return _dirCache;
        }

        private static bool IsWritable(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".mycontrollercompanion-writetest");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        // 老版本把配置存在 %APPDATA%\MyControllerCompanion：新位置没有配置时搬过来一次，别让人丢了配置
        private static void ImportLegacyIfMissing()
        {
            try
            {
                string target = Path.Combine(DefaultDir(), "profiles.json");
                if (File.Exists(target)) return;
                string legacyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyControllerCompanion");
                if (string.Equals(Path.GetFullPath(legacyDir), Path.GetFullPath(DefaultDir()), StringComparison.OrdinalIgnoreCase)) return;
                foreach (var name in new[] { "profiles.json", "settings.json" })
                {
                    string src = Path.Combine(legacyDir, name);
                    string dst = Path.Combine(DefaultDir(), name);
                    if (!File.Exists(src) || File.Exists(dst)) continue;
                    File.Copy(src, dst);
                }
            }
            catch { }
        }

        public static string DefaultFile()
        {
            ImportLegacyIfMissing();
            return Path.Combine(DefaultDir(), "profiles.json");
        }

        public static List<Profile> Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    var list = JsonSerializer.Deserialize<List<Profile>>(json);
                    if (list != null)
                    {
                        foreach (var p in list) if (p.Map == null) p.Map = new Mapping();
                        return list;
                    }
                }
            }
            catch (Exception ex)
            {
                // 反序列化失败会把配置静默变成空列表，这里落一份错误文件便于定位
                try { File.WriteAllText(path + ".error.log", DateTime.Now.ToString("s") + " " + ex); } catch { }
            }
            return new List<Profile>();
        }

        public static void Save(string path, List<Profile> list)
        {
            var opt = new JsonSerializerOptions { WriteIndented = true };
            var json = JsonSerializer.Serialize(list, opt);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, json);
        }
    }
}
