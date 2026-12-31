// אייקון ליד השעון, ומופע יחיד של התוכנה. הכול ישירות מול Windows, בלי ספריות נוספות.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace FaksKol.App
{
    public class TrayItem
    {
        public int Id;
        public string Text;             // null: קו מפריד
        public bool Checked;
    }

    public sealed class Tray
    {
        // שם החלון והמנעול זהים לגרסת ה-Python, כדי שבזמן שדרוג הן יזהו זו את זו
        const string ClassName = "FaksKolTray";
        const string MutexName = "FaksKolRunning";
        const int WmTray = 0x8001, WmTip = 0x8004;
        public const int WmShow = 0x8002, WmQuitApp = 0x8003;

        const int WmDestroy = 0x2, WmClose = 0x10, WmLButtonUp = 0x202, WmRButtonUp = 0x205, NinBalloonClick = 0x405;
        const int NimAdd = 0, NimModify = 1, NimDelete = 2;
        const int NifMessage = 1, NifIcon = 2, NifTip = 4, NifInfo = 0x10;
        const uint MfChecked = 0x8, MfSeparator = 0x800;
        const uint TpmNoNotify = 0x80, TpmReturnCmd = 0x100, TpmLayoutRtl = 0x8000;

        delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WndClass
        {
            public uint Style;
            public WndProc Proc;
            public int ClassExtra, WindowExtra;
            public IntPtr Instance, Icon, Cursor, Brush;
            public string Menu, Name;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NotifyData
        {
            public int Size;
            public IntPtr Hwnd;
            public int Id, Flags, Message;
            public IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
            public int State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
            public int Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
            public int InfoFlags;
            public Guid Item;
            public IntPtr BalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Point { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ushort RegisterClassW(ref WndClass wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool UnregisterClassW(string name, IntPtr instance);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateWindowExW(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string name);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
        [DllImport("user32.dll")] static extern IntPtr CopyIcon(IntPtr icon);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadIconW(IntPtr instance, IntPtr name);
        [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenuW(IntPtr menu, uint flags, UIntPtr id, string text);
        [DllImport("user32.dll")] static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved, IntPtr hwnd, IntPtr rect);
        [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect r);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(int message, ref NotifyData data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateMutexW(IntPtr security, bool owner, string name);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        static IntPtr _mutex;

        /// <summary>שולח הודעה לתוכנה שכבר פועלת.</summary>
        public static bool TellRunning(int msg, double wait = 0)
        {
            double end = Clock.Now + wait;
            while (true)
            {
                IntPtr hwnd = FindWindowW(ClassName, null);
                if (hwnd != IntPtr.Zero)
                {
                    AllowSetForegroundWindow(-1);
                    return PostMessageW(hwnd, (uint)msg, IntPtr.Zero, IntPtr.Zero);
                }
                if (Clock.Now >= end) return false;
                Thread.Sleep(200);
            }
        }

        public static bool FirstInstance()
        {
            IntPtr h = CreateMutexW(IntPtr.Zero, false, MutexName);
            if (Marshal.GetLastWin32Error() == 183)         // כבר קיים
            {
                CloseHandle(h);
                return false;
            }
            _mutex = h;
            return true;
        }

        public static void ReleaseInstance()
        {
            if (_mutex == IntPtr.Zero) return;
            CloseHandle(_mutex);
            _mutex = IntPtr.Zero;
        }

        /// <summary>האם רואים את החלון, או שחלונות אחרים מכסים אותו.</summary>
        public static bool InView(IntPtr hwnd)
        {
            IntPtr root = GetAncestor(hwnd, 2);
            Rect r;
            if (!IsWindowVisible(root) || IsIconic(root) || !GetWindowRect(root, out r)) return false;
            int seen = 0;
            for (int a = 1; a <= 3; a++)
                for (int b = 1; b <= 3; b++)
                {
                    var p = new Point { X = r.Left + (r.Right - r.Left) * a / 4, Y = r.Top + (r.Bottom - r.Top) * b / 4 };
                    if (GetAncestor(WindowFromPoint(p), 2) == root) seen++;
                }
            return seen >= 5;
        }

        readonly Action<string, int> _onEvent;
        readonly Func<List<TrayItem>> _menu;
        readonly Dispatcher _dispatcher;
        readonly WndProc _proc;         // נשמר בשדה: Windows מחזיק מצביע אליו
        readonly IntPtr _instance;
        readonly uint _taskbarCreated;
        IntPtr _hwnd, _icon;
        bool _ownIcon;
        string _balloon = "";
        double _clicked = -1;

        public string Tip { get; private set; }

        /// <summary>ליצור ב-thread הראשי: לולאת ההודעות של WPF משרתת גם את החלון הזה.</summary>
        public Tray(IntPtr icon, string tip, Action<string, int> onEvent, Func<List<TrayItem>> menu)
        {
            Tip = tip ?? "";
            _onEvent = onEvent;
            _menu = menu;
            _dispatcher = Dispatcher.CurrentDispatcher;
            if (icon != IntPtr.Zero) _icon = CopyIcon(icon);        // עותק: לא תלוי במי ששלח את האייקון
            _ownIcon = _icon != IntPtr.Zero;
            if (!_ownIcon) _icon = LoadIconW(IntPtr.Zero, new IntPtr(32512));
            _instance = GetModuleHandleW(null);
            _proc = Handle;
            var wc = new WndClass { Proc = _proc, Instance = _instance, Name = ClassName };
            if (RegisterClassW(ref wc) == 0) Log.Warn("tray class: {0}", Marshal.GetLastWin32Error());
            _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
            _hwnd = CreateWindowExW(0, ClassName, ClassName, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, _instance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero) Log.Warn("tray window: {0}", Marshal.GetLastWin32Error());
            Add();
        }

        NotifyData Data(int flags)
        {
            return new NotifyData
            {
                Size = Marshal.SizeOf(typeof(NotifyData)), Hwnd = _hwnd, Id = 1, Flags = flags, Message = WmTray, Icon = _icon,
                Tip = Cut(Tip, 127), Info = "", Title = ""
            };
        }

        static string Cut(string text, int most) { return text.Length > most ? text.Substring(0, most) : text; }

        void Add()
        {
            var data = Data(NifMessage | NifIcon | NifTip);
            Shell_NotifyIconW(NimAdd, ref data);
        }

        // האירוע מטופל אחרי שההודעה חוזרת: טיפול ארוך או חריגה לא נתקעים בתוך החלון
        void Raise(string what, int number)
        {
            _dispatcher.BeginInvoke(new Action(() => _onEvent(what, number)));
        }

        IntPtr Handle(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp)
        {
            try
            {
                int mouse = unchecked((int)lp.ToInt64());
                if (msg == WmTray && mouse == WmLButtonUp)          // לחיצה שמאלית: פותחת, ולחיצה חוזרת מורידה
                {
                    double now = Clock.Now;
                    if (now - _clicked > .5) Raise("toggle", 0);    // לחיצה כפולה נחשבת כאחת
                    _clicked = now;
                }
                else if (msg == WmTray && mouse == NinBalloonClick) Raise("show", 0);       // לחיצה על ההודעה
                else if (msg == WmTray && mouse == WmRButtonUp) Popup(hwnd);
                else if (msg == WmShow) Raise("show", 0);
                else if (msg == WmQuitApp) Raise("quit", 0);
                else if (msg == WmTip)
                {
                    var data = Data(NifTip | (_balloon.Length > 0 ? NifInfo : 0));
                    data.Info = Cut(_balloon, 255);
                    data.Title = AppInfo.Name;
                    _balloon = "";
                    Shell_NotifyIconW(NimModify, ref data);
                }
                else if (msg == WmClose) DestroyWindow(hwnd);
                else if (msg == WmDestroy)
                {
                    var data = Data(0);
                    Shell_NotifyIconW(NimDelete, ref data);
                }
                else if (msg == _taskbarCreated && msg != 0) Add();         // סייר הקבצים הופעל מחדש
                else return DefWindowProcW(hwnd, msg, wp, lp);
            }
            catch (Exception e) { Log.Error("tray: {0}", e); }              // חריגה שיוצאת מכאן מפילה את התוכנה
            return IntPtr.Zero;
        }

        void Popup(IntPtr hwnd)
        {
            IntPtr menu = CreatePopupMenu();
            int number;
            try
            {
                foreach (var item in _menu())
                {
                    uint flags = item.Text == null ? MfSeparator : item.Checked ? MfChecked : 0;
                    AppendMenuW(menu, flags, new UIntPtr((uint)item.Id), item.Text);
                }
                Point p;
                GetCursorPos(out p);
                SetForegroundWindow(hwnd);
                number = TrackPopupMenu(menu, TpmReturnCmd | TpmNoNotify | TpmLayoutRtl, p.X, p.Y, 0, hwnd, IntPtr.Zero);
                PostMessageW(hwnd, 0, IntPtr.Zero, IntPtr.Zero);            // בלי זה התפריט לא תמיד נסגר בלחיצה מחוצה לו
            }
            finally { DestroyMenu(menu); }
            if (number != 0) Raise("menu", number);
        }

        public void SetTip(string text, string balloon = "")
        {
            Tip = text ?? "";
            _balloon = balloon ?? "";
            if (_hwnd != IntPtr.Zero) PostMessageW(_hwnd, WmTip, IntPtr.Zero, IntPtr.Zero);
        }

        public void Close()
        {
            if (_hwnd == IntPtr.Zero) return;
            if (!_dispatcher.CheckAccess())
            {
                PostMessageW(_hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            DestroyWindow(_hwnd);           // מיד, ולא בהודעה: בזמן יציאה אף אחד כבר לא יקרא אותה
            _hwnd = IntPtr.Zero;
            UnregisterClassW(ClassName, _instance);
            if (_ownIcon) DestroyIcon(_icon);
            _ownIcon = false;
        }
    }
}
