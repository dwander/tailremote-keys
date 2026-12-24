"""Window fitting, using TailRemote's real viewer layout.

    python tests/test_fit.py [path-to-exe]

Needs a TailRemote checkout next to this repository, or TAILREMOTE_WEB pointing at its web folder.
"""
from common import *

WEB = Path(os.environ.get("TAILREMOTE_WEB", ROOT.parent / "tailremote" / "web"))
if not (WEB / "zoom.js").exists(): sys.exit(f"{WEB} has no zoom.js. Set TAILREMOTE_WEB.")
KEEP_SIZE = 0x16  # SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE

display, layout, results = {}, {}, Results()

def set_mac(points, width, height):
    display.update(name="D", primary=True, width=points, height=height, pixelWidth=width, pixelHeight=height)

def get(path):
    if path == "/api/status": return "application/json", json.dumps({"name": "FitTest", "displays": [display]}).encode()
    if path == "/style.css": return "text/css", (WEB / "style.css").read_bytes()
    if path == "/zoom.js": return "text/javascript", (WEB / "zoom.js").read_bytes()
    return "text/html", (Path(__file__).parent / "viewer_page.html").read_bytes()

def expect_fit(name, width, height, seconds=9):
    """The page has the Mac's size and no scrollbars, and stays that way for 1.5 seconds."""
    since = [None]
    def settled():
        good = page_size(hwnd) == (width, height) and layout.get("video") == [width, height] and not layout["barV"] and not layout["barH"]
        since[0] = (since[0] or time.time()) if good else None
        return good and time.time() - since[0] > 1.5
    results.check(name, until(settled, seconds), f"page {page_size(hwnd)}, {layout}")

def toggle_fullscreen():
    before = size(hwnd)
    session.focus()
    user32.PostMessageW(hwnd, WM_LBUTTONDOWN, 1, (300 << 16) | 300); time.sleep(.05)
    user32.PostMessageW(hwnd, WM_LBUTTONUP, 0, (300 << 16) | 300)
    return until(lambda: size(hwnd) != before, 3)

def visit_fullscreen(seconds):
    entered = toggle_fullscreen(); time.sleep(seconds)
    results.check(f"  (full screen for {seconds}s and back)", toggle_fullscreen() and entered, size(hwnd))

def user_resize():
    user32.SetWindowPos(hwnd, 0, 0, 0, 1000, 800, KEEP_SIZE)

others = {h: size(h) for h in windows(" · TailRemote")}
set_mac(1920, 1920, 1200)
# Starts larger than the Mac: shrinking is what used to leave scrollbars behind.
with Session("FitTest", get, layout.update, window="2097,1364") as session:
    hwnd = session.hwnd
    session.start_app()
    expect_fit("new window fits without scrollbars", 1920, 1200)
    visit_fullscreen(1.5); expect_fit("back from full screen", 1920, 1200, 5)
    visit_fullscreen(.6); expect_fit("back from a short full screen", 1920, 1200, 5)
    user32.ShowWindow(hwnd, 3); time.sleep(1); user32.ShowWindow(hwnd, 9); expect_fit("back from maximized", 1920, 1200, 5)
    user_resize(); time.sleep(.5); visit_fullscreen(1); time.sleep(2.5)
    results.check("a size chosen by the user is kept", size(hwnd) == (1000, 800), size(hwnd))
    set_mac(1680, 1680, 1050); expect_fit("resolution change", 1680, 1050)
    work = W.RECT(); user32.SystemParametersInfoW(0x30, 0, C.byref(work), 0)
    room = work.right - work.left, work.bottom - work.top
    if room[0] >= 2600 and room[1] >= 1700:
        set_mac(1280, 2560, 1600); expect_fit("Retina uses physical pixels", 2560, 1600)
    else: print("SKIP Retina (monitor too small)")
    set_mac(7680, 7680, 4320)
    results.check("larger than the monitor is clamped", until(lambda: size(hwnd) == room), size(hwnd))
    time.sleep(1.5)
    user32.ShowWindow(hwnd, 3); time.sleep(.5); maximized = size(hwnd)
    set_mac(1920, 1920, 1200); time.sleep(2.5)
    results.check("maximized window is left alone", user32.IsZoomed(hwnd) and size(hwnd) == maximized, size(hwnd))
    user32.ShowWindow(hwnd, 9); expect_fit("fits after restore", 1920, 1200)
    time.sleep(1); user_resize(); time.sleep(.5)
    ctrl, alt, f11 = (0xA2, 0x1D, 0), (0xA4, 0x38, 0), (0x7A, 0x57, 0)
    for key, down in ((ctrl, 1), (alt, 1), (f11, 1), (f11, 0), (alt, 0), (ctrl, 0)): send_key(key, down); time.sleep(.03)
    expect_fit("Ctrl+Alt+F11 fits now", 1920, 1200, 5)
    results.check("other viewer windows are untouched", all(size(h) == s for h, s in others.items()))
results.finish()
