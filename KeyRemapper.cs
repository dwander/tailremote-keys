using System.Runtime.InteropServices;

sealed class KeyRemapper : IDisposable
{
    const int LWin = 0x5B, RWin = 0x5C, LAlt = 0xA4, RAlt = 0xA5, Hangul = 0x15, F11 = 0x7A, F12 = 0x7B, F18 = 0x81;

    /// Key we swallowed -> what the viewer currently believes is held.
    readonly record struct Sent(int Vk, uint Scan, bool Ext, bool IsModifier);
    readonly Dictionary<(uint Scan, bool Ext), Sent> held = new();
    readonly KeySender sender = new();
    readonly Native.HookProc proc; // keeps the delegate alive
    readonly nint hook;
    readonly bool acceptInjected;
    nint heldWindow;
    (nint Hwnd, bool IsBrowser) browserCache;

    public bool Enabled { get; private set; } = true;
    public bool HangulAsF18 { get; set; } = true;
    public event Action? EnabledChanged;
    public event Action? FitRequested;

    public KeyRemapper(bool acceptInjected)
    {
        this.acceptInjected = acceptInjected;
        proc = OnKey;
        hook = Native.SetWindowsHookExW(Native.WH_KEYBOARD_LL, proc, Native.GetModuleHandleW(null), 0);
        if (hook == 0) throw new System.ComponentModel.Win32Exception();
    }

    public void SetEnabled(bool on)
    {
        if (Enabled == on) return;
        Enabled = on;
        if (!on) ReleaseAll();
        EnabledChanged?.Invoke();
    }

    /// Called on a timer: never leave keys stuck on the Mac after focus moves away.
    public void ReleaseIfUnfocused()
    {
        if (heldWindow != 0 && Native.GetForegroundWindow() != heldWindow) ReleaseAll();
    }

    void ReleaseAll()
    {
        // Entries stay (as Vk 0) so the matching physical key-up is still swallowed.
        foreach (var (key, k) in held.ToArray())
        {
            if (k.Vk != 0) sender.Send(heldWindow, k.Vk, k.Scan, k.Ext, false);
            held[key] = default;
        }
        heldWindow = 0;
    }

    nint TargetWindow()
    {
        nint hwnd = Native.GetForegroundWindow();
        if (hwnd == 0) return 0;
        if (!ViewerWindow.Title(hwnd).Contains(ViewerWindow.TitleMark, StringComparison.Ordinal)) return 0;
        if (browserCache.Hwnd != hwnd) browserCache = (hwnd, ViewerWindow.IsBrowser(hwnd));
        return browserCache.IsBrowser ? hwnd : 0;
    }

    nint OnKey(int code, nint wParam, nint lParam)
    {
        if (code == 0)
        {
            var k = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            bool injected = (k.flags & Native.LLKHF_INJECTED) != 0;
            if ((!injected || acceptInjected) && Handle(k)) return 1;
        }
        return Native.CallNextHookEx(hook, code, wParam, lParam);
    }

    /// Returns true to swallow the key.
    bool Handle(Native.KBDLLHOOKSTRUCT k)
    {
        int vk = (int)k.vkCode;
        bool ext = (k.flags & Native.LLKHF_EXTENDED) != 0, down = (k.flags & Native.LLKHF_UP) == 0;
        var id = (k.scanCode, ext);

        if (!down)
        {
            if (!held.Remove(id, out var up)) return false;
            if (up.Vk != 0) sender.Send(heldWindow, up.Vk, up.Scan, up.Ext, false);
            if (held.Count == 0) heldWindow = 0;
            return true;
        }

        // Ctrl+Alt+F12 toggles remapping, Ctrl+Alt+F11 fits the window. Both work everywhere.
        if (vk is F11 or F12 && AltHeld() && (Down(0x11) || held.Values.Any(s => s.Vk is 0xA2 or 0xA3)))
        {
            if (!held.ContainsKey(id)) {
                if (vk == F12) SetEnabled(!Enabled); else FitRequested?.Invoke();
                held[id] = default;
            }
            return true;
        }

        if (held.TryGetValue(id, out var prev))
        {
            if (prev.Vk == 0) return true;               // released early; ignore the rest of this press
            if (prev.Vk != F18) sender.Send(heldWindow, prev.Vk, prev.Scan, prev.Ext, true, true);
            return true;
        }

        if (!Enabled) return false;
        nint target = TargetWindow();
        if (target == 0) return false;
        if (heldWindow != 0 && heldWindow != target) ReleaseAll();

        Sent s;
        bool hangul = vk is Hangul or RAlt || (k.scanCode == 0x38 && ext);
        if (hangul) s = HangulAsF18 ? new(F18, 0x69, false, false) : new(RAlt, 0x38, true, true);
        else if (vk == LWin) s = new(LAlt, 0x38, false, true);
        else if (vk == RWin) s = new(RAlt, 0x38, true, true);
        else if (vk == LAlt) s = new(LWin, 0x5B, true, true);
        else
        {
            // Plain typing goes through Windows untouched. While Command/Option is held every key takes
            // the same direct route so the order is preserved.
            if (!held.Values.Any(h => h.IsModifier) && !sender.Busy) return false;
            if (Down(vk)) return false;                  // was already down natively
            s = new(vk, k.scanCode, ext, false);
        }

        heldWindow = target;
        sender.Send(target, s.Vk, s.Scan, s.Ext, true);
        // The dedicated Hangul key on 103/106 keyboards never reports a key-up, so send a full tap.
        if (hangul && k.scanCode is 0xF1 or 0xF2) { sender.Send(target, s.Vk, s.Scan, s.Ext, false); return true; }
        held[id] = s;
        return true;
    }

    bool AltHeld() => Down(0x12) || held.ContainsKey((0x38, false));
    static bool Down(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    public void Dispose()
    {
        Native.UnhookWindowsHookEx(hook);
        ReleaseAll();
        sender.Drain(500);
    }
}
