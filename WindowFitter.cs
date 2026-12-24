/// Sizes the viewer window so the page area equals the Mac's resolution at the viewer's 1:1 scale.
/// Runs on its own thread: network calls must never delay the keyboard hook.
sealed class WindowFitter
{
    const int TickMs = 250, SettleTicks = 6;
    const int ScrollbarCssPixels = 12; // web/style.css
    readonly HostStatus status;
    readonly Dictionary<nint, (int W, int H)> fitted = new(); // last remote size each window was fitted to
    readonly Dictionary<nint, Native.RECT> recheck = new();   // windows to fit once more after a resolution change
    readonly Dictionary<nint, Native.RECT> placed = new();    // window rectangle right after the last fit
    readonly Dictionary<nint, int> covering = new();          // maximized or full screen windows -> ticks left to settle
    readonly AutoResetEvent wake = new(false);
    readonly int pollMs;
    volatile bool manual;
    volatile bool auto;

    /// Raised on the worker thread with a message for the user.
    public event Action<string>? Failed;

    public bool Auto { get => auto; set { auto = value; wake.Set(); } }
    public void FitNow() { manual = true; wake.Set(); }

    public WindowFitter(string? fixedUrl, int pollMs = 5000)
    {
        this.pollMs = pollMs;
        status = new HostStatus(fixedUrl);
        new Thread(Run) { IsBackground = true, Name = "WindowFitter" }.Start();
    }

    void Run()
    {
        long nextPoll = 0;
        while (true)
        {
            wake.WaitOne(TickMs);
            if (manual) { manual = false; RunManual(); }
            else if (auto)
            {
                RefitReturning();
                if (Environment.TickCount64 >= nextPoll)
                {
                    foreach (nint hwnd in ViewerWindow.FindAll()) Fit(hwnd, false);
                    nextPoll = Environment.TickCount64 + pollMs;
                }
            }
            foreach (nint gone in fitted.Keys.Where(h => !Native.IsWindow(h)).ToArray())
            {
                fitted.Remove(gone); recheck.Remove(gone); placed.Remove(gone); covering.Remove(gone);
            }
        }
    }

    /// Coming back from full screen or maximized shrinks the page in one jump, which leaves the stale
    /// scrollbars described at Resize even though the window has its old size again.
    void RefitReturning()
    {
        foreach (var (hwnd, size) in fitted.ToArray())
        {
            if (!Native.IsWindow(hwnd) || Native.IsIconic(hwnd)) continue;
            if (Native.IsZoomed(hwnd) || IsFullscreen(hwnd)) { covering[hwnd] = SettleTicks; continue; }
            if (!covering.TryGetValue(hwnd, out int left)) continue;
            // Allow for the restore animation. If it never gets back to our size, the user chose another one.
            if (--left > 0) covering[hwnd] = left; else covering.Remove(hwnd);
            if (left == SettleTicks - 1 || !HasSize(hwnd, placed)) continue;
            covering.Remove(hwnd);
            if (Resize(hwnd, size.W, size.H)) Remember(hwnd, placed);
        }
    }

    static bool HasSize(nint hwnd, Dictionary<nint, Native.RECT> sizes) =>
        sizes.TryGetValue(hwnd, out var r) && Native.GetWindowRect(hwnd, out var now) && now.Width == r.Width && now.Height == r.Height;

    static void Remember(nint hwnd, Dictionary<nint, Native.RECT> sizes)
    {
        if (Native.GetWindowRect(hwnd, out var r)) sizes[hwnd] = r;
    }

    void RunManual()
    {
        var windows = ViewerWindow.FindAll();
        nint front = Native.GetForegroundWindow();
        nint hwnd = windows.Contains(front) ? front : windows.FirstOrDefault();
        string? error = hwnd == 0 ? "TailRemote 원격 창을 찾지 못했습니다." : Fit(hwnd, true);
        if (error != null) Failed?.Invoke(error);
    }

