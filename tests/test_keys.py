"""Key remapping, checked from inside a real Chrome page.

    python tests/test_keys.py [path-to-exe] [--stress]

Takes the keyboard focus for about 15 seconds. Do not type while it runs.
"""
from common import *

PAGE = """<!doctype html><meta charset=utf-8><title>KeyTest · TailRemote</title><body tabindex=0>key test, closes itself<script>
let n=0;const send=e=>fetch('/log',{method:'POST',body:JSON.stringify({n:n++,...e})});
for(const t of ['keydown','keyup'])addEventListener(t,e=>{e.preventDefault();send({t,code:e.code,meta:e.metaKey,alt:e.altKey})},true);
addEventListener('mousedown',e=>send({t:'mousedown',code:'',meta:e.metaKey,alt:e.altKey}));
addEventListener('blur',()=>send({t:'blur',code:'',meta:false,alt:false}));document.body.focus()</script>""".encode()

EXT = 1
WIN, ALT, CTRL, SHIFT = (0x5B, 0x5B, EXT), (0xA4, 0x38, 0), (0xA2, 0x1D, 0), (0xA0, 0x2A, 0)
HANGUL, TAB, LEFT, F12 = (0x15, 0x38, EXT), (0x09, 0x0F, 0), (0x25, 0x4B, EXT), (0x7B, 0x58, 0)
A, V = (0x41, 0x1E, 0), (0x56, 0x2F, 0)

log, results = [], Results()
session = Session("KeyTest", lambda path: ("text/html", PAGE), log.append, window="500,300")

class LostFocus(Exception): pass

def press(*steps, gap=.03):
    """Steps are (key, down). Never sends a key to any other window."""
    for key, down in steps:
        if user32.GetForegroundWindow() != session.hwnd: raise LostFocus
        send_key(key, down); time.sleep(gap)

def tap(key): return [(key, 1), (key, 0)]
def chord(*keys): return [(k, 1) for k in keys] + [(k, 0) for k in reversed(keys)]
def release_modifiers():
    for key in (WIN, ALT, CTRL, SHIFT): send_key(key, 0)

def events():
    # The page numbers its events: separate fetches can arrive in a different order.
    ordered = sorted(log, key=lambda e: e["n"])
    return ordered, " ".join({"keydown": "+", "keyup": "-"}.get(e["t"], e["t"]) + e["code"] for e in ordered)

def case(name, action, expected):
    for _ in range(2):  # retry once if something else took the focus
        if not session.focus(): break
        time.sleep(.1); log.clear()
        try: action()
        except LostFocus:
            release_modifiers(); continue
        time.sleep(.3)
        raw, text = events()
        ok = text == expected if isinstance(expected, str) else expected(raw, text)
        return results.check(name, ok, f"\n     got: {text}")
    results.check(name, False, "(test window lost the focus)")

def during(modifier, expected):
    """Order matches, and every other key saw the modifier."""
    return lambda raw, text: text == expected and all(e[modifier] for e in raw if e["code"] not in ("MetaLeft", "AltLeft"))

FAST = [(ALT, 1), (V, 1), (V, 0), (ALT, 0), (A, 1), (A, 0)] * 5
FAST_RESULT = " ".join(["+MetaLeft +KeyV -KeyV -MetaLeft +KeyA -KeyA"] * 5)

def click():
    press((ALT, 1))
    user32.PostMessageW(session.hwnd, WM_LBUTTONDOWN, 1, (100 << 16) | 100); time.sleep(.1)
    user32.PostMessageW(session.hwnd, WM_LBUTTONUP, 0, (100 << 16) | 100)
    press((ALT, 0))

def leave_while_holding_alt():
    press((ALT, 1)); time.sleep(.1)
    user32.SetForegroundWindow(session.previous); time.sleep(.4)
    log.append({"n": 1e9, "t": "left" if user32.GetForegroundWindow() != session.hwnd else "stayed", "code": "", "meta": 0, "alt": 0})
    send_key(ALT, 0)
    if not session.focus(): raise LostFocus
    press(*tap(A))

def left_cleanly(raw, text):
    # Chrome drops keys sent to an unfocused window, so the key-up may never arrive. The viewer releases
    # everything on blur; what matters is that blur fires and nothing is still held afterwards.
    after = [e for e in raw if e["code"] == "KeyA"]
    return "left" in text and "blur" in text and len(after) == 2 and not any(e["meta"] or e["alt"] for e in after)

def stress(seconds=25):
    rounds = bad = 0
    end = time.time() + seconds
    while time.time() < end and session.focus():
        log.clear()
        try: press(*FAST, gap=.002)
        except LostFocus:
            release_modifiers(); continue
        time.sleep(.25); rounds += 1; bad += events()[1] != FAST_RESULT
    results.check(f"stress: {rounds} fast rounds in order", rounds > 0 and bad == 0, f"{bad} bad")

with session:
    if not until(session.focus, 3): sys.exit("ABORTED: the test window could not take the focus. Nothing was tested; run it again.")
    session.start_app(); time.sleep(1.5)
    try:
        case("Alt+V -> Cmd+V", lambda: press(*chord(ALT, V)), during("meta", "+MetaLeft +KeyV -KeyV -MetaLeft"))
        case("Alt+Tab -> Cmd+Tab", lambda: press(*chord(ALT, TAB)), during("meta", "+MetaLeft +Tab -Tab -MetaLeft"))
        case("Alt+Shift+A, Alt released first", lambda: press((ALT, 1), (SHIFT, 1), (A, 1), (A, 0), (ALT, 0), (SHIFT, 0)),
             "+MetaLeft +ShiftLeft +KeyA -KeyA -MetaLeft -ShiftLeft")
        case("Win+Left with repeat -> Option+Left", lambda: press((WIN, 1), (LEFT, 1), (LEFT, 1), (LEFT, 0), (WIN, 0)),
             during("alt", "+AltLeft +ArrowLeft +ArrowLeft -ArrowLeft -AltLeft"))
        case("Win alone -> Option, no Start menu", lambda: press(*tap(WIN)), "+AltLeft -AltLeft")
        case("Hangul with repeat -> one F18", lambda: press((HANGUL, 1), (HANGUL, 1), (HANGUL, 0)), "+F18 -F18")
        case("Alt+click -> Cmd+click", click, lambda raw, text: any(e["t"] == "mousedown" and e["meta"] for e in raw))
        case("fast typing keeps its order", lambda: press(*FAST, gap=.002), FAST_RESULT)
        toggle = lambda: press(*chord(CTRL, ALT, F12))
        case("Ctrl+Alt+F12 turns remapping off", toggle, lambda raw, text: "F12" not in text and text.count("+MetaLeft") == text.count("-MetaLeft"))
        case("off: Hangul is not F18", lambda: press(*tap(HANGUL)), lambda raw, text: "F18" not in text)
        case("Ctrl+Alt+F12 turns it on again", toggle, lambda raw, text: "F12" not in text)
        case("on again: Hangul -> F18", lambda: press(*tap(HANGUL)), "+F18 -F18")
        case("leaving with Alt held leaves nothing stuck", leave_while_holding_alt, left_cleanly)
        if "--stress" in sys.argv: stress()
    finally:
        release_modifiers()
results.finish()
