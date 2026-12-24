using Microsoft.Win32;

static class Program
{
    const string SettingsKey = @"Software\TailRemoteKeys", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", AppName = "TailRemoteKeys";

    static Icon LoadIcon(string name)
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream(name)!;
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    [STAThread]
    static void Main(string[] args)
    {
        // --accept-injected and --host-url=... are for automated tests only.
        bool test = args.Contains("--accept-injected");
        string? hostUrl = args.FirstOrDefault(a => a.StartsWith("--host-url="))?["--host-url=".Length..];
        using var mutex = new Mutex(true, @"Local\TailRemoteKeys" + (test ? "Test" : ""), out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();

        using var remapper = new KeyRemapper(test);
        var fitter = new WindowFitter(hostUrl, test ? 700 : 5000);
        remapper.FitRequested += fitter.FitNow;
        using (var key = Registry.CurrentUser.OpenSubKey(SettingsKey))
        {
            remapper.HangulAsF18 = key?.GetValue("HangulAsF18") is not 0;
            fitter.Auto = key?.GetValue("AutoFit") is not 0;
        }

        var enabled = new ToolStripMenuItem("키 변환 사용 (Ctrl+Alt+F12)") { Checked = true };
        enabled.Click += (_, _) => remapper.SetEnabled(!remapper.Enabled);

        var f18 = new ToolStripMenuItem("한/영 → F18");
        var option = new ToolStripMenuItem("한/영 → 오른쪽 Option");
        void ShowHangul() { f18.Checked = remapper.HangulAsF18; option.Checked = !remapper.HangulAsF18; }
        void SetHangul(bool on)
        {
            remapper.HangulAsF18 = on;
            using var key = Registry.CurrentUser.CreateSubKey(SettingsKey);
            key.SetValue("HangulAsF18", on ? 1 : 0);
            ShowHangul();
        }
        f18.Click += (_, _) => SetHangul(true);
        option.Click += (_, _) => SetHangul(false);
        ShowHangul();

        var fitNow = new ToolStripMenuItem("원격 창 크기 맞추기 (Ctrl+Alt+F11)", null, (_, _) => fitter.FitNow());
        var autoFit = new ToolStripMenuItem("창 크기 자동 맞춤") { Checked = fitter.Auto };
        autoFit.Click += (_, _) =>
        {
            autoFit.Checked = fitter.Auto = !fitter.Auto;
            using var key = Registry.CurrentUser.CreateSubKey(SettingsKey);
            key.SetValue("AutoFit", fitter.Auto ? 1 : 0);
        };

        var autostart = new ToolStripMenuItem("Windows 시작 시 실행");
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey)) autostart.Checked = run?.GetValue(AppName) != null;
        autostart.Click += (_, _) =>
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            if (autostart.Checked) run.DeleteValue(AppName, false);
            else run.SetValue(AppName, $"\"{Environment.ProcessPath}\"");
            autostart.Checked = !autostart.Checked;
        };

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([enabled, new ToolStripSeparator(), f18, option, new ToolStripSeparator(), fitNow, autoFit, new ToolStripSeparator(), autostart,
            new ToolStripMenuItem("종료", null, (_, _) => Application.Exit())]);

        using Icon onIcon = LoadIcon("app.ico"), offIcon = LoadIcon("off.ico");
        using var tray = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
        void ShowState()
        {
            enabled.Checked = remapper.Enabled;
            tray.Icon = remapper.Enabled ? onIcon : offIcon;
            tray.Text = remapper.Enabled ? "TailRemote 키 변환: 켜짐" : "TailRemote 키 변환: 꺼짐";
        }
        // Raised inside the keyboard hook: defer UI work so the hook returns immediately.
        _ = menu.Handle;
        remapper.EnabledChanged += () => menu.BeginInvoke(ShowState);
        fitter.Failed += message => menu.BeginInvoke(() => tray.ShowBalloonTip(4000, "TailRemote 창 크기", message, ToolTipIcon.Info));
        ShowState();

        using var timer = new System.Windows.Forms.Timer { Interval = 100, Enabled = true };
        timer.Tick += (_, _) => remapper.ReleaseIfUnfocused();
        Application.Run();
        tray.Visible = false;
    }
}