    string? Fit(nint hwnd, bool force)
    {
        if (Native.IsIconic(hwnd) || Native.IsZoomed(hwnd) || IsFullscreen(hwnd))
            return "최대화, 최소화 또는 전체 화면 상태에서는 크기를 맞추지 않습니다.";

        // "host · TailRemote" or "host · display · TailRemote"
        string title = ViewerWindow.Title(hwnd);
        int end = title.LastIndexOf(ViewerWindow.TitleMark, StringComparison.Ordinal);
        if (end <= 0) return "원격 창의 제목을 읽지 못했습니다.";
        string label = title[..end];
        List<RemoteDisplay>? displays = null;
        string host = label;
        displays = status.Get(label, force);
        int cut = label.IndexOf(" · ", StringComparison.Ordinal);
        if (displays == null && cut > 0) displays = status.Get(host = label[..cut], force);
        if (displays is not { Count: > 0 }) return "맥의 해상도를 읽지 못했습니다. Tailscale 연결을 확인해 주세요.";

        var display = displays.FirstOrDefault(d => label == host + " · " + d.Name)
            ?? displays.FirstOrDefault(d => d.Primary) ?? displays[0];
        if (display.PixelWidth <= 0 || display.PixelHeight <= 0) return "맥의 해상도를 읽지 못했습니다.";

        // Same rule as the viewer's 1:1 mode (web/zoom.js).
        double hostScale = display.Width > 0 ? (double)display.PixelWidth / display.Width : 1;
        int k = Math.Max(1, (int)Math.Round(Native.GetDpiForWindow(hwnd) / 96.0 / hostScale, MidpointRounding.AwayFromZero));
        var size = (W: display.PixelWidth * k, H: display.PixelHeight * k);
        bool known = fitted.TryGetValue(hwnd, out var last);
        // The stream can switch resolution after the window did, so repeat once unless the user resized it.
        bool again = HasSize(hwnd, recheck);
        recheck.Remove(hwnd);
        if (!force && !again && known && last == size) return null;
        if (!Resize(hwnd, size.W, size.H)) return "원격 창의 크기를 바꾸지 못했습니다.";
        fitted[hwnd] = size;
        Remember(hwnd, placed);
        if (known && last != size) Remember(hwnd, recheck);
        return null;
    }

    /// Sets the page area to width x height without leaving stale scrollbars in the viewer.
    /// Shrinking makes the viewer's centred picture overflow for a moment. The 12px scrollbars that
    /// appear then take the very space whose absence keeps them there. So start with room for both
    /// scrollbars, which makes them go away, then close in without ever cutting into the centring gap.
    static bool Resize(nint hwnd, int width, int height)
    {
        int pad = (int)Math.Ceiling(ScrollbarCssPixels * Native.GetDpiForWindow(hwnd) / 96.0);
        while (true)
        {
            if (!SetPage(hwnd, width + pad, height + pad, out bool userResized)) return false;
            if (userResized || pad == 0) return true;
            pad /= 2; // the picture sits at pad / 2, so this is the furthest it can shrink without overflow
        }
    }

    static bool SetPage(nint hwnd, int width, int height, out bool userResized)
    {
        userResized = false;
        var info = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfoW(Native.MonitorFromWindow(hwnd, 2), ref info)) return false;
        var work = info.rcWork;
        // The second pass corrects for browser chrome that changes height with the window width.
        for (int pass = 0; pass < 2; pass++)
        {
            if (!Native.GetWindowRect(hwnd, out var win) || !ViewerWindow.TryGetPage(hwnd, out var page)) return false;
            int w = Math.Min(width + win.Width - page.Width, work.Width);
            int h = Math.Min(height + win.Height - page.Height, work.Height);
            if (w == win.Width && h == win.Height) return true;
            int x = Math.Clamp(win.Left, work.Left, work.Right - w), y = Math.Clamp(win.Top, work.Top, work.Bottom - h);
            if (!Native.SetWindowPos(hwnd, 0, x, y, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE)) return false;
            if (!Native.GetWindowRect(hwnd, out var set)) return false;
            Thread.Sleep(150); // let the page lay out
            // If the user resized it meanwhile, their size wins.
            if (!Native.GetWindowRect(hwnd, out var now) || now.Width != set.Width || now.Height != set.Height)
            {
                userResized = true;
                return true;
            }
        }
        return true;
    }

    static bool IsFullscreen(nint hwnd)
    {
        var info = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        return Native.GetMonitorInfoW(Native.MonitorFromWindow(hwnd, 2), ref info) && Native.GetWindowRect(hwnd, out var r)
            && r.Left <= info.rcMonitor.Left && r.Top <= info.rcMonitor.Top
            && r.Right >= info.rcMonitor.Right && r.Bottom >= info.rcMonitor.Bottom;
    }
}
