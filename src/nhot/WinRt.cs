using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Nhot.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Nhot;

/// <summary>What plays in Spotify, a browser, or any app that tells Windows.</summary>
sealed class MediaApps : IMediaApps
{
    GlobalSystemMediaTransportControlsSessionManager? manager;
    GlobalSystemMediaTransportControlsSession? session;
    CancellationTokenSource stop = new();
    string coverOf = "", cover = "", chosen = "";
    HashSet<string> sounding = [];
    /// <summary>Who played, the latest first.</summary>
    readonly List<string> order = [];
    int looks;
    Outside? last; int missed;
    /// <summary>Between two videos a browser has nothing to report for a moment. That is not the end.</summary>
    Outside? Steady(Outside? o) { if (o != null) { missed = 0; return last = o; } return ++missed < 6 ? last : last = null; }
    public event Action<Outside?>? Changed;

    public void Start() => _ = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            try { manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); Changed?.Invoke(Steady(await Read())); }
            catch (Exception) { manager = null; missed = 9; Changed?.Invoke(last = null); await Task.Delay(8000); } // this service restarts now and then
            await Task.Delay(400);
        }
    });
    public void Stop() => stop.Cancel();

    /// <summary>nhot' own player shows up there too.</summary>
    static bool Own(string id) => id.Contains("nhot", StringComparison.OrdinalIgnoreCase) || id.Contains("msedgewebview2", StringComparison.OrdinalIgnoreCase);

    async Task<Outside?> Read()
    {
        var all = manager!.GetSessions().Where(s => !Own(s.SourceAppUserModelId) && s.GetPlaybackInfo()?.PlaybackStatus is not (GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped)).ToList();
        static bool On(GlobalSystemMediaTransportControlsSession s) => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var now = manager.GetCurrentSession()?.SourceAppUserModelId;
        var sound = all.Where(On).ToList(); var ids = sound.Select(s => s.SourceAppUserModelId).ToHashSet();
        // What started last is on show, and stays there when it is paused, whatever else lies open.
        string Id(GlobalSystemMediaTransportControlsSession s) => s.SourceAppUserModelId;
        foreach (var s in sound.Where(s => !sounding.Contains(Id(s)))) { order.Remove(Id(s)); order.Insert(0, Id(s)); }
        session = sound.Find(s => !sounding.Contains(s.SourceAppUserModelId)) ?? sound.Find(s => s.SourceAppUserModelId == chosen) ?? sound.Find(s => s.SourceAppUserModelId == now) ?? sound.FirstOrDefault()
            ?? all.Find(s => Id(s) == chosen) ?? all.Where(s => order.Contains(Id(s))).MinBy(s => order.IndexOf(Id(s))) ?? all.Find(s => s.SourceAppUserModelId == now) ?? all.FirstOrDefault();
        sounding = ids; chosen = session?.SourceAppUserModelId ?? chosen;
        if (session == null) return null;
        var p = await session.TryGetMediaPropertiesAsync();
        if (p == null || string.IsNullOrWhiteSpace(p.Title)) return null;
        var key = p.Title + "\n" + p.Artist;
        // The title of another tab arrives first, its picture a moment later: look again for a while.
        if (key != coverOf) { coverOf = key; looks = 10; }
        if (looks > 0) { looks--; cover = await Cover(p.Thumbnail); }
        var t = session.GetTimelineProperties(); var playing = On(session); var rate = session.GetPlaybackInfo()?.PlaybackRate is > 0.05 and < 16 and var x ? x : 1;
        var at = t.Position.TotalSeconds + (playing && t.LastUpdatedTime.Year > 2000 ? Math.Max(0, (DateTimeOffset.Now - t.LastUpdatedTime).TotalSeconds) * rate : 0);
        var length = (t.EndTime - t.StartTime).TotalSeconds;
        var name = Name(session.SourceAppUserModelId, out var known);
        return new(name, p.Title, p.Artist ?? "", p.AlbumTitle ?? "", length > 0 ? Math.Min(at, length) : at, length, playing, cover, known, rate);
    }

    static async Task<string> Cover(IRandomAccessStreamReference? r)
    {
        if (r == null) return "";
        try
        {
            using var s = await r.OpenReadAsync(); using var m = new MemoryStream();
            await s.AsStreamForRead().CopyToAsync(m);
            return m.Length is > 0 and < 4_000_000 ? "data:image/png;base64," + Convert.ToBase64String(m.ToArray()) : "";
        }
        catch (Exception) { return ""; }
    }

    static string Name(string id, out bool known)
    {
        known = true;
        foreach (var (k, v) in new[] { ("spotify", "Spotify"), ("chrome", "Chrome"), ("edge", "Edge"), ("firefox", "Firefox"), ("coccoc", "Cốc Cốc"), ("brave", "Brave"), ("opera", "Opera"), ("vivaldi", "Vivaldi"), ("zune", "Media Player"), ("apple", "Apple Music"), ("zing", "Zing MP3"), ("tiktok", "TikTok"), ("discord", "Discord") })
            if (id.Contains(k, StringComparison.OrdinalIgnoreCase)) return v;
        known = false;
        return Path.GetFileNameWithoutExtension(id.Split('!')[^1]);
    }

    async void Tell(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> what) { try { if (session is { } s) await what(s); } catch (Exception) { /* the app is gone */ } }
    public void Toggle() => Tell(s => s.TryTogglePlayPauseAsync());
    public void Pause() => Tell(s => s.TryPauseAsync());
    public void Next() => Tell(s => s.TrySkipNextAsync());
    public void Previous() => Tell(s => s.TrySkipPreviousAsync());
    public void Seek(double to) => Tell(s => s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(to).Ticks));
}

