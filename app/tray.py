"""אייקון ליד השעון, ומופע יחיד של התוכנה. הכול ישירות מול Windows, בלי ספריות נוספות."""
import ctypes
import threading
import time
from ctypes import wintypes as w

CLASS = "KolFaxTray"
WM_TRAY, WM_SHOW, WM_QUITAPP, WM_TIP = 0x8001, 0x8002, 0x8003, 0x8004
u32, k32, sh32 = (ctypes.WinDLL(n, use_last_error=True) for n in ("user32", "kernel32", "shell32"))
PROC = ctypes.WINFUNCTYPE(ctypes.c_ssize_t, w.HWND, w.UINT, w.WPARAM, w.LPARAM)


class WNDCLASS(ctypes.Structure):
    _fields_ = [("style", w.UINT), ("proc", PROC), ("a", ctypes.c_int), ("b", ctypes.c_int), ("inst", w.HINSTANCE),
                ("icon", w.HICON), ("cursor", w.HANDLE), ("brush", w.HBRUSH), ("menu", w.LPCWSTR), ("name", w.LPCWSTR)]


class NID(ctypes.Structure):
    _fields_ = [("size", w.DWORD), ("hwnd", w.HWND), ("id", w.UINT), ("flags", w.UINT), ("msg", w.UINT),
                ("icon", w.HICON), ("tip", w.WCHAR * 128), ("state", w.DWORD), ("mask", w.DWORD),
                ("info", w.WCHAR * 256), ("ver", w.UINT), ("title", w.WCHAR * 64), ("iflags", w.DWORD),
                ("guid", ctypes.c_byte * 16), ("balloon", w.HICON)]


u32.DefWindowProcW.argtypes = [w.HWND, w.UINT, w.WPARAM, w.LPARAM]
u32.DefWindowProcW.restype = ctypes.c_ssize_t
u32.CreateWindowExW.argtypes = [w.DWORD, w.LPCWSTR, w.LPCWSTR, w.DWORD] + [ctypes.c_int] * 4 + [w.HWND, w.HMENU, w.HINSTANCE, w.LPVOID]
u32.CreateWindowExW.restype = u32.FindWindowW.restype = w.HWND
u32.FindWindowW.argtypes = [w.LPCWSTR, w.LPCWSTR]
u32.PostMessageW.argtypes = [w.HWND, w.UINT, w.WPARAM, w.LPARAM]
u32.LoadImageW.argtypes = [w.HINSTANCE, w.LPCWSTR, w.UINT, ctypes.c_int, ctypes.c_int, w.UINT]
u32.LoadImageW.restype = w.HANDLE
u32.CreatePopupMenu.restype = w.HMENU
u32.AppendMenuW.argtypes = [w.HMENU, w.UINT, ctypes.c_size_t, w.LPCWSTR]
u32.TrackPopupMenu.argtypes = [w.HMENU, w.UINT, ctypes.c_int, ctypes.c_int, ctypes.c_int, w.HWND, w.LPVOID]
u32.DestroyMenu.argtypes = [w.HMENU]
u32.GetAncestor.argtypes, u32.GetAncestor.restype = [w.HWND, w.UINT], w.HWND
u32.WindowFromPoint.argtypes, u32.WindowFromPoint.restype = [w.POINT], w.HWND
u32.IsWindowVisible.argtypes = u32.IsIconic.argtypes = [w.HWND]
u32.GetWindowRect.argtypes = [w.HWND, ctypes.POINTER(w.RECT)]
u32.SetForegroundWindow.argtypes = u32.DestroyWindow.argtypes = [w.HWND]
sh32.Shell_NotifyIconW.argtypes = [w.DWORD, ctypes.POINTER(NID)]
u32.UnregisterClassW.argtypes = [w.LPCWSTR, w.HINSTANCE]
k32.GetModuleHandleW.argtypes = [w.LPCWSTR]
k32.GetModuleHandleW.restype = w.HMODULE
k32.CreateMutexW.argtypes = [w.LPVOID, w.BOOL, w.LPCWSTR]
k32.CreateMutexW.restype = w.HANDLE
k32.CloseHandle.argtypes = [w.HANDLE]
_mutex = None


def tell_running(msg, wait=0.0):
    """שולח הודעה לתוכנה שכבר פועלת."""
    end = time.monotonic() + wait
    while True:
        hwnd = u32.FindWindowW(CLASS, None)
        if hwnd:
            u32.AllowSetForegroundWindow(0xFFFFFFFF)
            return bool(u32.PostMessageW(hwnd, msg, 0, 0))
        if time.monotonic() >= end:
            return False
        time.sleep(.2)


def first_instance():
    global _mutex
    h = k32.CreateMutexW(None, False, "KolFaxRunning")
    if ctypes.get_last_error() == 183:
        k32.CloseHandle(h)
        return False
    _mutex = h
    return True


