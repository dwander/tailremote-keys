using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

sealed record RemoteDisplay(string Name, bool Primary, int Width, int PixelWidth, int PixelHeight);

/// Reads the Mac's display size from TailRemote's own status endpoint.
sealed class HostStatus(string? fixedUrl)
{
    const string HostsKey = @"Software\TailRemoteKeys\Hosts";
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(4) };
    readonly Dictionary<string, DateTime> retryAfter = new();

    public List<RemoteDisplay>? Get(string hostName, bool force)
    {
        if (fixedUrl != null) return Fetch(fixedUrl, hostName);
        using var saved = Registry.CurrentUser.OpenSubKey(HostsKey);
        if (saved?.GetValue(hostName) is string url && Fetch(url, hostName) is { } known) return known;

        // Unknown or moved host: look for it on the tailnet, at most once a minute.
        if (!force && retryAfter.TryGetValue(hostName, out var t) && DateTime.UtcNow < t) return null;
        retryAfter[hostName] = DateTime.UtcNow.AddMinutes(1);
        foreach (string candidate in MacsOnTailnet(hostName))
            if (Fetch(candidate, hostName) is { } found)
            {
                using var key = Registry.CurrentUser.CreateSubKey(HostsKey);
                key.SetValue(hostName, candidate);
                return found;
            }
        return null;
    }

    List<RemoteDisplay>? Fetch(string baseUrl, string hostName)
    {
        try
        {
            using var doc = JsonDocument.Parse(http.GetStringAsync(baseUrl + "/api/status").GetAwaiter().GetResult());
            var root = doc.RootElement;
            if (root.GetProperty("name").GetString() != hostName) return null;
            return root.GetProperty("displays").EnumerateArray().Select(d => new RemoteDisplay(
                d.GetProperty("name").GetString() ?? "",
                d.TryGetProperty("primary", out var p) && p.ValueKind == JsonValueKind.True,
                d.GetProperty("width").GetInt32(),
                d.GetProperty("pixelWidth").GetInt32(),
                d.GetProperty("pixelHeight").GetInt32())).ToList();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException
            or KeyNotFoundException or InvalidOperationException or FormatException or UriFormatException) { return null; }
    }

    static List<string> MacsOnTailnet(string hostName)
    {
        string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe");
        var start = new ProcessStartInfo(File.Exists(installed) ? installed : "tailscale", "status --json")
        { RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true, UseShellExecute = false };
        try
        {
            using var process = Process.Start(start)!;
            using var doc = JsonDocument.Parse(process.StandardOutput.ReadToEnd());
            if (!doc.RootElement.TryGetProperty("Peer", out var peers) || peers.ValueKind != JsonValueKind.Object) return [];
            return peers.EnumerateObject().Select(p => p.Value)
                .Where(p => p.GetProperty("Online").GetBoolean() && p.GetProperty("OS").GetString() == "macOS")
                .OrderByDescending(p => p.GetProperty("HostName").GetString() == hostName)
                .Select(p => $"https://{p.GetProperty("DNSName").GetString()!.TrimEnd('.')}:7443").ToList();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or JsonException
            or KeyNotFoundException or InvalidOperationException) { return []; }
    }
}
