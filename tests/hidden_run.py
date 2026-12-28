"""מריץ תוכנה על שולחן עבודה נסתר, בלי להציג חלונות. hidden_run.py <שניות> [--until קובץ טקסט] -- פקודה"""
import ctypes as C, ctypes.wintypes as W, os, subprocess, sys, time
u, k = C.WinDLL("user32", use_last_error=True), C.WinDLL("kernel32", use_last_error=True)
class SI(C.Structure):
    _fields_ = [("cb", W.DWORD), ("r", W.LPWSTR), ("desk", W.LPWSTR), ("title", W.LPWSTR)] + \
        [(n, W.DWORD) for n in "x y xs ys xc yc fill flags".split()] + \
        [("show", W.WORD), ("cb2", W.WORD), ("r2", C.c_void_p), ("i", W.HANDLE), ("o", W.HANDLE), ("e", W.HANDLE)]
class PI(C.Structure):
    _fields_ = [("p", W.HANDLE), ("t", W.HANDLE), ("pid", W.DWORD), ("tid", W.DWORD)]
PROC = C.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)
u.CreateDesktopW.restype = W.HANDLE
u.CreateDesktopW.argtypes = [W.LPCWSTR, C.c_void_p, C.c_void_p, W.DWORD, W.DWORD, C.c_void_p]
u.EnumDesktopWindows.argtypes = [W.HANDLE, PROC, W.LPARAM]
u.PostMessageW.argtypes = [W.HWND, W.UINT, W.WPARAM, W.LPARAM]
a = sys.argv[1:]; i = a.index("--"); limit = float(a[0]); until = a[2:4] if "--until" in a[:i] else None
name = "DialerTest%d" % os.getpid()
desk = u.CreateDesktopW(name, None, None, 0, 0x10000000, None)
if not desk: raise C.WinError(C.get_last_error())
si, pi = SI(), PI(); si.cb = C.sizeof(si); si.desk = name
if not k.CreateProcessW(None, C.create_unicode_buffer(subprocess.list2cmdline(a[i+1:])), None, None, False,
                        0x08000000, None, None, C.byref(si), C.byref(pi)): raise C.WinError(C.get_last_error())
end = time.time() + limit; closing = False
while k.WaitForSingleObject(W.HANDLE(pi.p), 200) != 0:
    if until and not closing and os.path.exists(until[0]) and until[1] in open(until[0], encoding="utf-8").read():
        closing = True
        u.EnumDesktopWindows(desk, PROC(lambda h, _: bool(u.PostMessageW(h, 0x10, 0, 0)) or True), 0)
    if time.time() > end:
        def title(h, _):
            b = C.create_unicode_buffer(200); u.GetWindowTextW(W.HWND(h), b, 200)
            if u.IsWindowVisible(W.HWND(h)) and b.value: print("window:", b.value)
            return True
        u.EnumDesktopWindows(desk, PROC(title), 0)
        subprocess.run(["taskkill", "/T", "/F", "/PID", str(pi.pid)], capture_output=True); sys.exit("timeout")
code = W.DWORD(); k.GetExitCodeProcess(W.HANDLE(pi.p), C.byref(code)); print("exit", code.value); sys.exit(code.value)
