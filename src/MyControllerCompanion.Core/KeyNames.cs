using System;

namespace MyControllerCompanion.Core
{
    // 合法的按键名 → 虚拟键码。这是「键位框里能写什么」的唯一出处：
    // 引擎注入靠它，界面上的拖键/候选/自检也问到它，避免两边各有一张表、
    // 一边写 `Backspace` 另一边写 `Bksp` 这种对不上的情况。
    public static class KeyNames
    {
        // 返回 0 = 不认识这个名字（引擎会静默什么都不做，所以界面上必须拦住）
        public static byte VkOf(string action)
        {
            var a = (action ?? "").Trim().ToUpperInvariant();
            switch (a)
            {
                case "ESC":
                case "ESCAPE": return 0x1B;
                case "SHIFT": return 0x10;
                case "LSHIFT":
                case "LEFT": return 0xA0;      // 历史兼容：「Left」一直是左 Shift，不是方向键
                case "RSHIFT":
                case "RIGHTSHIFT": return 0xA1;
                case "SPACE": return 0x20;
                case "TAB": return 0x09;
                case "ENTER": return 0x0D;
                case "CTRL": return 0x11;
                case "ALT": return 0x12;
                case "BACKSPACE": return 0x08;
                // 方向键用 ARROW* 名称；「LEFT」已被左 Shift 占用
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

        public static bool IsKnown(string action) => VkOf(action) != 0;
    }
}