def release_instance():
    global _mutex
    if _mutex:
        k32.CloseHandle(_mutex)
        _mutex = None


class Tray:
    """events מקבל: "toggle", "show", "quit", ("menu", מספר). menu() מחזיר רשימת (מספר, טקסט, מסומן)."""

    def __init__(self, icon, tip, on_event, menu):
        self.icon, self.tip, self.on_event, self.menu = icon, tip, on_event, menu
        self.hwnd = None
        self._balloon = ""
        self._clicked = -1.0
        self._ready = threading.Event()
        threading.Thread(target=self._run, daemon=True).start()
        self._ready.wait(5)

    def _nid(self, flags):
        n = NID(size=ctypes.sizeof(NID), hwnd=self.hwnd, id=1, flags=flags, msg=WM_TRAY, icon=self._hicon)
        n.tip = self.tip[:127]
        return n

    def _add(self):
        self.visible = bool(sh32.Shell_NotifyIconW(0, ctypes.byref(self._nid(7))))

    def _run(self):
        inst = k32.GetModuleHandleW(None)
        self._proc = PROC(self._wnd)
        wc = WNDCLASS(proc=self._proc, inst=inst, name=CLASS)
        u32.RegisterClassW(ctypes.byref(wc))
        self._created = u32.RegisterWindowMessageW("TaskbarCreated")
        self._hicon = u32.LoadImageW(None, self.icon, 1, 0, 0, 0x50)
        self.hwnd = u32.CreateWindowExW(0, CLASS, CLASS, 0, 0, 0, 0, 0, None, None, inst, None)
        self._add()
        self._ready.set()
        m = w.MSG()
        while u32.GetMessageW(ctypes.byref(m), None, 0, 0) > 0:
            u32.TranslateMessage(ctypes.byref(m))
            u32.DispatchMessageW(ctypes.byref(m))
        u32.UnregisterClassW(CLASS, inst)

    def _wnd(self, hwnd, msg, wp, lp):
        if msg == WM_TRAY and lp == 0x202:                 # לחיצה שמאלית: פותחת, ולחיצה חוזרת מורידה
            now = time.monotonic()
            if now - self._clicked > .5:                    # לחיצה כפולה נחשבת כאחת
                self.on_event("toggle")
            self._clicked = now
        elif msg == WM_TRAY and lp == 0x405:               # לחיצה על ההודעה
            self.on_event("show")
        elif msg == WM_TRAY and lp == 0x205:
            self._popup(hwnd)
        elif msg == WM_SHOW:
            self.on_event("show")
        elif msg == WM_QUITAPP:
            self.on_event("quit")
        elif msg == WM_TIP:
            n = self._nid(4 | (0x10 if self._balloon else 0))
            n.info, n.title, self._balloon = self._balloon[:255], "קול-פקס", ""
            sh32.Shell_NotifyIconW(1, ctypes.byref(n))
        elif msg == 2:
            sh32.Shell_NotifyIconW(2, ctypes.byref(self._nid(0)))
            u32.PostQuitMessage(0)
        elif msg == 0x10:
            u32.DestroyWindow(hwnd)
        elif msg == self._created and msg:                  # סייר הקבצים הופעל מחדש
            self._add()
        else:
            return u32.DefWindowProcW(hwnd, msg, wp, lp)
        return 0

    def _popup(self, hwnd):
        menu = u32.CreatePopupMenu()
        for num, text, checked in self.menu():
            u32.AppendMenuW(menu, 0x800 if text is None else (8 if checked else 0), num, text)
        p = w.POINT()
        u32.GetCursorPos(ctypes.byref(p))
        u32.SetForegroundWindow(hwnd)
        num = u32.TrackPopupMenu(menu, 0x100 | 0x80 | 0x2000, p.x, p.y, 0, hwnd, None)
        u32.DestroyMenu(menu)
        if num:
            self.on_event(("menu", num))

    def set_tip(self, text, balloon=""):
        self.tip, self._balloon = text, balloon
        u32.PostMessageW(self.hwnd, WM_TIP, 0, 0)

    def close(self):
        u32.PostMessageW(self.hwnd, 0x10, 0, 0)


def in_view(hwnd):
    """האם רואים את החלון, או שחלונות אחרים מכסים אותו."""
    root = u32.GetAncestor(hwnd, 2)
    r = w.RECT()
    if not u32.IsWindowVisible(root) or u32.IsIconic(root):
        return False
    u32.GetWindowRect(root, ctypes.byref(r))
    spots = [(r.left + (r.right - r.left) * a // 4, r.top + (r.bottom - r.top) * b // 4) for a in (1, 2, 3) for b in (1, 2, 3)]
    return sum(u32.GetAncestor(u32.WindowFromPoint(w.POINT(*p)), 2) == root for p in spots) >= 5
