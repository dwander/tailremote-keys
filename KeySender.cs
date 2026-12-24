using System.Collections.Concurrent;

/// Delivers key messages straight to the viewer window, in order, off the hook thread.
/// Going around the global input queue keeps Windows from acting on Win+Tab, Win+V and so on.
sealed class KeySender
{
    readonly record struct Item(nint Hwnd, int Vk, uint Scan, bool Ext, bool Down, bool Repeat);

    readonly BlockingCollection<Item> queue = new();
    readonly HashSet<int> modifiers = new(); // worker thread only
    uint attachedTo;                         // worker thread only
    int pending;

    public bool Busy => Volatile.Read(ref pending) > 0;

    public KeySender() => new Thread(Run) { IsBackground = true, Name = "KeySender" }.Start();

    public void Send(nint hwnd, int vk, uint scan, bool ext, bool down, bool repeat = false)
    {
        Interlocked.Increment(ref pending);
        queue.Add(new Item(hwnd, vk, scan, ext, down, repeat));
    }

    /// Waits for queued releases before exit.
    public void Drain(int ms) => SpinWait.SpinUntil(() => !Busy, ms);

    void Run()
    {
        foreach (var k in queue.GetConsumingEnumerable())
        {
            try
            {
                bool modifier = StateKeys(k.Vk).Length > 0;
                if (modifier && !k.Repeat)
                {
                    // Chrome reads modifiers when it handles a message, so let earlier keys finish first.
                    if (!k.Down) Thread.Sleep(10);
                    if (k.Down) { Attach(k.Hwnd); modifiers.Add(k.Vk); }
                    else modifiers.Remove(k.Vk);
                    SetState(k.Vk, k.Down);
                }
                else foreach (int vk in modifiers) SetState(vk, true);
                Post(k);
                if (modifiers.Count == 0) Detach();
            }
            finally { Interlocked.Decrement(ref pending); }
        }
    }

    static void Post(Item k)
    {
        uint lp = 1u | ((k.Scan & 0xFF) << 16) | (k.Ext ? 1u << 24 : 0);
        if (!k.Down) lp |= 0xC0000000;
        else if (k.Repeat) lp |= 0x40000000;
        Native.PostMessageW(k.Hwnd, k.Down ? Native.WM_KEYDOWN : Native.WM_KEYUP, GenericVk(k.Vk), unchecked((int)lp));
    }

    // Lets the page see metaKey/altKey, which clipboard sync and Cmd+click depend on.
    // The state only survives while our thread shares input state with the viewer's thread,
    // so stay attached for as long as a modifier is held.
    void Attach(nint hwnd)
    {
        uint target = Native.GetWindowThreadProcessId(hwnd, out _);
        if (target == attachedTo) return;
        Detach();
        if (target != 0 && Native.AttachThreadInput(Native.GetCurrentThreadId(), target, true)) attachedTo = target;
    }

    void Detach()
    {
        if (attachedTo == 0) return;
        Native.AttachThreadInput(Native.GetCurrentThreadId(), attachedTo, false);
        attachedTo = 0;
    }

    void SetState(int key, bool down)
    {
        if (attachedTo == 0) return;
        var s = new byte[256];
        if (!Native.GetKeyboardState(s)) return;
        foreach (int vk in StateKeys(key)) s[vk] = (byte)((s[vk] & 1) | (down ? 0x80 : 0));
        Native.SetKeyboardState(s);
    }

    static int GenericVk(int vk) => vk switch
    {
        0xA0 or 0xA1 => 0x10,
        0xA2 or 0xA3 => 0x11,
        0xA4 or 0xA5 => 0x12,
        _ => vk,
    };

    static int[] StateKeys(int vk) => vk switch
    {
        >= 0xA0 and <= 0xA5 => [vk, GenericVk(vk)],
        0x5B or 0x5C => [vk],
        _ => [],
    };
}
