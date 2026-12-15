using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Tray
{
    // 手柄按键 / 键盘热区的一个可视化条目
    internal sealed class VPart
    {
        public string Id;          // A / B / LB / LS / DUp ...
        public string Caption;     // 图上显示的名字
        public string Action;      // Space / J+K / 鼠标左键 ...
        public Color Color;
        public string Group;       // left / mid / right（图例三栏）
        public string MouseKind;   // 鼠标动作原始类型：mouseleft / mouseright / ...
        public string LinkNote;    // 顺序组合键：连线旁标注前面的键（如 Alt）
        public bool Pass;          // 显式透传：进图例但不点亮按钮
        public List<string> Keys = new List<string>();
    }

    internal sealed class VKey
    {
        public string Id;
        public string Label;
        public float X, Y, W, H;   // 单位 u
    }

    /// <summary>
    /// 映射可视化：上半键盘（按区域框出用到的键），下半 Xbox One 手柄，中间连线。
    /// 全部矢量绘制，按控件实际大小等比缩放，不依赖任何外部图片。
    /// </summary>
    public sealed class MapVisual : Control
    {
        private const float DesignW = 580f;
        private const float DesignH = 680f;

        private static readonly Color CBg = Color.White;
        private static readonly Color CLine = Color.FromArgb(0xE1, 0xE5, 0xEA);
        private static readonly Color CText = Color.FromArgb(0x2B, 0x2F, 0x36);
        private static readonly Color CSub = Color.FromArgb(0x7A, 0x82, 0x8D);
        private static readonly Color CKey = Color.FromArgb(0xF7, 0xF8, 0xFA);
        private static readonly Color CKeyEdge = Color.FromArgb(0xD8, 0xDD, 0xE4);
        private static readonly Color CKeyText = Color.FromArgb(0x5B, 0x63, 0x6E);
        private static readonly Color CUnmapped = Color.FromArgb(0xDF, 0xE3, 0xE8);

        // 区域色（和手柄上的部件同色）
        private static readonly Color CLS = Color.FromArgb(0xB8, 0x86, 0x0B);   // 左摇杆 黄
        private static readonly Color CDPad = Color.FromArgb(0x11, 0x77, 0x77); // 十字键 青
        private static readonly Color CABXY = Color.FromArgb(0x2F, 0x7D, 0x32);  // ABXY 绿
        private static readonly Color CShoulder = Color.FromArgb(0x5B, 0x4B, 0xC4); // LB/RB 紫
        private static readonly Color CTrigger = Color.FromArgb(0xB0, 0x34, 0x27);  // LT/RT 红
        private static readonly Color CMenu = Color.FromArgb(0x24, 0x5F, 0xB8);     // Start/Back 蓝
        private static readonly Color CAim = Color.FromArgb(0xC2, 0x66, 0x00);      // 右摇杆/鼠标 橙

        private readonly List<VPart> _parts = new List<VPart>();
        private readonly List<VKey> _layout = BuildLayout();
        private readonly FontFamily _family;
        private string _title = "";
        private bool _active;
        private bool _dim;
        private Mapping _map;                                  // 当前配置的映射（空槽/拖拽判据要用）
        private readonly HashSet<string> _emptySlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 拖拽：从键盘键块拖到手柄按钮上建立映射
        private string _dragKey;        // 图上键块的 id（绘制幽灵键用）
        private string _dragAction;     // 真正写进配置的动作名（ActionOfKeyId 换算）
        private bool _dragArmed, _dragging;
        private Point _dragFrom, _dragPt;

        // 拖拽落点：key = 被拖的键名，button = 目标按钮名（A / RT / DUp …）
        public event Action<string, string> KeyAssigned;

        // 拖的是哪颗键但写不进配置（符号键等引擎不认的动作）时抛一下，让主窗口提示
        public event Action<string> KeyRejected;
        // 点空白槽：让主窗口弹键名候选
        public event Action<string> SlotClicked;
        // 绘制层用的摇杆功能标记（与 BuildParts 的判定保持一致）
        private bool _mouseLeft, _mouseRight, _wheelLeft, _wheelRight;
        // 实时输入快照（手柄检测器）
        private PadInput _live;
        private bool _liveOk;

        public MapVisual()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = CBg;
            _family = ResolveFamily();
        }

        private static FontFamily ResolveFamily()
        {
            foreach (var name in new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI" })
            {
                try { return new FontFamily(name); } catch { }
            }
            return SystemFonts.MessageBoxFont.FontFamily;
        }

        public void SetProfile(string name, Mapping map, bool active)
        {
            _title = name ?? "";
            _active = active;
            _map = map;
            string roleL = StickRoles.Of(map, true);
            string roleR = StickRoles.Of(map, false);
            _mouseLeft = roleL == StickRoles.Mouse;
            _mouseRight = roleR == StickRoles.Mouse;
            _wheelLeft = roleL == StickRoles.Wheel;
            _wheelRight = roleR == StickRoles.Wheel;
            _parts.Clear();
            if (map != null) BuildParts(map, _parts);
            RefreshEmptySlots();
            Invalidate();
        }

        // 哪些按钮当前没有映射：图上画成虚线空槽，可点、可把键拖进去
        private void RefreshEmptySlots()
        {
            _emptySlots.Clear();
            if (_map == null) return;
            foreach (var bn in Mapping.ButtonNames)
            {
                // 十字键被设成「移动键」时四个方向不单独可映射
                if (_map.DpadMove && (bn == "DUp" || bn == "DDown" || bn == "DLeft" || bn == "DRight")) continue;
                string v = _map.GetButton(bn);
                if (string.IsNullOrEmpty(v) || v.Equals("None", StringComparison.OrdinalIgnoreCase))
                    _emptySlots.Add(bn);
            }
        }

        // 不注入的配置：把映射图整体压暗，避免让人以为这些键位还在生效
        public void SetDim(bool dim)
        {
            if (_dim == dim) return;
            _dim = dim;
            Invalidate();
        }

        // 实时手柄输入：映射图兼当手柄检测器（按了哪个键、摇杆扳了多少都画出来）
        public void SetLive(PadInput input)
        {
            // 摇杆有细微抖动，变化太小就不重绘
            bool changed = input.Connected != _live.Connected
                || input.Buttons != _live.Buttons
                || input.LeftTrigger != _live.LeftTrigger
                || input.RightTrigger != _live.RightTrigger
                || Math.Abs(input.LeftX - _live.LeftX) > 1200
                || Math.Abs(input.LeftY - _live.LeftY) > 1200
                || Math.Abs(input.RightX - _live.RightX) > 1200
                || Math.Abs(input.RightY - _live.RightY) > 1200;
            if (!changed && _liveOk) return;
            _live = input;
            _liveOk = true;
            Invalidate();
        }

        private bool Live(uint bit) => _liveOk && _live.Connected && (_live.Buttons & bit) != 0;

        // ---------------- 模型 ----------------

        private static bool IsMouseAction(string a)
        {
            if (string.IsNullOrEmpty(a)) return false;
            a = a.Trim().ToUpperInvariant();
            return a == "MOUSELEFT" || a == "MOUSERIGHT" || a == "MOUSEMIDDLE" || a == "MOUSEMID" || a == "MMB"
                || a == "MOUSEX1" || a == "MOUSEX2" || a == "MOUSEBACK" || a == "MOUSEFORWARD" || a == "X1" || a == "X2"
                || a == "WHEELUP" || a == "WHEELDOWN";
        }

        private static string MouseText(string a)
        {
            a = (a ?? "").Trim().ToLowerInvariant();
            if (a == "mouseleft") return "鼠标左键";
            if (a == "mouseright") return "鼠标右键";
            if (a == "mousemiddle" || a == "mousemid" || a == "mmb") return "鼠标中键";
            if (a == "mousex1" || a == "mouseback" || a == "x1") return "侧键1（后退）";
            if (a == "mousex2" || a == "mouseforward" || a == "x2") return "侧键2（前进）";
            if (a == "wheelup") return "滚轮上";
            if (a == "wheeldown") return "滚轮下";
            return "鼠标";
        }

        // 动作名 -> 键盘键位 id；不是键盘动作返回 null
        private static string KeyIdOf(string action)
        {
            if (string.IsNullOrWhiteSpace(action)) return null;
            string u = action.Trim().ToUpperInvariant();
            switch (u)
            {
                case "NONE": return null;
                case "SPACE": return "Space";
                case "ESC":
                case "ESCAPE": return "Esc";
                case "TAB": return "Tab";
                case "ENTER":
                case "RETURN": return "Enter";
                case "BACKSPACE": return "Bksp";
                case "SHIFT":
                case "LSHIFT":
                case "LEFT": return "LShift";
                case "RSHIFT":
                case "RIGHTSHIFT": return "RShift";
                case "CTRL":
                case "CONTROL": return "Ctrl";
                case "ALT": return "Alt";
                case "UP":
                case "ARROWUP": return "Up";
                case "DOWN":
                case "ARROWDOWN": return "Down";
                case "ARROWLEFT": return "Left";
                case "ARROWRIGHT": return "Right";
                case "MENU":
                case "APPS":
                case "CONTEXTMENU": return "Menu";
                case "NUMLOCK": return "NumLock";
                case "NUMDIV": return "NumDiv";
                case "NUMMUL": return "NumMul";
                case "NUMSUB": return "NumSub";
                case "NUMADD": return "NumAdd";
                case "NUMENTER": return "NumEnter";
                case "NUMDOT": return "NumDot";
                case "NUM0": return "Num0";
                case "NUM1": return "Num1";
                case "NUM2": return "Num2";
                case "NUM3": return "Num3";
                case "NUM4": return "Num4";
                case "NUM5": return "Num5";
                case "NUM6": return "Num6";
                case "NUM7": return "Num7";
                case "NUM8": return "Num8";
                case "NUM9": return "Num9";
                case "MOUSELEFT":
                case "MOUSERIGHT":
                case "WHEELUP":
                case "WHEELDOWN": return null;
            }
            if (u.Length == 1 && ((u[0] >= 'A' && u[0] <= 'Z') || (u[0] >= '0' && u[0] <= '9'))) return u;
            return null;
        }

        // 图上的键块 id → 写进键位框的动作名。这两张表不是一回事，别把 id 直接当动作写：
        // 图上用短名（Bksp / Alt2 / Left），动作名必须是引擎认的那套（Backspace / Alt / ArrowLeft）。
        // 返回 null = 这颗键没有对应的注入动作（符号键、大写锁定），拖拽要直接拒绝，
        // 否则写进去的是引擎不认识的词，配置看着有值、实际什么都不发。
        internal static string ActionOfKeyId(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            switch (id)
            {
                case "Esc": return "Esc";
                case "Bksp": return "Backspace";
                case "Tab": return "Tab";
                case "Enter": return "Enter";
                case "Space": return "Space";
                case "Caps": return null;
                case "LShift": return "LShift";
                case "RShift": return "RShift";
                case "Ctrl":
                case "Ctrl2": return "Ctrl";
                case "Alt":
                case "Alt2": return "Alt";
                case "Menu": return "Menu";
                case "Left": return "ArrowLeft";    // 引擎里「Left」是左 Shift，方向键必须写 ArrowLeft
                case "Right": return "ArrowRight";
                case "Up": return "ArrowUp";
                case "Down": return "ArrowDown";
                case "NumLock": return "NumLock";
                case "NumDiv": return "NumDiv";
                case "NumMul": return "NumMul";
                case "NumSub": return "NumSub";
                case "NumAdd": return "NumAdd";
                case "NumEnter": return "NumEnter";
                case "NumDot": return "NumDot";
            }
            if (id.Length == 1)
            {
                char c = id[0];
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return id;
            }
            // 小键盘数字：Num0 … Num9
            if (id.Length == 4 && id.StartsWith("Num", StringComparison.Ordinal) && id[3] >= '0' && id[3] <= '9') return id;
            return null;   // 符号键（` - = [ ] \ ; ' , . /）
        }

        // 自检用：图上一共画了哪些键（含小键盘），逐个核对 id→动作名这张表
        internal static List<string> AllKeyIdsForTest()
        {
            var list = new List<string>();
            foreach (var k in BuildLayout()) list.Add(k.Id);
            return list;
        }

        // 特殊动作的可读名（None/普通键返回 null，走原路径）
        private static string SpecialLabel(string action)
        {
            string a = (action ?? "").Trim().ToLowerInvariant();
            if (a == "setenable") return "启用此配置";
            if (a == "setdisable") return "禁用此配置";
            if (a == "trigenable" || a == "triggerenable" || a == "toggleenable") return "切换启用";
            if (MapperEngine.IsPauseToggleAction(a)) return "暂停开关";
            return null;
        }

        private static List<string> KeysOf(string action)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(action)) return list;
            var act = KeyAction.Parse(action);
            var tokens = act.Tokens;
            if (tokens.Count == 0) return list;
            // 顺序按 / pulse：只把最后一个键连到键盘上（前面的键写在连线旁）
            if (act.Seq || act.HasPulse) tokens = new List<string> { tokens[tokens.Count - 1] };
            foreach (var raw in tokens)
            {
                var id = KeyIdOf(raw);
                if (id != null && !list.Contains(id)) list.Add(id);
            }
            return list;
        }

        private static string LastToken(string action)
        {
            var act = KeyAction.Parse(action);
            return act.Tokens.Count > 0 ? act.Tokens[act.Tokens.Count - 1] : "";
        }

        private static void BuildParts(Mapping m, List<VPart> parts)
        {
            void Btn(string id, string cap, string action, Color c, string grp)
            {
                // 显式透传：图例里标成「透传」，但不当成「有映射」高亮（游戏直接读手柄）
                if (KeyAction.IsPass(action))
                {
                    parts.Add(new VPart
                    {
                        Id = id,
                        Caption = cap,
                        Action = "透传",
                        Color = Color.FromArgb(0x8A, 0x92, 0x9E),
                        Group = grp,
                        Pass = true
                    });
                    return;
                }
                var act = KeyAction.Parse(action);
                string last = act.Tokens.Count > 0 ? act.Tokens[act.Tokens.Count - 1] : "";
                // 特殊动作不注入按键，改的是配置状态/全局开关：图例里标出动作名，也不拉键盘连线
                string special = SpecialLabel(action);
                if (special != null)
                {
                    parts.Add(new VPart
                    {
                        Id = id,
                        Caption = cap,
                        Action = special,
                        Color = Color.FromArgb(0x3E, 0x6E, 0x8E),
                        Group = grp
                    });
                    return;
                }
                bool mouse = IsMouseAction(last);
                var keys = KeysOf(action);
                if (!mouse && keys.Count == 0) return;   // None / 未设置：不进入图例
                parts.Add(new VPart
                {
                    Id = id,
                    Caption = cap,
                    Action = mouse ? MouseText(last) : action.Trim(),
                    MouseKind = mouse ? last.Trim().ToLowerInvariant() : null,
                    LinkNote = act.Seq && act.Tokens.Count > 1
                        ? string.Join("+", act.Tokens.GetRange(0, act.Tokens.Count - 1)) : null,
                    Color = c,
                    Group = grp,
                    Keys = keys
                });
            }

            Btn("A", "A", m.A, CABXY, "right");
            Btn("B", "B", m.B, CABXY, "right");
            Btn("X", "X", m.X, CABXY, "right");
            Btn("Y", "Y", m.Y, CABXY, "right");
            Btn("LB", "LB", m.LB, CShoulder, "left");
            Btn("RB", "RB", m.RB, CShoulder, "right");
            Btn("LT", "LT", m.LT, CTrigger, "left");
            Btn("RT", "RT", m.RT, CTrigger, "right");
            Btn("Back", "Back", m.Back, CMenu, "mid");
            // 中央的指南键（Xbox 标）不可映射，但图上画了，图例里也列出来凑齐三个
            parts.Add(new VPart
            {
                Id = "Guide",
                Caption = "指南键",
                Action = "—",
                Color = Color.FromArgb(0x8A, 0x92, 0x9E),
                Group = "mid"
            });
            Btn("Start", "Start", m.Start, CMenu, "mid");
            Btn("L3", "L3", m.L3, CLS, "left");
            Btn("R3", "R3", m.R3, CAim, "right");
            Btn("Guide", "Guide", m.Guide, Color.FromArgb(0x4E, 0x57, 0x63), "mid");
            if (m.DpadMove)
            {
                // 十字键被设成「移动键」时，四个方向合成一个部件、只拉一条线到键位簇
                string mkm = (m.MoveKeys ?? "wasd").Trim().ToLowerInvariant();
                bool wasdOut = mkm != "arrows";
                bool arrowOut = mkm == "arrows" || mkm == "both";
                string act = mkm == "arrows" ? "方向键" : mkm == "both" ? "WASD+方向键" : "WASD";
                var keys = new List<string>();
                if (wasdOut) keys.AddRange(new[] { "W", "A", "S", "D" });
                if (arrowOut) keys.AddRange(new[] { "Up", "Down", "Left", "Right" });
                parts.Add(new VPart { Id = "DPad", Caption = "十字键", Action = act, Color = CDPad, Group = "left", Keys = keys });
            }
            else
            {
                Btn("DUp", "↑", m.DUp, CDPad, "left");
                Btn("DDown", "↓", m.DDown, CDPad, "left");
                Btn("DLeft", "←", m.DLeft, CDPad, "left");
                Btn("DRight", "→", m.DRight, CDPad, "left");
            }

            // 摇杆：作用由每根摇杆自己的角色决定（移动 / 鼠标 / 滚轮）
            string roleL = StickRoles.Of(m, true);
            string roleR = StickRoles.Of(m, false);
            bool mouseOnLeft = roleL == StickRoles.Mouse;
            bool aimOnRight = roleR == StickRoles.Mouse;
            bool wheelOnLeft = roleL == StickRoles.Wheel;
            bool wheelOnRight = roleR == StickRoles.Wheel;
            bool leftMove = roleL == StickRoles.Wasd || roleL == StickRoles.Arrows || roleL == StickRoles.Both;
            bool rightMove = roleR == StickRoles.Wasd || roleR == StickRoles.Arrows || roleR == StickRoles.Both;

            void AddMovePart(string id, string caption, string role, Color color, string group)
            {
                var keys = new List<string>();
                if (role != StickRoles.Arrows) keys.AddRange(new[] { "W", "A", "S", "D" });
                if (role == StickRoles.Arrows || role == StickRoles.Both) keys.AddRange(new[] { "Up", "Down", "Left", "Right" });
                parts.Add(new VPart { Id = id, Caption = caption, Action = MoveRoleText(role), Color = color, Group = group, Keys = keys });
            }

            if (mouseOnLeft) parts.Add(new VPart { Id = "LS", Caption = "左摇杆", Action = "鼠标", Color = CLS, Group = "left" });
            else if (wheelOnLeft) parts.Add(new VPart { Id = "LS", Caption = "左摇杆", Action = "滚轮", Color = CLS, Group = "left" });
            else if (leftMove) AddMovePart("LS", "左摇杆", roleL, CLS, "left");

            if (aimOnRight) parts.Add(new VPart { Id = "RS", Caption = "右摇杆", Action = "鼠标", Color = CAim, Group = "right" });
            else if (wheelOnRight) parts.Add(new VPart { Id = "RS", Caption = "右摇杆", Action = "滚轮", Color = CAim, Group = "right" });
            else if (rightMove) AddMovePart("RS", "右摇杆", roleR, CAim, "right");
        }

        private static string MoveRoleText(string role)
        {
            if (role == StickRoles.Arrows) return "方向键";
            if (role == StickRoles.Both) return "WASD+方向键";
            return "WASD";
        }

        // ---------------- 键盘布局（单位 u，1u = 一个标准键宽；整宽 16u） ----------------

        private static List<VKey> BuildLayout()
        {
            var L = new List<VKey>();
            void K(string id, string label, float x, float y, float w)
            {
                L.Add(new VKey { Id = id, Label = label, X = x, Y = y, W = w, H = 1f });
            }
            void K2(string id, string label, float x, float y, float w, float h)
            {
                L.Add(new VKey { Id = id, Label = label, X = x, Y = y, W = w, H = h });
            }

            K("Esc", "Esc", 0f, 0f, 1.25f);
            K("`", "`", 1.25f, 0f, 1f);
            string[] digits = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };
            for (int i = 0; i < digits.Length; i++) K(digits[i], digits[i], 2.25f + i, 0f, 1f);
            K("-", "-", 12.25f, 0f, 1f);
            K("=", "=", 13.25f, 0f, 1f);
            K("Bksp", "⌫", 14.25f, 0f, 1.75f);

            K("Tab", "Tab", 0f, 1f, 1.5f);
            string[] qwerty = { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P" };
            for (int i = 0; i < qwerty.Length; i++) K(qwerty[i], qwerty[i], 1.5f + i, 1f, 1f);
            K("[", "[", 11.5f, 1f, 1f);
            K("]", "]", 12.5f, 1f, 1f);
            K("\\", "\\", 13.5f, 1f, 2.5f);

            K("Caps", "Caps", 0f, 2f, 1.75f);
            string[] asdf = { "A", "S", "D", "F", "G", "H", "J", "K", "L" };
            for (int i = 0; i < asdf.Length; i++) K(asdf[i], asdf[i], 1.75f + i, 2f, 1f);
            K(";", ";", 10.75f, 2f, 1f);
            K("'", "'", 11.75f, 2f, 1f);
            K("Enter", "Enter", 12.75f, 2f, 3.25f);

            K("LShift", "Shift", 0f, 3f, 2.25f);
            string[] zxcv = { "Z", "X", "C", "V", "B", "N", "M" };
            for (int i = 0; i < zxcv.Length; i++) K(zxcv[i], zxcv[i], 2.25f + i, 3f, 1f);
            K(",", ",", 9.25f, 3f, 1f);
            K(".", ".", 10.25f, 3f, 1f);
            K("/", "/", 11.25f, 3f, 1f);
            K("RShift", "Shift", 12.25f, 3f, 3.75f);

            K("Ctrl", "Ctrl", 0f, 4f, 1.25f);
            K("Alt", "Alt", 1.25f, 4f, 1.25f);
            K("Space", "", 2.5f, 4f, 6.5f);
            K("Alt2", "Alt", 9f, 4f, 1f);
            K("Ctrl2", "Ctrl", 10f, 4f, 1f);
            K("Menu", "▤", 11f, 4f, 1f);   // 右侧「菜单键」：Win 下无名，常用 ▤ / ☰ 表示
            K("Left", "←", 12f, 4f, 1f);
            K("Up", "↑", 13f, 4f, 1f);
            K("Down", "↓", 14f, 4f, 1f);
            K("Right", "→", 15f, 4f, 1f);

            // 小键盘：单独一列区域，放在主键区右侧
            const float nx = 16.3f;
            K("NumLock", "N", nx, 0f, 1.2f);
            K("NumDiv", "/", nx + 1.2f, 0f, 1f);
            K("NumMul", "*", nx + 2.2f, 0f, 1f);
            K("NumSub", "-", nx + 3.2f, 0f, 1f);
            K("Num7", "7", nx, 1f, 1f); K("Num8", "8", nx + 1f, 1f, 1f); K("Num9", "9", nx + 2f, 1f, 1f);
            K2("NumAdd", "+", nx + 3.2f, 1f, 1f, 2f);
            K("Num4", "4", nx, 2f, 1f); K("Num5", "5", nx + 1f, 2f, 1f); K("Num6", "6", nx + 2f, 2f, 1f);
            K("Num1", "1", nx, 3f, 1f); K("Num2", "2", nx + 1f, 3f, 1f); K("Num3", "3", nx + 2f, 3f, 1f);
            K2("NumEnter", "↵", nx + 3.2f, 3f, 1f, 2f);
            K2("Num0", "0", nx, 4f, 2f, 1f);
            K("NumDot", ".", nx + 2f, 4f, 1f);

            return L;
        }

        // ---------------- 绘制 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            DrawCore(e.Graphics, Width, Height);
            // 不注入的配置：压暗整张图并写明原因，避免误以为这些键位还在生效
            if (_dim)
            {
                using (var br = new SolidBrush(Color.FromArgb(160, 240, 240, 240)))
                    e.Graphics.FillRectangle(br, ClientRectangle);
                DrawCenterText(e.Graphics, "此配置不注入（游戏自带手柄）", 12f, CSub);
            }
        }

        // 离屏渲染（自检 / 导出图片用），不依赖控件当前尺寸
        public Bitmap RenderImage(int w, int h)
        {
            var bmp = new Bitmap(Math.Max(80, w), Math.Max(80, h));
            using (var g = Graphics.FromImage(bmp))
                DrawCore(g, bmp.Width, bmp.Height);
            return bmp;
        }

        private void DrawCore(Graphics g, int width, int height)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(BackColor);
            using (var pen = new Pen(CLine)) g.DrawRectangle(pen, 0, 0, width - 1, height - 1);

            if (_parts.Count == 0 && string.IsNullOrEmpty(_title))
            {
                DrawCenterText(g, "选中左侧的配置，这里会画出键位映射", 11f, CSub);
                return;
            }

            float k = Math.Min(width / DesignW, height / DesignH);
            if (k <= 0.05f) return;
            float ox = (width - DesignW * k) / 2f;
            float oy = (height - DesignH * k) / 2f;

            var save = g.Save();
            g.TranslateTransform(ox, oy);
            g.ScaleTransform(k, k);

            DrawHeader(g);

            var clusterLinks = new List<KeyValuePair<RectangleF, VPart>>();
            DrawKeyboard(g, out float kbBottom, clusterLinks);

            var anchors = ControllerAnchors();
            var cb = ControllerBox();

            // 先画机身与按键，最后画连线：连线盖在图标上，避免中键/Y/菜单键把线挡掉
            DrawControllerBody(g, cb);
            DrawControllerRegions(g, cb);
            DrawControllerDetails(g, cb);
            DrawLinks(g, clusterLinks, anchors, kbBottom);
            DrawEmptySlots(g);

            DrawLegend(g);
            DrawDragGhost(g, k, ox, oy);
            g.Restore(save);
        }

        private static void DrawCenterText(Graphics g, string text, float px, Color c, FontStyle style = FontStyle.Regular)
        {
            using (var f = new Font(SystemFonts.MessageBoxFont.FontFamily, px, style, GraphicsUnit.Pixel))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (var br = new SolidBrush(c))
            {
                g.DrawString(text, f, br, new RectangleF(8, 8, Math.Max(10, g.VisibleClipBounds.Width - 16), Math.Max(10, g.VisibleClipBounds.Height - 16)), sf);
            }
        }

        private Font F(float px, FontStyle style = FontStyle.Regular)
        {
            return new Font(_family, px, style, GraphicsUnit.Pixel);
        }

        private void DrawHeader(Graphics g)
        {
            const string hint = "键盘色块 = 手柄按键    连线 = 同一个按钮    按下实时高亮";
            float hintW;
            using (var hf = F(10.5f)) hintW = g.MeasureString(hint, hf).Width;
            using (var hf = F(10.5f))
            using (var br = new SolidBrush(CSub))
            using (var sf = new StringFormat { Alignment = StringAlignment.Far })
                g.DrawString(hint, hf, br, new RectangleF(DesignW - 12f - hintW - 6f, 11f, hintW + 6f, 16f), sf);

            float maxTitle = DesignW - 22f - hintW - (_active ? 62f : 8f);
            string t = string.IsNullOrEmpty(_title) ? "映射图" : _title;
            float used;
            using (var f = F(16f, FontStyle.Bold))
            using (var br = new SolidBrush(CText))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(t, f, br, new RectangleF(10f, 7f, maxTitle, 22f), sf);
                used = Math.Min(maxTitle, g.MeasureString(t, f).Width);
            }

            if (_active)
            {
                var badge = new RectangleF(10f + used + 8f, 10f, 46f, 17f);
                using (var p = Rounded(badge, 8f))
                using (var br = new SolidBrush(Color.FromArgb(0xE6, 0xF4, 0xEA)))
                using (var pen = new Pen(Color.FromArgb(0x2E, 0x7D, 0x32)))
                {
                    g.FillPath(br, p);
                    g.DrawPath(pen, p);
                }
                using (var f = F(10f))
                using (var br = new SolidBrush(Color.FromArgb(0x2E, 0x7D, 0x32)))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("生效中", f, br, badge, sf);
            }
        }

        // 键盘 + 每个区域每个连续色块
        private void DrawKeyboard(Graphics g, out float bottom, List<KeyValuePair<RectangleF, VPart>> links)
        {
            bool useNumpad;
            float u, kbx, kby, kbW, kbH;
            var rects = KeyRects(out useNumpad, out u, out kbx, out kby, out kbW, out kbH);

            using (var p = Rounded(new RectangleF(kbx - 8f, kby - 8f, kbW + 16f, kbH + 16f), 8f))
            using (var br = new SolidBrush(Color.FromArgb(0xFA, 0xFB, 0xFC)))
            using (var pen = new Pen(CLine))
            {
                g.FillPath(br, p);
                g.DrawPath(pen, p);
            }

            // 每个键属于哪些按钮（可能一个键被多个按钮共用，例如 J 同时是 B 和 X）
            var keyParts = new Dictionary<string, List<VPart>>();
            foreach (var part in _parts)
            {
                foreach (var key in part.Keys)
                {
                    string id = key;   // Alt / Alt2 各自高亮：左 Alt 映射不再把右 Alt 一起点亮
                    if (!rects.ContainsKey(id)) continue;
                    if (!keyParts.TryGetValue(id, out var list)) { list = new List<VPart>(); keyParts[id] = list; }
                    if (!list.Contains(part)) list.Add(part);
                }
            }

            // 同一个区域内相邻的键合成一块，分别框出来并各拉一条线
            var clusters = BuildClusters(rects, u);
            foreach (var c in clusters)
            {
                using (var p = Rounded(c.Box, 6f))
                using (var br = new SolidBrush(Color.FromArgb(26, c.Color)))
                    g.FillPath(br, p);
                foreach (var part in c.Parts)
                    links.Add(new KeyValuePair<RectangleF, VPart>(c.Box, part));
            }

            // 键帽
            foreach (var k in _layout)
            {
                if (!useNumpad && k.Id.StartsWith("Num", StringComparison.OrdinalIgnoreCase)) continue;
                var r = rects[k.Id];
                List<VPart> owners = null;
                if (k.Id != "Alt2" && k.Id != "Ctrl2") keyParts.TryGetValue(k.Id, out owners);
                else if (k.Id == "Alt2") keyParts.TryGetValue("Alt", out owners);
                else keyParts.TryGetValue("Ctrl", out owners);
                bool used = owners != null && owners.Count > 0;
                Color accent = used ? owners[0].Color : CKeyEdge;

                using (var p = Rounded(r, 4f))
                using (var br = new SolidBrush(used ? Mix(Color.White, accent, 0.16) : CKey))
                using (var pen = new Pen(used ? accent : CKeyEdge, used ? 1.6f : 1f))
                {
                    g.FillPath(br, p);
                    g.DrawPath(pen, p);
                }

                if (!string.IsNullOrEmpty(k.Label))
                {
                    using (var f = F(used ? 12f : 11f, used ? FontStyle.Bold : FontStyle.Regular))
                    using (var br = new SolidBrush(used ? Mix(Color.Black, accent, 0.55) : CKeyText))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(k.Label, f, br, used ? new RectangleF(r.X, r.Y + 8f, r.Width, r.Height - 8f) : r, sf);
                }

                // 键帽角上标出对应的手柄按钮（B/X 这种一个键两个按钮的用 / 连起来）
                if (used)
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var o in owners)
                    {
                        string sc = ShortCaption(o);
                        if (string.IsNullOrEmpty(sc)) continue;
                        if (sb.Length > 0) sb.Append('/');
                        sb.Append(sc);
                    }
                    if (sb.Length > 0)
                    {
                        string cap = sb.ToString();
                        bool wide = r.Width > 20f && !string.IsNullOrEmpty(k.Label);
                        using (var f = F(wide ? 8.5f : 9.5f, FontStyle.Bold))
                        using (var br = new SolidBrush(accent))
                        {
                            var sz = g.MeasureString(cap, f);
                            RectangleF textRect;
                            if (wide)
                            {
                                textRect = new RectangleF(r.Right - 3f - sz.Width, r.Y + 2f, sz.Width, sz.Height);
                                using (var sf = new StringFormat { Alignment = StringAlignment.Far })
                                    g.DrawString(cap, f, br, new RectangleF(r.X, r.Y + 2f, r.Width - 3f, 10f), sf);
                            }
                            else
                            {
                                textRect = new RectangleF(r.X + (r.Width - sz.Width) / 2f,
                                                          r.Y + (r.Height - sz.Height) / 2f, sz.Width, sz.Height);
                                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                                    g.DrawString(cap, f, br, r, sf);
                            }

                            // 单个面键的角标套个圆圈：一眼看出它是手柄上的圆按钮
                            if (owners.Count == 1 && IsFaceId(owners[0].Id))
                            {
                                float rad = Math.Max(sz.Height, sz.Width) * 0.52f + 0.5f;
                                var ctr = new PointF(textRect.X + sz.Width / 2f, textRect.Y + sz.Height / 2f);
                                using (var pen = new Pen(accent, 1.2f))
                                    g.DrawEllipse(pen, ctr.X - rad, ctr.Y - rad, rad * 2f, rad * 2f);
                            }
                        }
                    }
                }
            }

            // 区域外框最后画，压在键帽之上
            foreach (var c in clusters)
            {
                using (var p = Rounded(c.Box, 6f))
                using (var pen = new Pen(c.Color, 1.6f) { DashStyle = DashStyle.Dash })
                    g.DrawPath(pen, p);
            }

            bottom = kby + kbH + 8f;
        }

        private static bool IsFaceId(string id)
        {
            return id == "A" || id == "B" || id == "X" || id == "Y";
        }

        private static string ShortCaption(VPart p)
        {
            switch (p.Id)
            {
                case "LS": return "";     // 摇杆靠色块+连线表达，键帽上再标 LS 太吵
                case "RS": return "";
                case "Start": return "≡";
                case "Back": return "⧉";
                default: return p.Caption;
            }
        }

        private sealed class VCluster
        {
            public RectangleF Box;
            public Color Color;
            public List<string> Keys = new List<string>();
            public List<VPart> Parts = new List<VPart>();
            public bool Contains(string key) { return Keys.Contains(key); }
        }

        // 每个按钮自己的键聚成块（键集合完全相同的按钮合并，例如 B 和 X 都写到 J）；
        // 返回的每块各自连一条线到对应按钮，所以「A=空格、B=F、Y=C」不会被并成一个大框。
        private List<VCluster> BuildClusters(Dictionary<string, RectangleF> rects, float u)
        {
            var result = new List<VCluster>();

            var groups = new List<KeyValuePair<List<string>, List<VPart>>>();
            foreach (var part in _parts)
            {
                if (part.Keys.Count == 0) continue;
                var keys = new List<string>();
                foreach (var k in part.Keys)
                    if (rects.ContainsKey(k) && !keys.Contains(k)) keys.Add(k);
                if (keys.Count == 0) continue;
                keys.Sort(StringComparer.Ordinal);

                bool merged = false;
                foreach (var g in groups)
                {
                    if (SameKeys(g.Key, keys)) { g.Value.Add(part); merged = true; break; }
                }
                if (!merged)
                    groups.Add(new KeyValuePair<List<string>, List<VPart>>(keys, new List<VPart> { part }));
            }

            foreach (var g in groups)
            {
                foreach (var members in SplitAdjacent(g.Key, rects, u))
                {
                    var box = rects[members[0]];
                    foreach (var id in members) box = RectangleF.Union(box, rects[id]);
                    box.Inflate(u * 0.10f, u * 0.10f);

                    var cluster = new VCluster { Box = box, Color = g.Value[0].Color };
                    cluster.Keys.AddRange(members);
                    foreach (var part in g.Value)
                    {
                        bool inThis = false;
                        foreach (var k in part.Keys) if (members.Contains(k)) { inThis = true; break; }
                        if (inThis) cluster.Parts.Add(part);
                    }
                    if (cluster.Parts.Count > 0) result.Add(cluster);
                }
            }
            return result;
        }

        private static bool SameKeys(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            return true;
        }

        // 把一组键按「相邻」拆成若干连通块
        private static List<List<string>> SplitAdjacent(List<string> keys, Dictionary<string, RectangleF> rects, float u)
        {
            var result = new List<List<string>>();
            var used = new bool[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                if (used[i]) continue;
                var members = new List<string>();
                var queue = new Queue<int>();
                queue.Enqueue(i);
                used[i] = true;
                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    string id = keys[cur];
                    members.Add(id);
                    var probe = rects[id];
                    probe.Inflate(u * 0.12f, u * 0.12f);
                    for (int j = 0; j < keys.Count; j++)
                    {
                        if (used[j]) continue;
                        if (!probe.IntersectsWith(rects[keys[j]])) continue;
                        used[j] = true;
                        queue.Enqueue(j);
                    }
                }
                result.Add(members);
            }
            return result;
        }

        // ---------------- 连线 ----------------

        // 锚点直接用参考图的原始坐标（x 右增，y 下增），绘制时统一映射到设计框
        private static readonly Dictionary<string, PointF> AnchorSvg = new Dictionary<string, PointF>
        {
            { "LS", new PointF(142.145f, 211.103f) },
            { "L3", new PointF(142.145f, 211.103f) },
            { "DUp", new PointF(220.300f, 271.000f) },
            { "DDown", new PointF(220.300f, 340.000f) },
            { "DLeft", new PointF(184.200f, 305.460f) },
            { "DRight", new PointF(256.400f, 305.460f) },
            { "DPad", new PointF(220.300f, 305.460f) },
            { "A", new PointF(438.047f, 252.192f) },
            { "B", new PointF(479.100f, 212.094f) },
            { "X", new PointF(399.932f, 212.094f) },
            { "Y", new PointF(438.047f, 173.997f) },
            { "LB", new PointF(165.000f, 140.000f) },
            { "RB", new PointF(415.000f, 140.000f) },
            { "LT", new PointF(150.000f, 106.000f) },
            { "RT", new PointF(430.000f, 106.000f) },
            { "Start", new PointF(332.146f, 212.094f) },
            { "Back", new PointF(249.019f, 212.094f) },
            { "RS", new PointF(365.299f, 300.669f) },
            { "R3", new PointF(365.299f, 300.669f) },
            { "Guide", new PointF(290.022f, 148.208f) },
        };

        // 连线末端避让量（设计像素）：让线停在按钮外沿，而不是被按钮盖住中心
        private static readonly Dictionary<string, float> AnchorTrim = new Dictionary<string, float>
        {
            { "LS", 40f }, { "L3", 40f }, { "RS", 35f }, { "R3", 35f }, { "Guide", 26f },
            { "DPad", 31f },   // 十字键半臂长 = 手柄宽*70/549.1*0.52 ≈ 28，再留 3px 别压到边上
            { "A", 17f }, { "B", 17f }, { "X", 17f }, { "Y", 17f },
            { "Start", 10f }, { "Back", 10f },
            { "LB", 11f }, { "RB", 11f }, { "LT", 12f }, { "RT", 12f },
        };

        // 宽条形按钮的半宽/半高（图标定位用）
        private static readonly Dictionary<string, PointF> AnchorHalf = new Dictionary<string, PointF>
        {
            { "LB", new PointF(46.7f, 8.4f) }, { "RB", new PointF(46.7f, 8.4f) },
            { "LT", new PointF(32.1f, 9.2f) }, { "RT", new PointF(32.1f, 9.2f) },
        };

        private RectangleF ControllerBox()
        {
            // 比例取自参考图 549.1 : 386.942 ≈ 1.419
            const float w = 420f;
            const float h = 296f;
            return new RectangleF((DesignW - w) / 2f, 250f, w, h);
        }

        private Dictionary<string, PointF> ControllerAnchors()
        {
            var box = ControllerBox();
            var d = new Dictionary<string, PointF>();
            foreach (var kv in AnchorSvg)
                d[kv.Key] = SvgPt(box, kv.Value.X, kv.Value.Y);
            return d;
        }

        // 自检用：打印每条连线的起止点，便于确认「线从哪出发、停在哪」
        internal static Action<string> Trace;

        private void DrawLinks(Graphics g, List<KeyValuePair<RectangleF, VPart>> links, Dictionary<string, PointF> anchors, float kbBottom)
        {
            foreach (var link in links)
            {
                var box = link.Key;
                var part = link.Value;
                if (!anchors.TryGetValue(part.Id, out var target)) continue;
                var start = new PointF(box.Left + box.Width / 2f, box.Bottom);
                // 线头停在按钮边缘：按钮是后画的，停在中心会被按钮盖掉最后一截
                float trim = AnchorTrim.TryGetValue(part.Id, out var t) ? t : 0f;
                var end = new PointF(target.X, target.Y - trim);
                if (Trace != null)
                    Trace(string.Format("link part={0} start=({1:F1},{2:F1}) end=({3:F1},{4:F1}) trim={5:F0} " +
                                        "box=({6:F1},{7:F1},{8:F1}x{9:F1}) keys={10}",
                        part.Id, start.X, start.Y, end.X, end.Y, trim, box.Left, box.Top, box.Width, box.Height,
                        string.Join("+", part.Keys)));
                float dy = Math.Max(24f, end.Y - start.Y);
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(start, new PointF(start.X, start.Y + dy * 0.45f),
                                         new PointF(end.X, end.Y - dy * 0.45f), end);

                    // 整条线都画实线：之前键盘范围内裁成淡点线，视觉上就像被键帽盖住了
                    using (var pen = new Pen(Color.FromArgb(200, part.Color), 1.8f))
                        g.DrawPath(pen, path);
                }
                using (var br = new SolidBrush(Color.FromArgb(210, part.Color)))
                using (var p = Rounded(new RectangleF(start.X - 2.6f, start.Y - 2.6f, 5.2f, 5.2f), 2.6f))
                    g.FillPath(br, p);

                // 顺序组合键：只连最后一个键，前面的键写在连线旁
                if (!string.IsNullOrEmpty(part.LinkNote))
                {
                    var mid = new PointF((start.X + end.X) / 2f, (start.Y + end.Y) / 2f);
                    using (var f = F(10f, FontStyle.Bold))
                    using (var br = new SolidBrush(Color.FromArgb(220, part.Color)))
                        g.DrawString(part.LinkNote, f, br, mid.X + 5f, mid.Y - 13f);
                }
            }
        }

        // ---------------- 手柄 ----------------

        private Dictionary<string, VPart> MappedParts()
        {
            var d = new Dictionary<string, VPart>();
            foreach (var p in _parts) if (!p.Pass) d[p.Id] = p;
            return d;
        }

        // 机身层：扳机 + 机身（连线画在它上面）
        private void DrawControllerBody(Graphics g, RectangleF box)
        {
            using (var body = BuildBody(box))
            using (var br = new LinearGradientBrush(new RectangleF(box.X, box.Y, box.Width, box.Height),
                                                    Color.FromArgb(0xF4, 0xF6, 0xF9), Color.FromArgb(0xCF, 0xD5, 0xDD), 90f))
            using (var pen = new Pen(Color.FromArgb(0xA4, 0xAC, 0xB8), 1.6f))
            {
                g.FillPath(br, body);
                g.DrawPath(pen, body);
            }

            // 扳机 / 肩键必须在连线之前画，否则别的键的连线会被它们盖住
            float s = box.Width / SvgW;
            var mapped = MappedParts();
            DrawTrigger(g, SvgPt(box, 150f, 106f), s * 84f, s * 24f, "LT", mapped.ContainsKey("LT"), LiveTrigger(true), LiveTriggerOn(true));
            DrawTrigger(g, SvgPt(box, 430f, 106f), s * 84f, s * 24f, "RT", mapped.ContainsKey("RT"), LiveTrigger(false), LiveTriggerOn(false));
            DrawBumper(g, SvgPt(box, 165f, 140f), s * 122f, s * 22f, "LB", mapped.ContainsKey("LB"), Live(0x0100));
            DrawBumper(g, SvgPt(box, 415f, 140f), s * 122f, s * 22f, "RB", mapped.ContainsKey("RB"), Live(0x0200));
        }

        // ---------------- 手柄上的区域框（和键盘上的同色色块对应） ----------------

        private PointF PartCenter(VPart p, RectangleF box)
        {
            var a = AnchorSvg[p.Id];
            return SvgPt(box, a.X, a.Y);
        }

        private static void PartHalf(VPart p, out float hw, out float hh)
        {
            if (AnchorHalf.TryGetValue(p.Id, out var half)) { hw = half.X; hh = half.Y; return; }
            float tr = AnchorTrim.TryGetValue(p.Id, out var t) ? t : 12f;
            hw = hh = tr;
        }

        // 实体控件：摇杆按下和摇杆是同一个部件；十字键四个方向是同一个部件
        private static string ControlKey(string id)
        {
            switch (id)
            {
                case "L3": return "LS";
                case "R3": return "RS";
                case "DUp":
                case "DDown":
                case "DLeft":
                case "DRight": return "DPad";
                default: return id;
            }
        }

        // 同色按钮按位置聚簇，每簇画一个虚线框；键盘上同色的色块 = 这里的框
        private void DrawControllerRegions(Graphics g, RectangleF box)
        {
            var byColor = new Dictionary<Color, List<VPart>>();
            foreach (var p in _parts)
            {
                if (!AnchorSvg.ContainsKey(p.Id)) continue;
                if (!byColor.TryGetValue(p.Color, out var list)) { list = new List<VPart>(); byColor[p.Color] = list; }
                list.Add(p);
            }

            const float near = 90f;
            foreach (var kv in byColor)
            {
                var items = kv.Value;
                var used = new bool[items.Count];
                for (int i = 0; i < items.Count; i++)
                {
                    if (used[i]) continue;
                    var group = new List<VPart>();
                    var queue = new Queue<int>();
                    queue.Enqueue(i); used[i] = true;
                    while (queue.Count > 0)
                    {
                        int cur = queue.Dequeue();
                        group.Add(items[cur]);
                        var pc = PartCenter(items[cur], box);
                        for (int j = 0; j < items.Count; j++)
                        {
                            if (used[j]) continue;
                            var qc = PartCenter(items[j], box);
                            float dx = qc.X - pc.X, dy = qc.Y - pc.Y;
                            if (dx * dx + dy * dy <= near * near) { used[j] = true; queue.Enqueue(j); }
                        }
                    }

                    // 只有同一个实体按键（左摇杆、肩键、扳机键等）就不要框了
                    var controls = new HashSet<string>();
                    foreach (var p in group) controls.Add(ControlKey(p.Id));
                    if (controls.Count <= 1) continue;

                    DrawRegionFrame(g, box, group, kv.Key);
                }
            }
        }

        private void DrawRegionFrame(Graphics g, RectangleF box, List<VPart> group, Color color)
        {
            if (group.Count == 0) return;

            // ABXY 四个面键本身是菱形排布，框也画成菱形，比矩形贴合
            bool faceFour = false;
            if (group.Count == 4)
            {
                int n = 0;
                for (int i = 0; i < group.Count; i++)
                {
                    string id = group[i].Id;
                    if (id == "A" || id == "B" || id == "X" || id == "Y") n++;
                }
                faceFour = n == 4;
            }

            if (faceFour)
            {
                float cx = 0f, cy = 0f;
                for (int i = 0; i < group.Count; i++) { var c = PartCenter(group[i], box); cx += c.X; cy += c.Y; }
                cx /= group.Count;
                cy /= group.Count;

                float d = 0f;
                for (int i = 0; i < group.Count; i++)
                {
                    var c = PartCenter(group[i], box);
                    PartHalf(group[i], out float hw, out float hh);
                    float dx = c.X - cx, dy = c.Y - cy;
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy) + Math.Max(hw, hh) + 8f;
                    if (dist > d) d = dist;
                }

                var diamond = new[]
                {
                    new PointF(cx - d, cy), new PointF(cx, cy - d),
                    new PointF(cx + d, cy), new PointF(cx, cy + d),
                };
                using (var pen = new Pen(Color.FromArgb(165, color), 1.5f) { DashStyle = DashStyle.Dash })
                    g.DrawPolygon(pen, diamond);
                return;
            }

            var c0 = PartCenter(group[0], box);
            PartHalf(group[0], out float hw0, out float hh0);
            var r = new RectangleF(c0.X - hw0, c0.Y - hh0, hw0 * 2f, hh0 * 2f);
            for (int i = 1; i < group.Count; i++)
            {
                var c = PartCenter(group[i], box);
                PartHalf(group[i], out float hw, out float hh);
                r = RectangleF.Union(r, new RectangleF(c.X - hw, c.Y - hh, hw * 2f, hh * 2f));
            }
            r.Inflate(7f, 7f);
            using (var p = Rounded(r, 10f))
            using (var pen = new Pen(Color.FromArgb(165, color), 1.5f) { DashStyle = DashStyle.Dash })
                g.DrawPath(pen, p);
        }

        // 按键层：肩键/摇杆/十字键/ABXY/菜单键（盖住连线末端）
        private void DrawControllerDetails(Graphics g, RectangleF box)
        {
            float s = box.Width / SvgW;
            var mapped = MappedParts();
            Color Accent(string id) { return mapped.TryGetValue(id, out var p) ? p.Color : CUnmapped; }

            PointF lsC = SvgPt(box, 142.145f, 211.103f);
            PointF rsC = SvgPt(box, 365.299f, 300.669f);
            float lsR = s * 49.1f, rsR = s * 43.0f;
            DrawStick(g, lsC, lsR, Accent("LS"), mapped.ContainsKey("LS"), _mouseLeft || _wheelLeft,
                _live.LeftX, _live.LeftY, Live(0x0040));
            DrawStick(g, rsC, rsR, Accent("RS"), mapped.ContainsKey("RS"), _mouseRight || _wheelRight,
                _live.RightX, _live.RightY, Live(0x0080));
            // 摇杆功能的图形标记：控鼠标画光标；滚轮画鼠标中键/滚轮
            DrawStickGlyph(g, lsC, lsR, Accent("LS"), _mouseLeft, _wheelLeft);
            DrawStickGlyph(g, rsC, rsR, Accent("RS"), _mouseRight, _wheelRight);

            bool dpad = mapped.ContainsKey("DUp") || mapped.ContainsKey("DDown")
                     || mapped.ContainsKey("DLeft") || mapped.ContainsKey("DRight")
                     || mapped.ContainsKey("DPad");
            DrawDpad(g, SvgPt(box, 220.3f, 305.46f), s * 70f, dpad,
                Live(0x0001), Live(0x0002), Live(0x0004), Live(0x0008));

            float r = s * 18.77f;
            DrawFaceButton(g, SvgPt(box, 438.047f, 173.997f), r, "Y", Color.FromArgb(0xD8, 0xA6, 0x00), mapped.ContainsKey("Y"), Live(0x8000));
            DrawFaceButton(g, SvgPt(box, 399.932f, 212.094f), r, "X", Color.FromArgb(0x2A, 0x6F, 0xC4), mapped.ContainsKey("X"), Live(0x4000));
            DrawFaceButton(g, SvgPt(box, 479.100f, 212.094f), r, "B", Color.FromArgb(0xC0, 0x3A, 0x28), mapped.ContainsKey("B"), Live(0x2000));
            DrawFaceButton(g, SvgPt(box, 438.047f, 252.192f), r, "A", Color.FromArgb(0x3F, 0x7D, 0x2E), mapped.ContainsKey("A"), Live(0x1000));

            DrawSmallButton(g, SvgPt(box, 249.019f, 212.094f), s * 9.8f, false, mapped.ContainsKey("Back"), Live(0x0020));
            DrawSmallButton(g, SvgPt(box, 332.146f, 212.094f), s * 9.8f, true, mapped.ContainsKey("Start"), Live(0x0010));

            DrawGuide(g, SvgPt(box, 290.022f, 148.208f), s * 26f, Live(0x0400));

            // 部件名（未映射时也标出来，方便认出这是什么）
            using (var f = F(9f))
            using (var br = new SolidBrush(CSub))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                var p1 = SvgPt(box, 142f, 279f);
                g.DrawString("左摇杆", f, br, new RectangleF(p1.X - 40f, p1.Y - 6f, 80f, 13f), sf);
                var p2 = SvgPt(box, 220f, 356f);
                g.DrawString("十字键", f, br, new RectangleF(p2.X - 40f, p2.Y - 6f, 80f, 13f), sf);
                var p3 = SvgPt(box, 365f, 360f);
                g.DrawString("右摇杆", f, br, new RectangleF(p3.X - 40f, p3.Y - 6f, 80f, 13f), sf);
            }

            // 鼠标类映射没有键盘键、拉不出连线，改成在按钮左上角画个小鼠标图标
            foreach (var part in _parts)
            {
                if (string.IsNullOrEmpty(part.MouseKind)) continue;
                if (!AnchorSvg.TryGetValue(part.Id, out var ap)) continue;
                var c = SvgPt(box, ap.X, ap.Y);
                PointF ip;
                if (AnchorHalf.TryGetValue(part.Id, out var half))
                    ip = new PointF(c.X - half.X - 7f, c.Y - half.Y - 8f);          // 宽条：放到左端外上方
                else
                {
                    float tr = AnchorTrim.TryGetValue(part.Id, out var t0) ? t0 : 12f;
                    ip = new PointF(c.X - tr * 0.95f, c.Y - tr * 0.95f);            // 圆按钮：贴左上角
                }
                DrawMouseIcon(g, ip, part.Color, part.MouseKind);
            }
        }

        // 扳机被按下的比例直接画成填充：一眼看出扳了多少
        private float LiveTrigger(bool left) => _liveOk && _live.Connected ? (left ? _live.LeftTrigger / 255f : _live.RightTrigger / 255f) : 0f;
        private bool LiveTriggerOn(bool left) => _liveOk && _live.Connected && (left ? _live.LeftTrigger : _live.RightTrigger) > 30;

        private void DrawTrigger(Graphics g, PointF c, float w, float h, string label, bool on, float fill, bool pressed)
        {
            float hw = w / 2f;
            float top = c.Y - h * 0.55f;
            float bot = c.Y + h * 0.45f;

            using (var p = new GraphicsPath())
            {
                // 上缘大弧 = 扳机前缘；下缘略鼓，藏在机身里
                p.AddBezier(new PointF(c.X - hw, bot),
                            new PointF(c.X - hw * 1.03f, top + h * 0.38f),
                            new PointF(c.X - hw * 0.50f, top - h * 0.10f),
                            new PointF(c.X, top - h * 0.16f));
                p.AddBezier(new PointF(c.X, top - h * 0.16f),
                            new PointF(c.X + hw * 0.50f, top - h * 0.10f),
                            new PointF(c.X + hw * 1.03f, top + h * 0.38f),
                            new PointF(c.X + hw, bot));
                p.AddBezier(new PointF(c.X + hw, bot),
                            new PointF(c.X + hw * 0.45f, bot + h * 0.14f),
                            new PointF(c.X - hw * 0.45f, bot + h * 0.14f),
                            new PointF(c.X - hw, bot));
                p.CloseFigure();

                using (var br = new SolidBrush(on ? Mix(Color.White, CTrigger, 0.34) : Color.FromArgb(0xE0, 0xE4, 0xEA)))
                using (var pen = new Pen(on ? CTrigger : Color.FromArgb(0xBF, 0xC5, 0xCE), 1.4f))
                {
                    g.FillPath(br, p);
                    g.DrawPath(pen, p);
                }

                // 扳机行程：从底部往上填充
                if (fill > 0.02f)
                {
                    var pb = p.GetBounds();
                    var save = g.Save();
                    g.SetClip(p);
                    using (var fb = new SolidBrush(Color.FromArgb(150, CTrigger)))
                        g.FillRectangle(fb, pb.Left, pb.Bottom - pb.Height * fill, pb.Width, pb.Height * fill);
                    g.Restore(save);
                }
                if (pressed)
                {
                    using (var pen = new Pen(Mix(Color.Black, CTrigger, 0.15f), 2.2f))
                        g.DrawPath(pen, p);
                }
            }

            using (var f = F(9f, FontStyle.Bold))
            using (var br = new SolidBrush(on ? CTrigger : CSub))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(label, f, br, new RectangleF(c.X - hw, c.Y - h * 0.18f, w, h * 0.62f), sf);
        }

        private void DrawBumper(Graphics g, PointF c, float w, float h, string label, bool on, bool pressed)
        {
            var r = new RectangleF(c.X - w / 2f, c.Y - h / 2f, w, h);
            using (var p = Rounded(r, h * 0.42f))
            using (var br = new SolidBrush(on ? Mix(Color.White, CShoulder, 0.30) : Color.FromArgb(0xE4, 0xE7, 0xEC)))
            using (var pen = new Pen(on ? CShoulder : Color.FromArgb(0xC3, 0xC9, 0xD1), 1.4f))
            {
                g.FillPath(br, p);
                g.DrawPath(pen, p);
            }
            if (pressed)
            {
                var pr = r; pr.Inflate(2.5f, 2.5f);
                using (var p2 = Rounded(pr, pr.Height * 0.42f))
                using (var pen = new Pen(Mix(Color.Black, CShoulder, 0.15f), 2.2f))
                    g.DrawPath(pen, p2);
            }
            using (var f = F(9f, FontStyle.Bold))
            using (var br = new SolidBrush(on ? CShoulder : CSub))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(label, f, br, r, sf);
        }

        private static void DrawStick(Graphics g, PointF c, float r, Color accent, bool on, bool glyph,
            short dx, short dy, bool pressed)
        {
            using (var br = new SolidBrush(Color.FromArgb(0xD7, 0xDC, 0xE4)))
            using (var pen = new Pen(Color.FromArgb(0xA2, 0xAA, 0xB6), 1.4f))
            {
                g.FillEllipse(br, c.X - r, c.Y - r, r * 2f, r * 2f);
                g.DrawEllipse(pen, c.X - r, c.Y - r, r * 2f, r * 2f);
            }
            using (var br = new SolidBrush(Color.FromArgb(0xF4, 0xF6, 0xF9)))
            using (var pen = new Pen(on ? accent : Color.FromArgb(0xB8, 0xBF, 0xC9), on ? 1.8f : 1.2f))
            {
                float ri = r * 0.56f;
                g.FillEllipse(br, c.X - ri, c.Y - ri, ri * 2f, ri * 2f);
                g.DrawEllipse(pen, c.X - ri, c.Y - ri, ri * 2f, ri * 2f);
            }
            if (pressed)
            {
                using (var pen = new Pen(Mix(Color.Black, accent, 0.15f), 2.2f))
                    g.DrawEllipse(pen, c.X - r - 2.5f, c.Y - r - 2.5f, (r + 2.5f) * 2f, (r + 2.5f) * 2f);
            }
            // 摇杆实际推杆位置：检测器最直观的一块
            if (dx != 0 || dy != 0)
            {
                float k = r * 0.66f;
                var pc = new PointF(c.X + dx / 32767f * k, c.Y - dy / 32767f * k);
                using (var pen = new Pen(Color.FromArgb(90, accent), 1.2f))
                    g.DrawLine(pen, c, pc);
                using (var br = new SolidBrush(accent))
                using (var pen = new Pen(Color.White, 1.4f))
                {
                    g.FillEllipse(br, pc.X - r * 0.16f, pc.Y - r * 0.16f, r * 0.32f, r * 0.32f);
                    g.DrawEllipse(pen, pc.X - r * 0.16f, pc.Y - r * 0.16f, r * 0.32f, r * 0.32f);
                }
            }
            else if (on && !glyph)
            {
                using (var br = new SolidBrush(accent))
                    g.FillEllipse(br, c.X - r * 0.20f, c.Y - r * 0.20f, r * 0.40f, r * 0.40f);
            }
        }

        // 摇杆上的功能标记：光标=控鼠标，鼠标轮廓+滚轮=滚轮
        private static void DrawStickGlyph(Graphics g, PointF c, float r, Color accent, bool mouse, bool wheel)
        {
            float s = r * 0.92f;
            if (mouse && wheel)
            {
                DrawCursorGlyph(g, new PointF(c.X - s * 0.26f, c.Y), s * 0.52f);
                DrawWheelGlyph(g, new PointF(c.X + s * 0.30f, c.Y), s * 0.46f, accent);
            }
            else if (mouse) DrawCursorGlyph(g, c, s * 0.66f);
            else if (wheel) DrawWheelGlyph(g, c, s * 0.60f, accent);
        }

        private static void DrawCursorGlyph(Graphics g, PointF c, float h)
        {
            float w = h * 0.68f;
            var pts = new[]
            {
                new PointF(c.X - w * 0.52f, c.Y - h * 0.50f),
                new PointF(c.X - w * 0.52f, c.Y + h * 0.40f),
                new PointF(c.X - w * 0.20f, c.Y + h * 0.14f),
                new PointF(c.X + w * 0.02f, c.Y + h * 0.48f),
                new PointF(c.X + w * 0.26f, c.Y + h * 0.36f),
                new PointF(c.X + w * 0.04f, c.Y + h * 0.00f),
                new PointF(c.X + w * 0.44f, c.Y - h * 0.04f)
            };
            using (var br = new SolidBrush(Color.White))
            using (var pen = new Pen(Color.FromArgb(0x33, 0x38, 0x40), Math.Max(1f, h * 0.08f)))
            {
                g.FillPolygon(br, pts);
                g.DrawPolygon(pen, pts);
            }
        }

        private static void DrawWheelGlyph(Graphics g, PointF c, float h, Color accent)
        {
            float w = h * 0.60f;
            using (var body = Rounded(new RectangleF(c.X - w * 0.5f, c.Y - h * 0.5f, w, h), w * 0.46f))
            using (var br = new SolidBrush(Color.White))
            using (var pen = new Pen(Color.FromArgb(0x33, 0x38, 0x40), Math.Max(1f, h * 0.08f)))
            {
                g.FillPath(br, body);
                g.DrawPath(pen, body);
            }
            using (var pen = new Pen(accent, Math.Max(1.2f, h * 0.11f)))
            {
                g.DrawLine(pen, c.X, c.Y - h * 0.30f, c.X, c.Y - h * 0.05f);
                g.DrawLine(pen, c.X - w * 0.18f, c.Y + h * 0.30f, c.X, c.Y + h * 0.42f);
                g.DrawLine(pen, c.X + w * 0.18f, c.Y + h * 0.30f, c.X, c.Y + h * 0.42f);
            }
        }

        private static void DrawDpad(Graphics g, PointF c, float size, bool on, bool up, bool down, bool left, bool right)
        {
            float a = size * 0.34f;   // 半臂宽
            float b = size * 0.52f;   // 半臂长
            var pts = new[]
            {
                new PointF(c.X - a, c.Y - b), new PointF(c.X + a, c.Y - b),
                new PointF(c.X + a, c.Y - a), new PointF(c.X + b, c.Y - a),
                new PointF(c.X + b, c.Y + a), new PointF(c.X + a, c.Y + a),
                new PointF(c.X + a, c.Y + b), new PointF(c.X - a, c.Y + b),
                new PointF(c.X - a, c.Y + a), new PointF(c.X - b, c.Y + a),
                new PointF(c.X - b, c.Y - a), new PointF(c.X - a, c.Y - a),
            };
            using (var br = new SolidBrush(on ? Mix(Color.White, CDPad, 0.30) : Color.FromArgb(0xE4, 0xE7, 0xEC)))
            using (var pen = new Pen(on ? CDPad : Color.FromArgb(0xC3, 0xC9, 0xD1), 1.4f))
            {
                g.FillPolygon(br, pts);
                g.DrawPolygon(pen, pts);
            }
            // 按下的方向亮起来
            using (var br = new SolidBrush(Color.FromArgb(235, CDPad)))
            {
                if (up) g.FillRectangle(br, c.X - a + 1f, c.Y - b + 1f, a * 2f - 2f, b - a - 2f);
                if (down) g.FillRectangle(br, c.X - a + 1f, c.Y + a + 1f, a * 2f - 2f, b - a - 2f);
                if (left) g.FillRectangle(br, c.X - b + 1f, c.Y - a + 1f, b - a - 2f, a * 2f - 2f);
                if (right) g.FillRectangle(br, c.X + a + 1f, c.Y - a + 1f, b - a - 2f, a * 2f - 2f);
            }
            using (var br = new SolidBrush(on ? CDPad : Color.FromArgb(0xA8, 0xAF, 0xB9)))
                g.FillEllipse(br, c.X - 2f, c.Y - 2f, 4f, 4f);
        }

        private void DrawFaceButton(Graphics g, PointF c, float r, string label, Color color, bool on, bool pressed)
        {
            Color fill = on ? color : Mix(Color.White, color, 0.24);
            using (var br = new SolidBrush(fill))
            using (var pen = new Pen(on ? Mix(Color.Black, color, 0.35) : Color.FromArgb(0xD5, 0xD9, 0xE0), 1f))
            {
                g.FillEllipse(br, c.X - r, c.Y - r, r * 2f, r * 2f);
                g.DrawEllipse(pen, c.X - r, c.Y - r, r * 2f, r * 2f);
            }
            if (pressed)
            {
                using (var pen = new Pen(Mix(Color.Black, color, 0.10f), 2.4f))
                    g.DrawEllipse(pen, c.X - r - 3f, c.Y - r - 3f, (r + 3f) * 2f, (r + 3f) * 2f);
            }
            using (var f = F(r * 1.05f, FontStyle.Bold))
            using (var br = new SolidBrush(on ? Color.White : Color.FromArgb(0x8A, 0x91, 0x9C)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(label, f, br, new RectangleF(c.X - r, c.Y - r, r * 2f, r * 2f), sf);
        }

        private static void DrawSmallButton(Graphics g, PointF c, float r, bool menu, bool on, bool pressed)
        {
            using (var br = new SolidBrush(on ? Mix(Color.White, CMenu, 0.35) : Color.FromArgb(0xE7, 0xEA, 0xEF)))
            using (var pen = new Pen(on ? CMenu : Color.FromArgb(0xC6, 0xCB, 0xD3), 1.2f))
            {
                g.FillEllipse(br, c.X - r, c.Y - r, r * 2f, r * 2f);
                g.DrawEllipse(pen, c.X - r, c.Y - r, r * 2f, r * 2f);
            }
            if (pressed)
            {
                using (var pen = new Pen(Mix(Color.Black, CMenu, 0.10f), 2f))
                    g.DrawEllipse(pen, c.X - r - 2.5f, c.Y - r - 2.5f, (r + 2.5f) * 2f, (r + 2.5f) * 2f);
            }
            using (var br = new SolidBrush(on ? CMenu : Color.FromArgb(0x93, 0x9A, 0xA5)))
            {
                if (menu)
                {
                    // ☰ 三条横线
                    for (int i = -1; i <= 1; i++)
                        g.FillRectangle(br, c.X - r * 0.5f, c.Y + i * (r * 0.36f) - 0.7f, r, 1.4f);
                }
                else
                {
                    // 两个套叠小方框（View 键）
                    g.FillRectangle(br, c.X - r * 0.55f, c.Y - r * 0.45f, r * 0.8f, r * 0.62f);
                    g.FillRectangle(br, c.X - r * 0.2f, c.Y - r * 0.15f, r * 0.8f, r * 0.62f);
                }
            }
        }


        private static void DrawGuide(Graphics g, PointF c, float r, bool pressed)
        {
            using (var br = new SolidBrush(pressed ? Mix(Color.White, Color.FromArgb(0x4E, 0x57, 0x63), 0.35) : Color.FromArgb(0xE4, 0xE8, 0xED)))
            using (var pen = new Pen(pressed ? Color.FromArgb(0x4E, 0x57, 0x63) : Color.FromArgb(0x9A, 0xA2, 0xAD), pressed ? 2.2f : 1.3f))
            {
                g.FillEllipse(br, c.X - r, c.Y - r, r * 2f, r * 2f);
                g.DrawEllipse(pen, c.X - r, c.Y - r, r * 2f, r * 2f);
            }
            // 简化 Xbox 标：内圈 + 中心点
            using (var pen = new Pen(Color.FromArgb(0x96, 0x9E, 0xAA), 1.5f))
                g.DrawEllipse(pen, c.X - r * 0.58f, c.Y - r * 0.58f, r * 1.16f, r * 1.16f);
            using (var br = new SolidBrush(Color.FromArgb(0x8A, 0x92, 0x9E)))
                g.FillEllipse(br, c.X - r * 0.20f, c.Y - r * 0.20f, r * 0.40f, r * 0.40f);
        }

        // 小鼠标图标：左键/右键点亮对应半区，滚轮画上下箭头
        private static void DrawMouseIcon(Graphics g, PointF c, Color color, string kind)
        {
            const float w = 11f, h = 15f;
            var r = new RectangleF(c.X - w / 2f, c.Y - h / 2f, w, h);
            using (var p = Rounded(r, w * 0.46f))
            using (var br = new SolidBrush(Color.FromArgb(34, color)))
            using (var pen = new Pen(color, 1.1f))
            {
                g.FillPath(br, p);
                g.DrawPath(pen, p);
            }

            float split = r.Y + h * 0.42f;
            using (var pen = new Pen(color, 0.9f))
            {
                g.DrawLine(pen, c.X, r.Y + 1.4f, c.X, split);
                g.DrawLine(pen, r.X + 1.4f, split, r.Right - 1.4f, split);
            }

            using (var br = new SolidBrush(color))
            {
                float bw = w / 2f - 2.2f, bh = h * 0.42f - 2.6f;
                if (kind == "mouseleft")
                    g.FillRectangle(br, r.X + 1.8f, r.Y + 1.6f, bw, bh);
                else if (kind == "mouseright")
                    g.FillRectangle(br, r.Right - 1.8f - bw, r.Y + 1.6f, bw, bh);
                else if (kind == "mousemiddle" || kind == "mousemid" || kind == "mmb")
                    g.FillRectangle(br, c.X - 1.7f, r.Y + 2.2f, 3.4f, h * 0.30f);
                else if (kind == "mousex1" || kind == "mouseback" || kind == "x1")
                    g.FillPolygon(br, new[] { new PointF(r.X + 1.6f, c.Y + h * 0.20f), new PointF(r.X + 6.2f, c.Y + h * 0.13f), new PointF(r.X + 6.2f, c.Y + h * 0.27f) });
                else if (kind == "mousex2" || kind == "mouseforward" || kind == "x2")
                    g.FillPolygon(br, new[] { new PointF(r.Right - 1.6f, c.Y + h * 0.20f), new PointF(r.Right - 6.2f, c.Y + h * 0.13f), new PointF(r.Right - 6.2f, c.Y + h * 0.27f) });
                else
                {
                    float ax = c.X, ay = r.Y + h * 0.66f;
                    if (kind == "wheelup")
                        g.FillPolygon(br, new[] { new PointF(ax, ay - 3.4f), new PointF(ax - 2.8f, ay + 0.8f), new PointF(ax + 2.8f, ay + 0.8f) });
                    else
                        g.FillPolygon(br, new[] { new PointF(ax, ay + 3.4f), new PointF(ax - 2.8f, ay - 0.8f), new PointF(ax + 2.8f, ay - 0.8f) });
                }
            }
        }

        // ---------------- 机身轮廓：照参考图描的 SVG 路径 ----------------

        private const float SvgX = 15.467f, SvgY = 97.797f, SvgW = 549.1f, SvgH = 386.942f;

        // Xbox One 手柄正面轮廓（源图 viewBox 580×580 里的机身路径）
        private const string BodyPath =
            "M505.765,151.733c-16.255-10.392-4.528-16.329-21.353-29.193" +
            "c-16.824-12.864-85.104-34.639-96.983-24.743" +
            "s-25.233,11.873-25.233,11.873h-72.112h-0.122h-72.118" +
            "c0,0-13.36-1.977-25.233-11.873" +
            "c-11.873-9.896-80.16,11.873-96.983,24.743" +
            "c-16.824,12.864-5.098,18.801-21.353,29.193" +
            "C58.02,162.125,15.467,305.619,15.467,305.619" +
            "s-55.417,159.824,43.544,179.12" +
            "c0,0,24.248-15.336,45.025-40.079" +
            "c20.784-24.743,61.353-59.872,83.128-60.368" +
            "c21.298-0.483,99.389-0.019,102.792,0l0,0" +
            "c0,0,0.024,0,0.061,0c0.043,0,0.062,0,0.062,0l0,0" +
            "c3.403-0.019,81.494-0.483,102.792,0" +
            "c21.769,0.496,62.345,35.625,83.128,60.368" +
            "s45.024,40.079,45.024,40.079" +
            "c98.961-19.296,43.544-179.12,43.544-179.12" +
            "S522.02,162.125,505.765,151.733z";

        private static PointF SvgPt(RectangleF b, float x, float y)
        {
            float sx = b.Width / SvgW, sy = b.Height / SvgH;
            return new PointF(b.Left + (x - SvgX) * sx, b.Top + (y - SvgY) * sy);
        }

        private static GraphicsPath BuildBody(RectangleF b)
        {
            return ParseSvgPath(BodyPath, b, SvgX, SvgY, SvgW, SvgH);
        }

        // 极简 SVG 路径解析：支持 M/L/H/V/C/S/Z（大小写 = 绝对/相对）
        private static readonly System.Text.RegularExpressions.Regex SvgTok =
            new System.Text.RegularExpressions.Regex(@"[MmLlHhVvCcSsZz]|[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?");

        private static GraphicsPath ParseSvgPath(string d, RectangleF b, float srcX, float srcY, float srcW, float srcH)
        {
            float sx = b.Width / srcW, sy = b.Height / srcH;
            PointF Map(float x, float y) { return new PointF(b.Left + (x - srcX) * sx, b.Top + (y - srcY) * sy); }

            var toks = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in SvgTok.Matches(d)) toks.Add(m.Value);

            var path = new GraphicsPath { FillMode = FillMode.Winding };
            int i = 0;
            float cx = 0, cy = 0, sXp = 0, sYp = 0, pcx = 0, pcy = 0;
            bool hasCtrl = false, first = true;
            char cmd = 'M';
            float N() { return float.Parse(toks[i++], System.Globalization.CultureInfo.InvariantCulture); }
            bool HasNum() { return i < toks.Count && !(toks[i].Length == 1 && char.IsLetter(toks[i][0])); }

            while (i < toks.Count)
            {
                if (toks[i].Length == 1 && char.IsLetter(toks[i][0])) { cmd = toks[i][0]; i++; }
                if (i >= toks.Count) break;
                char c = char.ToUpperInvariant(cmd);
                bool rel = char.IsLower(cmd);

                if (c == 'Z') { path.CloseFigure(); cx = sXp; cy = sYp; hasCtrl = false; continue; }
                if (!HasNum()) break;

                switch (c)
                {
                    case 'M':
                        {
                            if (!first) path.StartFigure();
                            first = false;
                            float ax = N(), ay = N();
                            cx = rel ? cx + ax : ax;
                            cy = rel ? cy + ay : ay;
                            sXp = cx; sYp = cy;
                            cmd = rel ? 'l' : 'L';
                            hasCtrl = false;
                            break;
                        }
                    case 'L':
                        {
                            float ax = N(), ay = N();
                            float nx = rel ? cx + ax : ax, ny = rel ? cy + ay : ay;
                            path.AddLine(Map(cx, cy), Map(nx, ny)); cx = nx; cy = ny; hasCtrl = false;
                            break;
                        }
                    case 'H':
                        {
                            float ax = N(); float nx = rel ? cx + ax : ax;
                            path.AddLine(Map(cx, cy), Map(nx, cy)); cx = nx; hasCtrl = false;
                            break;
                        }
                    case 'V':
                        {
                            float ay = N(); float ny = rel ? cy + ay : ay;
                            path.AddLine(Map(cx, cy), Map(cx, ny)); cy = ny; hasCtrl = false;
                            break;
                        }
                    case 'C':
                        {
                            float x1 = N(), y1 = N(), x2 = N(), y2 = N(), x3 = N(), y3 = N();
                            float c1x = rel ? cx + x1 : x1, c1y = rel ? cy + y1 : y1;
                            float c2x = rel ? cx + x2 : x2, c2y = rel ? cy + y2 : y2;
                            float ex = rel ? cx + x3 : x3, ey = rel ? cy + y3 : y3;
                            path.AddBezier(Map(cx, cy), Map(c1x, c1y), Map(c2x, c2y), Map(ex, ey));
                            pcx = c2x; pcy = c2y; cx = ex; cy = ey; hasCtrl = true;
                            break;
                        }
                    case 'S':
                        {
                            float x2 = N(), y2 = N(), x3 = N(), y3 = N();
                            float c1x = hasCtrl ? 2f * cx - pcx : cx, c1y = hasCtrl ? 2f * cy - pcy : cy;
                            float c2x = rel ? cx + x2 : x2, c2y = rel ? cy + y2 : y2;
                            float ex = rel ? cx + x3 : x3, ey = rel ? cy + y3 : y3;
                            path.AddBezier(Map(cx, cy), Map(c1x, c1y), Map(c2x, c2y), Map(ex, ey));
                            pcx = c2x; pcy = c2y; cx = ex; cy = ey; hasCtrl = true;
                            break;
                        }
                    default:
                        i++;
                        break;
                }
            }
            return path;
        }

        // ---------------- 图例（左手 / 中央 / 右手） ----------------

        private void DrawLegend(Graphics g)
        {
            float y0 = 558f;
            float colW = (DesignW - 16f) / 3f;
            float x0 = 8f;
            string[] titles = { "左手", "中央", "右手" };
            string[] groups = { "left", "mid", "right" };
            float areaH = DesignH - y0 - 6f;

            for (int c = 0; c < 3; c++)
            {
                float x = x0 + c * (colW + 3f);
                using (var f = F(11f, FontStyle.Bold))
                using (var br = new SolidBrush(CSub))
                    g.DrawString(titles[c], f, br, new PointF(x, y0));

                var items = new List<VPart>();
                foreach (var p in _parts) if (p.Group == groups[c]) items.Add(p);

                float top = y0 + 18f;
                int maxRows = Math.Max(1, (int)((areaH - 18f) / 14f));
                float rowH = 14f;
                if (items.Count > maxRows) rowH = Math.Max(11f, (areaH - 18f) / items.Count);

                for (int i = 0; i < items.Count && i < maxRows; i++)
                {
                    var p = items[i];
                    float y = top + i * rowH;
                    using (var br = new SolidBrush(p.Color))
                        g.FillEllipse(br, x + 1f, y + rowH * 0.32f, 7f, 7f);
                    float capW;
                    using (var f = F(11f, FontStyle.Bold))
                    using (var br = new SolidBrush(CText))
                    {
                        g.DrawString(p.Caption, f, br, new PointF(x + 12f, y));
                        capW = g.MeasureString(p.Caption, f).Width;
                    }
                    using (var f = F(11f))
                    using (var br = new SolidBrush(CSub))
                        g.DrawString(p.Action, f, br, new PointF(x + 12f + Math.Min(capW, 54f) + 6f, y));
                }
                if (items.Count > maxRows)
                {
                    using (var f = F(9.5f))
                    using (var br = new SolidBrush(CSub))
                        g.DrawString("…", f, br, new PointF(x + 12f, top + maxRows * rowH));
                }
            }
        }

        // ---------------- 小工具 ----------------

        private static GraphicsPath Rounded(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static Color Mix(Color a, Color b, double t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        // ---------------- 拖拽建映射 ----------------
        // 键盘键块 → 手柄按钮：落点覆盖目标按钮的动作；未映射按钮画成虚线空槽，可点可拖。

        // 键盘区几何（设计坐标）：绘制和命中测试共用同一份，避免两处各算一遍
        private Dictionary<string, RectangleF> KeyRects(out bool useNumpad, out float u,
            out float kbx, out float kby, out float kbW, out float kbH)
        {
            // 只有真的用到小键盘键时才加宽键盘区；否则保持原来的紧凑宽度
            useNumpad = false;
            foreach (var part in _parts)
                foreach (var key in part.Keys)
                    if (key.StartsWith("Num", StringComparison.OrdinalIgnoreCase)) { useNumpad = true; break; }
            u = useNumpad ? 27f : 34f;
            float cols = useNumpad ? 20.3f : 16f;
            kbx = (DesignW - cols * u) / 2f;
            kby = 32f;
            kbW = cols * u;
            kbH = 5f * u;

            var rects = new Dictionary<string, RectangleF>();
            foreach (var k in _layout)
            {
                if (!useNumpad && k.Id.StartsWith("Num", StringComparison.OrdinalIgnoreCase)) continue;
                var r = new RectangleF(kbx + k.X * u + 1.2f, kby + k.Y * u + 1.2f, k.W * u - 2.4f, k.H * u - 2.4f);
                rects[k.Id] = r;
                if (k.Id == "Alt2") rects["Alt"] = rects.ContainsKey("Alt") ? rects["Alt"] : r;
                if (k.Id == "Ctrl2" && !rects.ContainsKey("Ctrl")) rects["Ctrl"] = r;
            }
            return rects;
        }

        // 设计坐标 ↔ 控件坐标（和 DrawCore 同一套等比缩放）
        private bool TryTransform(out float k, out float ox, out float oy)
        {
            k = Math.Min(Width / DesignW, Height / DesignH);
            ox = (Width - DesignW * k) / 2f;
            oy = (Height - DesignH * k) / 2f;
            return k > 0.05f;
        }

        private PointF ToDesign(Point client, float k, float ox, float oy)
            => new PointF((client.X - ox) / k, (client.Y - oy) / k);

        // 手柄按钮的热区半径（设计像素）：大致取按钮外沿
        private static float HitRadiusOf(string id)
        {
            switch (id)
            {
                case "A": case "B": case "X": case "Y": return 24f;
                case "Start": case "Back": return 15f;
                case "Guide": return 34f;
                case "L3": case "R3": return 52f;
                case "DUp": case "DDown": case "DLeft": case "DRight": return 28f;
                default: return 0f;   // 宽条按钮按矩形算
            }
        }

        // 设计坐标落在哪个可映射按钮上；没有就返回 null
        internal string HitPadButton(PointF p)
        {
            var box = ControllerBox();
            // 宽条按钮（肩键/扳机）先按矩形判，避免和中间的圆按钮抢
            foreach (var id in new[] { "LB", "RB", "LT", "RT" })
            {
                if (!AnchorSvg.TryGetValue(id, out var ap) || !AnchorHalf.TryGetValue(id, out var half)) continue;
                var c = SvgPt(box, ap.X, ap.Y);
                var r = new RectangleF(c.X - half.X - 4f, c.Y - half.Y - 4f, (half.X + 4f) * 2f, (half.Y + 4f) * 2f);
                if (r.Contains(p)) return id;
            }
            // 圆按钮：按距离从近到远挑一个，避免重叠时选到远处的
            string best = null;
            float bestD = float.MaxValue;
            foreach (var id in Mapping.ButtonNames)
            {
                if (id == "LB" || id == "RB" || id == "LT" || id == "RT") continue;
                float rad = HitRadiusOf(id);
                if (rad <= 0f) continue;
                if (!AnchorSvg.TryGetValue(id, out var ap)) continue;
                if (_map != null && _map.DpadMove
                    && (id == "DUp" || id == "DDown" || id == "DLeft" || id == "DRight")) continue;
                var c = SvgPt(box, ap.X, ap.Y);
                float dx = p.X - c.X, dy = p.Y - c.Y;
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (d > rad || d >= bestD) continue;
                best = id;
                bestD = d;
            }
            return best;
        }

        // 设计坐标落在哪个键帽上
        internal string HitKey(PointF p)
        {
            bool np;
            float u, kbx, kby, kbW, kbH;
            var rects = KeyRects(out np, out u, out kbx, out kby, out kbW, out kbH);
            foreach (var kv in rects)
            {
                if (kv.Value.Contains(p)) return kv.Key;
            }
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            _dragArmed = false;
            _dragging = false;
            _dragKey = null;
            _dragAction = null;
            float k, ox, oy;
            if (!TryTransform(out k, out ox, out oy)) return;
            var p = ToDesign(e.Location, k, ox, oy);
            string key = HitKey(p);
            if (ArmDrag(key)) { _dragFrom = e.Location; _dragPt = e.Location; }
        }

        // 按下时把「这颗键能写成什么动作」定下来；不能写的当场拒绝，别让它拖出一个
        // 「看着有值、实际不发」的配置（⌫ 的 id 是 Bksp，动作名必须是 Backspace）
        private bool ArmDrag(string keyId)
        {
            if (string.IsNullOrEmpty(keyId)) return false;
            string action = ActionOfKeyId(keyId);
            if (action == null)
            {
                KeyRejected?.Invoke(keyId);
                return false;
            }
            _dragArmed = true;
            _dragKey = keyId;
            _dragAction = action;
            return true;
        }

        // 自检用：跳过像素命中（命中本身另有用例），落点写入走和鼠标抬起同一条路径
        internal void CommitDragForTest(string keyId, string button)
        {
            if (!ArmDrag(keyId)) return;
            string action = _dragAction;
            _dragArmed = false;
            _dragging = false;
            _dragKey = null;
            _dragAction = null;
            if (!string.IsNullOrEmpty(action) && !string.IsNullOrEmpty(button))
                KeyAssigned?.Invoke(action, button);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragArmed) return;
            _dragPt = e.Location;
            if (!_dragging)
            {
                int dx = e.X - _dragFrom.X, dy = e.Y - _dragFrom.Y;
                if (dx * dx + dy * dy < 16) return;   // 4px 死区：点一下不算拖
                _dragging = true;
                Cursor = Cursors.Hand;
            }
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool wasDragging = _dragging;
            string key = _dragKey;
            string action = _dragAction;
            _dragArmed = false;
            _dragging = false;
            _dragKey = null;
            _dragAction = null;
            Cursor = Cursors.Default;
            Invalidate();
            if (e.Button != MouseButtons.Left) return;

            float k, ox, oy;
            if (!TryTransform(out k, out ox, out oy)) return;
            var p = ToDesign(e.Location, k, ox, oy);

            if (wasDragging && !string.IsNullOrEmpty(key))
            {
                string btn = HitPadButton(p);
                if (!string.IsNullOrEmpty(btn)) { KeyAssigned?.Invoke(action, btn); return; }
                return;   // 拖到空白处：什么都不做
            }

            // 没有拖：当成点击空槽 → 让主窗口弹键名候选
            string hit = HitPadButton(p);
            if (hit != null && _emptySlots.Contains(hit)) SlotClicked?.Invoke(hit);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_dragArmed) return;
            _dragArmed = false;
            _dragging = false;
            _dragKey = null;
            _dragAction = null;
            Cursor = Cursors.Default;
            Invalidate();
        }

        // 空槽：虚线圆圈标出来「这儿还没映射，可以点、也可以把键拖进来」
        private void DrawEmptySlots(Graphics g)
        {
            if (_emptySlots.Count == 0) return;
            var box = ControllerBox();
            foreach (var id in _emptySlots)
            {
                if (!AnchorSvg.TryGetValue(id, out var ap)) continue;
                var c = SvgPt(box, ap.X, ap.Y);
                using (var pen = new Pen(Color.FromArgb(0x9A, 0xA2, 0xAE), 1.1f) { DashStyle = DashStyle.Dash })
                {
                    if (AnchorHalf.TryGetValue(id, out var half))
                        g.DrawRectangle(pen, c.X - half.X - 3f, c.Y - half.Y - 3f, (half.X + 3f) * 2f, (half.Y + 3f) * 2f);
                    else
                    {
                        float r = HitRadiusOf(id) * 0.86f;
                        g.DrawEllipse(pen, c.X - r, c.Y - r, r * 2f, r * 2f);
                    }
                }
            }
        }

        // 拖动中的幽灵键 + 目标高亮
        private void DrawDragGhost(Graphics g, float k, float ox, float oy)
        {
            if (!_dragging || string.IsNullOrEmpty(_dragKey)) return;
            var p = ToDesign(_dragPt, k, ox, oy);
            string over = HitPadButton(p);
            if (!string.IsNullOrEmpty(over))
            {
                var box = ControllerBox();
                if (AnchorSvg.TryGetValue(over, out var ap))
                {
                    var c = SvgPt(box, ap.X, ap.Y);
                    float r = AnchorHalf.TryGetValue(over, out var half)
                        ? Math.Max(half.X, half.Y) + 8f : HitRadiusOf(over) + 4f;
                    using (var pen = new Pen(Color.FromArgb(0x2F, 0x7D, 0x32), 2.2f))
                        g.DrawEllipse(pen, c.X - r, c.Y - r, r * 2f, r * 2f);
                }
            }
            using (var f = F(12f, FontStyle.Bold))
            using (var br = new SolidBrush(CKeyText))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (var bg = new SolidBrush(Color.FromArgb(240, 0xFF, 0xFF, 0xFF)))
            {
                var r = new RectangleF(p.X - 34f, p.Y - 13f, 68f, 26f);
                using (var path = Rounded(r, 5f)) g.FillPath(bg, path);
                g.DrawString(_dragKey, f, br, r, sf);
            }
        }

        // ---- 自检用 ----
        internal PointF DesignCenterOf(string id)
        {
            var box = ControllerBox();
            return AnchorSvg.TryGetValue(id, out var ap) ? SvgPt(box, ap.X, ap.Y) : PointF.Empty;
        }

        internal string[] EmptySlotsForTest()
        {
            var list = new List<string>(_emptySlots);
            list.Sort(StringComparer.Ordinal);
            return list.ToArray();
        }

        internal PointF KeyDesignRectCenter(string key)
        {
            bool np;
            float u, kbx, kby, kbW, kbH;
            var rects = KeyRects(out np, out u, out kbx, out kby, out kbW, out kbH);
            if (!rects.TryGetValue(key, out var r)) return PointF.Empty;
            return new PointF(r.X + r.Width / 2f, r.Y + r.Height / 2f);
        }

        // 设计坐标 → 屏幕坐标（自检里用真实鼠标拖拽）
        internal Point DesignToScreen(PointF p)
        {
            float k, ox, oy;
            if (!TryTransform(out k, out ox, out oy)) return Point.Empty;
            return PointToScreen(new Point((int)Math.Round(p.X * k + ox), (int)Math.Round(p.Y * k + oy)));
        }
    }
}