/// <summary>The notifications of other apps. Windows lets them be read, and only that: an answer has to be typed in the app itself.</summary>
sealed class Toasts
{
    public string Access { get; private set; } = "none";
    public event Action<Notice, string>? Arrived;
    readonly Dictionary<string, string> logos = [];
    HashSet<uint>? seen;
    bool busy;

    public void Start(Dispatcher ui)
    {
        Ask();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += async (_, _) => { if (busy || Access == "none") return; busy = true; try { await Read(); } finally { busy = false; } };
        t.Start();
    }

    public async void Ask()
    {
        try { Access = await UserNotificationListener.Current.RequestAccessAsync() == UserNotificationListenerAccessStatus.Allowed ? "ok" : "denied"; }
        catch (Exception) { Access = "none"; }
    }

    async Task Read()
    {
        try
        {
            if (Access != "ok") { if (UserNotificationListener.Current.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed) return; Access = "ok"; }
            var all = await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast);
            var fresh = seen == null ? [] : all.Where(n => !seen.Contains(n.Id)).OrderBy(n => n.CreationTime).ToList();
            seen = [.. all.Select(n => n.Id)];
            foreach (var n in fresh) if (await Make(n) is { } made) Arrived?.Invoke(made.Item1, made.Item2);
        }
        catch (COMException) { /* asked again in a second */ }
        catch (UnauthorizedAccessException) { Access = "denied"; }
    }

    /// <summary>The picture of the app. Windows does not hand on the one of the sender.</summary>
    async Task<string> Logo(UserNotification n, string id)
    {
        if (logos.TryGetValue(id, out var have)) return have;
        var found = "";
        try
        {
            using var s = await n.AppInfo.DisplayInfo.GetLogo(new(64, 64)).OpenReadAsync();
            using var m = new MemoryStream(); await s.AsStreamForRead().CopyToAsync(m);
            if (m.Length > 0) found = "data:image/png;base64," + Convert.ToBase64String(m.ToArray());
        }
        catch (Exception) { /* some desktop apps have none */ }
        return logos[id] = found;
    }

    static readonly string[] Chats = ["zalo", "messenger", "telegram", "discord", "teams", "whatsapp", "slack", "viber", "skype", "signal", "line", "instagram"];

    async Task<(Notice, string)?> Make(UserNotification n)
    {
        var lines = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
        if (lines is not { Count: > 0 }) return null;
        string app = "", id = "";
        try { app = n.AppInfo.DisplayInfo.DisplayName; id = n.AppInfo.AppUserModelId; } catch (Exception) { /* some desktop apps have no card */ }
        if (id.Contains("nhot", StringComparison.OrdinalIgnoreCase)) return null;
        string[] colors = ["#2A7AB8", "#2C8F5B", "#B36A1C", "#8A4FB0", "#C94C7C", "#33474F"];
        var chat = Chats.Any(c => app.Split(' ').Any(w => w.Equals(c, StringComparison.OrdinalIgnoreCase)));
        return (new("message", colors[lines[0].Sum(c => c) % colors.Length], lines[0], string.Join(" ", lines.Skip(1)), chat && id.Length > 0 ? "Trả lời" : "", Do: id.Length > 0 ? () => Machine.Open(@"shell:AppsFolder\" + id) : null, Message: true) { App = app, Picture = await Logo(n, id.Length > 0 ? id : app) }, id);
    }
}

/// <summary>Bluetooth headphones and what they say of their battery. -1 where they say nothing.</summary>
sealed class Headphones
{
    public sealed record State(string Name, int Left = -1, int Right = -1, int Case = -1, int Single = -1);
    public State? Now { get; private set; }
    public event Action<string, string>? Connected;
    readonly CancellationTokenSource stop = new();
    BluetoothLEAdvertisementWatcher? air;
    (int Left, int Right, int Case, DateTime At) pods;

    public void Start() => _ = Task.Run(async () =>
    {
        var first = true;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var name = await Name();
                if (name == null) { Now = null; StopAir(); }
                else
                {
                    var fresh = Now?.Name != name;
                    if (IsPods(name)) { Listen(); if (fresh) await Task.Delay(4000); }
                    Now = IsPods(name) && DateTime.Now - pods.At < TimeSpan.FromMinutes(10) ? new(name, pods.Left, pods.Right, pods.Case) : new(name, Single: Percent(name));
                    if (fresh && !first) Connected?.Invoke(name, Now.Single >= 0 ? $"Đã kết nối, pin {Now.Single}%" : Now.Left >= 0 || Now.Right >= 0 ? $"Trái {Say(Now.Left)}, phải {Say(Now.Right)}" : "Đã kết nối");
                }
                first = false;
            }
            catch (Exception) { /* Bluetooth is off, or there is none */ }
            await Task.Delay(8000);
        }
    });

    static string Say(int v) => v < 0 ? "?" : v + "%";
    public void Stop() { stop.Cancel(); StopAir(); }
    void StopAir() { try { air?.Stop(); } catch (Exception) { } air = null; }
    static bool IsPods(string n) => n.Contains("AirPods", StringComparison.OrdinalIgnoreCase) || n.Contains("Beats", StringComparison.OrdinalIgnoreCase);

    static async Task<string?> Name()
    {
        foreach (var d in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)))
        {
            using var b = await BluetoothDevice.FromIdAsync(d.Id);
            if (b?.ClassOfDevice.MajorClass == BluetoothMajorClass.AudioVideo) return b.Name;
        }
        return null;
    }

    /// <summary>The level Windows itself shows in its Bluetooth settings.</summary>
    static int Percent(string name)
    {
        const string key = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
        using var find = new System.Management.ManagementObjectSearcher("SELECT * FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'BTH%'");
        foreach (System.Management.ManagementObject o in find.Get())
        {
            if (o["Name"] is not string n || !n.StartsWith(name, StringComparison.OrdinalIgnoreCase)) continue;
            object?[] args = [new[] { key }, null];
            o.InvokeMethod("GetDeviceProperties", args!);
            if (args[1] is System.Management.ManagementBaseObject[] { Length: > 0 } got && got[0].Properties.Cast<System.Management.PropertyData>().FirstOrDefault(p => p.Name == "Data")?.Value is { } v) return Convert.ToInt32(v);
        }
        return -1;
    }

    /// <summary>AirPods say nothing to Windows, but tell everyone near in their adverts, in steps of ten.</summary>
    void Listen()
    {
        if (air != null) return;
        air = new() { ScanningMode = BluetoothLEScanningMode.Passive };
        air.SignalStrengthFilter.InRangeThresholdInDBm = -65;
        air.Received += (_, e) =>
        {
            foreach (var m in e.Advertisement.ManufacturerData.Where(m => m.CompanyId == 0x004C && m.Data.Length >= 8))
            {
                var d = new byte[m.Data.Length]; using (var r = DataReader.FromBuffer(m.Data)) r.ReadBytes(d);
                if (d[0] != 7 || d[1] != 25) continue;
                static int P(int n) => n <= 10 ? n * 10 : -1;
                var (a, b) = (P(d[6] >> 4), P(d[6] & 15));
                pods = (d[5] & 0x20) != 0 ? (a, b, P(d[7] & 15), DateTime.Now) : (b, a, P(d[7] & 15), DateTime.Now);
            }
        };
        air.Start();
    }
}
