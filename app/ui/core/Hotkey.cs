// מקש המענה: שם המקש, בדיקה אם הוא פנוי, ורישום שלו מול Windows.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace FaksKol.App
{
    public static class Hotkey
    {
        public const int Alt = 1, Ctrl = 2, Shift = 4, NoRepeat = 0x4000, Esc = 27;

        // מקשים שלא עומדים לבד
        static readonly HashSet<int> Modifiers = new HashSet<int> { 16, 17, 18, 20, 91, 92, 144, 160, 161, 162, 163, 164, 165 };
        static readonly Dictionary<int, string> Names = BuildNames();

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UnregisterHotKey(IntPtr hwnd, int id);

        static Dictionary<int, string> BuildNames()
        {
            var names = new Dictionary<int, string>
            {
                { 8, "Backspace" }, { 9, "Tab" }, { 13, "אנטר" }, { 19, "Pause" }, { 32, "רווח" }, { 33, "Page Up" }, { 34, "Page Down" },
                { 35, "End" }, { 36, "Home" }, { 37, "חץ שמאלה" }, { 38, "חץ למעלה" }, { 39, "חץ ימינה" }, { 40, "חץ למטה" },
                { 44, "Print Screen" }, { 45, "Insert" }, { 46, "Delete" }, { 93, "מקש התפריט" }, { 106, "* בלוח המספרים" },
                { 107, "+ בלוח המספרים" }, { 109, "- בלוח המספרים" }, { 110, ". בלוח המספרים" }, { 111, "/ בלוח המספרים" },
                { 145, "Scroll Lock" }, { 173, "השתקה" }, { 174, "החלשה" }, { 175, "הגברה" }, { 176, "השיר הבא" }, { 177, "השיר הקודם" },
                { 178, "עצירה" }, { 179, "נגן/השהה" }
            };
            for (int n = 1; n <= 24; n++) names[111 + n] = "F" + n;
            for (int n = 0; n <= 9; n++) names[96 + n] = n + " בלוח המספרים";
            for (int n = 48; n <= 57; n++) names[n] = ((char)n).ToString();
            for (int n = 65; n <= 90; n++) names[n] = ((char)n).ToString();
            return names;
        }

        public static bool IsModifier(int vk) { return Modifiers.Contains(vk); }

        public static bool Valid(int mods, int vk)
        {
            return mods >= 0 && mods <= 7 && vk > 0 && vk < 255 && !IsModifier(vk) && vk != Esc;
        }

        public static string Name(int mods, int vk)
        {
            var parts = new List<string>();
            if ((mods & Ctrl) != 0) parts.Add("Ctrl");
            if ((mods & Alt) != 0) parts.Add("Alt");
            if ((mods & Shift) != 0) parts.Add("Shift");
            string key;
            parts.Add(Names.TryGetValue(vk, out key) ? key : "מקש " + vk);
            return string.Join(" + ", parts);
        }

        /// <summary>מקש שמשתמשים בו בכתיבה רגילה.</summary>
        public static bool Typing(int mods, int vk)
        {
            return (mods & (Ctrl | Alt)) == 0 && (vk == 8 || vk == 9 || vk == 13 || vk == 32 || vk == 46 || vk >= 33 && vk <= 40
                || vk >= 48 && vk <= 90 || vk >= 96 && vk <= 111 || vk >= 186 && vk <= 226);
        }

        /// <summary>האם אפשר להשתמש במקש, או שתוכנה אחרת כבר תפסה אותו.</summary>
        public static bool Free(int mods, int vk)
        {
            bool ok = Register(IntPtr.Zero, 77, mods, vk);
            if (ok) Unregister(IntPtr.Zero, 77);
            return ok;
        }

        public static bool Register(IntPtr hwnd, int id, int mods, int vk)
        {
            return RegisterHotKey(hwnd, id, (uint)(mods | NoRepeat), (uint)vk);
        }

        public static void Unregister(IntPtr hwnd, int id) { UnregisterHotKey(hwnd, id); }
    }
}
