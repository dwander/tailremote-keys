using System.Text;

/// Recognises the browser window that shows the TailRemote viewer.
static class ViewerWindow
{
    public const string TitleMark = " · TailRemote";
    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "brave", "whale" };

    public static string Title(nint hwnd)
    {
        var text = new StringBuilder(512);
        Native.GetWindowTextW(hwnd, text, text.Capacity);
        return text.ToString();
    }

    public static string ClassName(nint hwnd)
    {
        var text = new StringBuilder(64);
        Native.GetClassNameW(hwnd, text, text.Capacity);
        return text.ToString();
    }

    public static bool IsBrowser(nint hwnd)
    {
        if (!ClassName(hwnd).StartsWith("Chrome_WidgetWin_")) return false;
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); return Browsers.Contains(p.ProcessName); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    public static List<nint> FindAll()
    {
        var found = new List<nint>();
        Native.EnumWindows((h, _) =>
        {
            if (Native.IsWindowVisible(h) && Title(h).Contains(TitleMark, StringComparison.Ordinal) && IsBrowser(h)) found.Add(h);
            return true;
        }, 0);
        return found;
    }

    /// The web page area: the largest visible renderer child, in physical pixels.
    public static bool TryGetPage(nint hwnd, out Native.RECT page)
    {
        Native.RECT best = default;
        Native.EnumChildWindows(hwnd, (h, _) =>
        {
            if (Native.IsWindowVisible(h) && ClassName(h) == "Chrome_RenderWidgetHostHWND" && Native.GetWindowRect(h, out var r)
                && (long)r.Width * r.Height > (long)best.Width * best.Height) best = r;
            return true;
        }, 0);
        page = best;
        return best.Width > 0 && best.Height > 0;
    }
}
