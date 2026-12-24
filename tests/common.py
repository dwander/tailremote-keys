"""Shared helpers: an isolated Chrome window, a fake TailRemote host, and Win32 calls."""
import ctypes as C, json, os, subprocess, sys, tempfile, threading, time
from ctypes import wintypes as W
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CHROME = os.environ.get("CHROME", r"C:\Program Files\Google\Chrome\Application\chrome.exe")
EXE = sys.argv[1] if len(sys.argv) > 1 and not sys.argv[1].startswith("--") else str(ROOT / "testbuild" / "TailRemoteKeys.exe")
sys.stdout.reconfigure(encoding="utf-8")

user32, kernel32 = C.WinDLL("user32"), C.WinDLL("kernel32")
user32.SetProcessDpiAwarenessContext(C.c_void_p(-4))
user32.PostMessageW.argtypes = [W.HWND, W.UINT, W.WPARAM, W.LPARAM]
EnumProc = C.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)
WM_CLOSE, WM_LBUTTONDOWN, WM_LBUTTONUP = 0x10, 0x201, 0x202


class KEYBDINPUT(C.Structure):
    _fields_ = [("vk", W.WORD), ("scan", W.WORD), ("flags", W.DWORD), ("time", W.DWORD), ("extra", C.c_size_t)]
class MOUSEINPUT(C.Structure):  # only here to give the union its real size
    _fields_ = [("pos", C.c_long * 2), ("data", W.DWORD * 3), ("extra", C.c_size_t)]
class INPUTUNION(C.Union):
    _fields_ = [("key", KEYBDINPUT), ("mouse", MOUSEINPUT)]
class INPUT(C.Structure):
    _fields_ = [("type", W.DWORD), ("u", INPUTUNION)]


def send_key(key, down):
    vk, scan, ext = key
    i = INPUT(1, INPUTUNION(key=KEYBDINPUT(vk, scan, (0 if down else 2) | ext, 0, 0)))
    user32.SendInput(1, C.byref(i), C.sizeof(INPUT))

def title(hwnd):
    b = C.create_unicode_buffer(300); user32.GetWindowTextW(hwnd, b, 300); return b.value

def class_name(hwnd):
    b = C.create_unicode_buffer(99); user32.GetClassNameW(hwnd, b, 99); return b.value

def windows(text):
    found = []
    def visit(h, _):
        if text in title(h) and user32.IsWindowVisible(h): found.append(h)
        return True
    user32.EnumWindows(EnumProc(visit), 0)
    return found

def size(hwnd):
    r = W.RECT(); user32.GetWindowRect(hwnd, C.byref(r)); return r.right - r.left, r.bottom - r.top

def page_size(hwnd):
    found = []
    def visit(h, _):
        if class_name(h) == "Chrome_RenderWidgetHostHWND": found.append(size(h))
        return True
    user32.EnumChildWindows(hwnd, EnumProc(visit), 0)
    return max(found, default=None)

def until(condition, seconds=9):
    end = time.time() + seconds
    while time.time() < end:
        if condition(): return True
        time.sleep(.05)
    return False


class Results:
    passed = failed = 0
    def check(self, name, ok, detail=""):
        if ok: self.passed += 1
        else: self.failed += 1
        print("PASS" if ok else "FAIL", name, "" if ok else detail)
    def finish(self):
        print(f"{self.passed} passed, {self.failed} failed")
        sys.exit(1 if self.failed else 0)


class Session:
    """Serves `routes`, opens the page in a throwaway Chrome profile and starts the app under test."""
    def __init__(self, name, get, post, window="900,700"):
        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *_): pass
            def do_GET(self):
                kind, body = get(self.path)
                self.send_response(200 if body is not None else 404)
                self.send_header("content-type", kind); self.end_headers()
                self.wfile.write(body or b"")
            def do_POST(self):
                post(json.loads(self.rfile.read(int(self.headers["content-length"]))))
                self.send_response(204); self.end_headers()
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        threading.Thread(target=self.server.serve_forever, daemon=True).start()
        self.url = f"http://127.0.0.1:{self.server.server_port}"
        self.name, self.window, self.app, self.hwnd = name, window, None, 0

    def __enter__(self):
        if not Path(EXE).exists(): sys.exit(f"{EXE} not found. See docs/development.md for the build command.")
        self.previous = user32.GetForegroundWindow()
        profile = Path(tempfile.gettempdir()) / "tailremote-keys-test-profile"
        self.chrome = subprocess.Popen([CHROME, f"--user-data-dir={profile}", "--no-first-run", "--no-default-browser-check",
            f"--window-size={self.window}", "--window-position=200,100", f"--app={self.url}"])
        if not until(lambda: windows(self.name)):
            self.chrome.terminate(); sys.exit("The test Chrome window did not open.")
        self.hwnd = windows(self.name)[0]
        return self

    def start_app(self):
        # --accept-injected also gives the test its own mutex, so the installed app can keep running.
        self.app = subprocess.Popen([EXE, "--accept-injected", f"--host-url={self.url}"])

    def focus(self):
        if user32.GetForegroundWindow() == self.hwnd: return True
        other, me = user32.GetWindowThreadProcessId(user32.GetForegroundWindow(), None), kernel32.GetCurrentThreadId()
        user32.AttachThreadInput(me, other, True); user32.SetForegroundWindow(self.hwnd); user32.AttachThreadInput(me, other, False)
        time.sleep(.3)
        return user32.GetForegroundWindow() == self.hwnd

    def __exit__(self, *_):
        if self.app: self.app.terminate()
        user32.PostMessageW(self.hwnd, WM_CLOSE, 0, 0)
        time.sleep(.7)
        if self.chrome.poll() is None: self.chrome.terminate()
        user32.SetForegroundWindow(self.previous)
