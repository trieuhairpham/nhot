using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using Nhot.Core;

namespace Nhot;

/// <summary>The computer nhot runs on: sound, screen, clipboard, files, power, network, and what other apps play and say.</summary>
sealed class Machine(Engine engine, HttpClient http)
{
    sealed record Clip(string Text, string Image, BitmapSource? Picture);

    /// <summary>A new one each time: it belongs to the thread that made it.</summary>
    static MMDeviceEnumerator devices => new();
    readonly List<Clip> clips = [];
    readonly global::System.Collections.Concurrent.ConcurrentDictionary<string, (string Name, string Icon)> apps = [];
    readonly List<FileSystemWatcher> watchers = [];
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly MediaApps media = new();
    readonly Toasts toasts = new();
    readonly Headphones buds = new();
    readonly Deeds deeds = new(Dispatcher.CurrentDispatcher, new());
    nint handle;
    int brightness = -1;
    bool copyingBack;

    // ---------------------------------------------------------------- start and stop

    public void Start(nint bar)
    {
        handle = bar;
        HwndSource.FromHwnd(bar)!.AddHook(Hook);
        Win32.AddClipboardFormatListener(bar);
        Win32.RegisterHotKey(bar, 1, 1 | 2 | 0x4000, 0x4D); // Ctrl + Alt + M
        engine.Apps = media;
        media.Changed += o => ui.BeginInvoke(() => engine.Outside(o));
        toasts.Arrived += (n, id) => ui.BeginInvoke(() =>
        {
            if (engine.Settings.HideBanners && engine.Settings.Notifications && id.Length > 0) Banners.Hide(id);
            engine.Show(engine.Settings.NoticeReply || n.Button != "Trả lời" ? n : n with { Button = "" });
        });
        if (!engine.Settings.HideBanners) _ = Task.Run(Banners.Restore);
        buds.Connected += (name, text) => ui.BeginInvoke(() => { if (engine.Settings.NoticeBuds) engine.Show(new("headphones", "#2F6FDB", name, text, Do: () => Open("ms-settings:bluetooth"))); });
        deeds.Volume += (v, off) =>
        {
            if (engine.Settings.NoticeVolume) Now(new(off || v == 0 ? "volumeOff" : "volume", off ? "#5A5A5E" : "#0A84FF", off ? "Đã tắt tiếng" : "Âm lượng", $"{v}%", Do: () => Open("ms-settings:sound")) { Level = off ? 0 : v });
        };
        deeds.Brightness += v => { brightness = v; if (engine.Settings.NoticeVolume) Now(new("sun", "#E0A100", "Độ sáng", $"{v}%") { Level = v }); };
        deeds.Pasted += () =>
        {
            if (!engine.Settings.NoticeCopy || !holds || Win32.Covered(Win32.MonitorOf(Win32.GetForegroundWindow()))) return; // in a game these keys mean something else
            Now(new("clipboard", "#2C8F5B", "Đã dán", copied));
        };
        media.Start(); toasts.Start(ui); buds.Start(); deeds.Start(); Copied(3, true);
        WatchFiles();
        NetworkChange.NetworkAvailabilityChanged += (_, e) => Tell(e.IsAvailable ? new("check", "#2C8F5B", "Có mạng lại", "Nghe tiếp thôi") : new("x", "#B3402F", "Mất mạng", "Nhạc có thể bị dừng", Do: () => Open("ms-settings:network")));
        var slow = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        slow.Tick += (_, _) => Look();
        slow.Start();
        Look();
        _ = Task.Run(ReadBrightness);
    }

    public void Stop() { foreach (var w in watchers) w.Dispose(); media.Stop(); buds.Stop(); deeds.Stop(); }

    /// <summary>The answer to something just done: on the bar at once, not at the next round.</summary>
    void Now(Notice n) { engine.Show(n); engine.Flush(); }

    void Tell(Notice n) => ui.BeginInvoke(() => { if (engine.Settings.NoticeSystem) engine.Show(n); });

    nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x31D) ui.BeginInvoke(DispatcherPriority.Background, () => Copied(3));
        if (msg == 0x312) { var on = FlipMic(); engine.Show(new(on ? "mic" : "micOff", on ? "#2C8F5B" : "#B3402F", on ? "Đã bật mic" : "Đã tắt mic", "Ctrl + Alt + M để đổi lại"), true); handled = true; }
        return 0;
    }

    public static void Open(string what)
    {
        try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException) { }
    }

    // ---------------------------------------------------------------- what the panel shows

    /// <summary>Asked for on a thread of its own: some of it takes long enough to hold up what moves.</summary>
    /// <summary>"", "none" (this is the newest), "found", "busy" or "failed".</summary>
    public string Update = "";
    public Task<object> Describe() { var kept = clips.ToArray(); var screens = Win32.Taskbars().Count; return Task.Run(async () => { await Task.WhenAny(Radios.Look(), Task.Delay(400)); return Describe(kept, screens); }); }

    object Describe(Clip[] clips, int screens) => new
    {
        master = Try(() => { using var d = Out(); return Math.Round(d.AudioEndpointVolume.MasterVolumeLevelScalar * 100.0); }, 0),
        volumes = Try(Volumes, []),
        outputs = Try(Outputs, []),
        mic = Try(() => { using var d = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications); return !d.AudioEndpointVolume.Mute; }, true),
        radio = Radios.Now, specs = Computer.Parts, net = Net(), meeting = NextMeeting(),
        brightness, clips = clips.Select(c => new { text = c.Text, image = c.Image }), monitors = screens,
        startup = StartsWithWindows, notifications = toasts.Access, cpu = (int)Math.Round(cpu), ram = Ram(), disk = Disk(), battery = Battery(),
        taskbar = Try<object?>(() => TaskbarSettings.Now, null), version = Release.Name(new(App.Version)), update = Update,
        buds = buds.Now is { } b ? new { name = b.Name, left = b.Left, right = b.Right, @case = b.Case, single = b.Single } : null,
    };

    long netBytesIn, netBytesOut; DateTime netAt;
    /// <summary>What the connection is, and how much went through since the last time it was asked.</summary>
    object? Net()
    {
        try
        {
            var n = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(x => x.OperationalStatus == OperationalStatus.Up && x.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) && x.GetIPProperties().GatewayAddresses.Count > 0);
            if (n == null) return null;
            var s = n.GetIPStatistics(); var at = DateTime.UtcNow; var t = (at - netAt).TotalSeconds;
            var (i, o) = (s.BytesReceived - netBytesIn, s.BytesSent - netBytesOut);
            (netBytesIn, netBytesOut, netAt) = (s.BytesReceived, s.BytesSent, at);
            var known = t is > 0.2 and < 10 && i >= 0 && o >= 0;
            return new { name = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Ethernet", down = known ? i / t : -1, up = known ? o / t : -1 };
        }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException) { return null; }
    }

    /// <summary>How full the drive with Windows on it is, in percent. -1 when it does not say.</summary>
    static int Disk()
    {
        try { var d = new System.IO.DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory)!); return d.TotalSize > 0 ? (int)Math.Round(100.0 * (d.TotalSize - d.TotalFreeSpace) / d.TotalSize) : -1; }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { return -1; }
    }

    string NextMeeting()
    {
        if (!calendar.StartsWith("https://")) return "";
        var n = DateTime.Now; var m = meetings.Where(m => m.Start > n && m.Start < n.AddHours(1)).MinBy(m => m.Start);
        return m == null ? "Không có họp trong 1 giờ tới" : m.Start.ToString("HH:mm") + " " + m.Title;
    }

    static T Try<T>(Func<T> f, T otherwise) { try { return f(); } catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or UnauthorizedAccessException or InvalidOperationException) { return otherwise; } }

    async void Flip(Task<bool> job, string page)
    {
        if (await job) return;
        engine.Toast("Windows không cho đổi từ đây, bạn chỉnh trong Cài đặt nhé"); Open(page);
    }

    public void Do(string a, JsonElement m)
    {
        string S(string k) => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        int N() => m.TryGetProperty("v", out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : 0;
        switch (a)
        {
            case "setVolume": deeds.Mine(); Try(() => { SetVolume(S("id"), Math.Clamp(N(), 0, 100) / 100f); return 0; }, 0); break;
            case "output": Try(() => { Speaker.Use(S("id")); return 0; }, 0); break;
            case "mic": FlipMic(); break;
            case "brightness": deeds.Mine(); brightness = Math.Clamp(N(), 0, 100); SetBrightness(); break;
            case "startup": StartsWithWindows = !StartsWithWindows; break;
            case "taskbar":
                var on = m.TryGetProperty("v", out var want) && want.ValueKind == JsonValueKind.True;
                if (!TaskbarSettings.Set(S("k"), on)) { engine.Toast("Windows không cho app ngoài đổi mục này, bạn chỉnh trong Cài đặt nhé"); Open("ms-settings:taskbar"); }
                break;
            case "tidy":
                // Only what takes room goes; the search button stays as it is.
                var all = TaskbarSettings.Set("view", false) & TaskbarSettings.Set("center", false) & TaskbarSettings.Set("widgets", false);
                engine.Toast(all ? "Đã dọn gọn taskbar" : "Đã dọn gọn. Riêng thời tiết, widget thì Windows không cho app ngoài tắt");
                break;
            case "bluetooth": Open("ms-settings:bluetooth"); break;
            case "flipBluetooth": Flip(Radios.FlipBluetooth(), "ms-settings:bluetooth"); break;
            case "flipAirplane": Flip(Radios.FlipAirplane(), "ms-settings:network-airplanemode"); break;
            case "banners": if (!engine.Settings.HideBanners) _ = Task.Run(Banners.Restore); break;
            case "sampleBuds": engine.Show(new("headphones", "#2F6FDB", "AirPods Pro", "Trái 92%, phải 95%", Do: () => Open("ms-settings:bluetooth")), true); break;
            case "youtube": if (System.Text.RegularExpressions.Regex.IsMatch(S("id"), @"^[\w-]{11}$")) Open("https://www.youtube.com/watch?v=" + S("id")); break;
            case "credit": Open("https://www.threads.com/@phamtrieuhai_"); break;
            case "openData": Open(App.DataFolder); break;
            case "allowNotifications": toasts.Ask(); Open("ms-settings:privacy-notifications"); break;
            case "copy": if (N() < clips.Count) CopyBack(clips[N()]); break;
            case "deleteClip": if (N() < clips.Count) clips.RemoveAt(N()); break;
            case "clearClips": clips.Clear(); break;
        }
    }

    // ---------------------------------------------------------------- sound

    MMDevice? heardOn; DateTime heardSince;
    /// <summary>How loud the computer is right now, 0 to 1. Below 0 when it cannot be told.</summary>
    public double Peak()
    {
        try
        {
            if (heardOn == null || DateTime.UtcNow - heardSince > TimeSpan.FromSeconds(4)) { heardOn?.Dispose(); heardOn = null; heardSince = DateTime.UtcNow; heardOn = Out(); } // another speaker may have taken over
            return heardOn.AudioMeterInformation.MasterPeakValue;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or InvalidOperationException or UnauthorizedAccessException) { heardOn = null; return -1; }
    }

    MMDevice Out() => devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

    void Sessions(Action<string, AudioSessionControl> each)
    {
        using var d = Out();
        var all = d.AudioSessionManager.Sessions;
        for (var i = 0; i < all.Count; i++)
        {
            using var s = all[i];
            if (s.IsSystemSoundsSession || s.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired) continue;
            try
            {
                using var p = Process.GetProcessById((int)s.GetProcessID);
                each(p.ProcessName, s);
            }
            catch (ArgumentException) { /* it closed meanwhile */ }
        }
    }

    object[] Volumes()
    {
        var found = new Dictionary<string, double>();
        Sessions((name, s) =>
        {
            found[name] = Math.Max(found.GetValueOrDefault(name), s.SimpleAudioVolume.Volume * 100.0);
            if (!apps.ContainsKey(name)) apps[name] = Who((int)s.GetProcessID, name);
        });
        return [.. found.OrderBy(f => apps[f.Key].Name).Select(f => new { id = f.Key, name = apps[f.Key].Name, icon = apps[f.Key].Icon, volume = Math.Round(f.Value) })];
    }

    static (string, string) Who(int id, string name)
    {
        if (name.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase)) return ("Nhạc trong app", "");
        try
        {
            using var p = Process.GetProcessById(id);
            var file = p.MainModule!.FileName;
            var said = FileVersionInfo.GetVersionInfo(file).FileDescription?.Trim();
            using var icon = global::System.Drawing.Icon.ExtractAssociatedIcon(file);
            using var bits = icon!.ToBitmap(); using var to = new MemoryStream();
            bits.Save(to, global::System.Drawing.Imaging.ImageFormat.Png);
            return (string.IsNullOrEmpty(said) ? name : said, "data:image/png;base64," + Convert.ToBase64String(to.ToArray()));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or IOException or NullReferenceException or ExternalException) { return (name, ""); }
    }

    void SetVolume(string id, float v)
    {
        if (id.Length == 0) { using var d = Out(); d.AudioEndpointVolume.MasterVolumeLevelScalar = v; if (v > 0) d.AudioEndpointVolume.Mute = false; return; }
        Sessions((name, s) => { if (name == id) s.SimpleAudioVolume.Volume = v; });
    }

    object[] Outputs()
    {
        using var now = Out(); var on = now.ID;
        return [.. devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).Select(d => { using (d) { var full = d.FriendlyName; var sub = d.DeviceFriendlyName; return new { id = d.ID, name = full.Replace($" ({sub})", ""), sub, on = d.ID == on }; } })];
    }

    bool FlipMic() => Try(() =>
    {
        using var d = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
        return !(d.AudioEndpointVolume.Mute = !d.AudioEndpointVolume.Mute);
    }, true);

    // ---------------------------------------------------------------- screen brightness (laptops)

    void ReadBrightness()
    {
        try { foreach (var o in new global::System.Management.ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness").Get()) brightness = Convert.ToInt32(o["CurrentBrightness"]); }
        catch (Exception e) when (e is global::System.Management.ManagementException or COMException or UnauthorizedAccessException) { /* a desktop screen: no slider */ }
    }

    bool setting;
    async void SetBrightness()
    {
        if (setting) return; // the last value wins
        setting = true;
        try
        {
            for (var done = -1; done != brightness;)
            {
                done = brightness; var v = (byte)done;
                await Task.Run(() =>
                {
                    try { foreach (global::System.Management.ManagementObject o in new global::System.Management.ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods").Get()) o.InvokeMethod("WmiSetBrightness", [1u, v]); }
                    catch (Exception e) when (e is global::System.Management.ManagementException or COMException) { }
                });
            }
        }
        finally { setting = false; }
    }

    // ---------------------------------------------------------------- clipboard

    /// <summary>What was copied last, in short, and whether there is anything to paste. Kept, so that pasting never has to open the clipboard: the program that pastes needs it just then.</summary>
    string copied = ""; bool holds;
    (string What, DateTime At) told;
    [DllImport("user32")] static extern nint GetClipboardOwner();
    [DllImport("user32")] static extern int GetWindowThreadProcessId(nint h, out int id);

    /// <summary>Was the picture that was just copied a screenshot? The key says so, or the program it comes from.</summary>
    bool IsShot()
    {
        if (DateTime.UtcNow - deeds.Shot < TimeSpan.FromSeconds(3)) return true;
        try
        {
            GetWindowThreadProcessId(GetClipboardOwner(), out var id); if (id == 0) return false;
            using var p = Process.GetProcessById(id);
            return new[] { "snip", "screenclip", "sharex", "lightshot", "greenshot", "flameshot", "screenshot" }.Any(x => p.ProcessName.Contains(x, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    /// <param name="silent">Only to know what is there already.</param>
    async void Copied(int tries, bool silent = false)
    {
        if (copyingBack) { copyingBack = false; return; }
        var s = engine.Settings;
        void Say(Notice n)
        {
            var twice = told.What == n.Title + n.Text && DateTime.UtcNow - told.At < TimeSpan.FromMilliseconds(700); // many programs fill the clipboard in several goes
            told = (n.Title + n.Text, DateTime.UtcNow);
            if (!silent && !twice && s.NoticeCopy) Now(n);
        }
        try
        {
            var d = Clipboard.GetDataObject();
            (copied, holds) = ("", d != null && d.GetFormats(false).Length > 0);
            // Password managers mark what they copy; that is left alone.
            if (d == null || d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || d.GetData("CanIncludeInClipboardHistory") is MemoryStream x && x.ReadByte() == 0) return;
            if (d.GetDataPresent(DataFormats.FileDrop) && d.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
            {
                var cut = d.GetData("Preferred DropEffect") is MemoryStream how && (how.ReadByte() & 2) != 0;
                copied = files.Length == 1 ? Path.GetFileName(files[0].TrimEnd('\\')) : files.Length + " mục";
                Say(new("file", "#33474F", cut ? "Đã cắt" : "Đã chép tệp", copied));
            }
            else if (d.GetDataPresent(DataFormats.UnicodeText) && Clipboard.GetText() is { Length: > 0 } text && text.Trim().Length > 0)
            {
                copied = text.Trim(); if (copied.Length > 120) copied = copied[..120];
                if (s.Clipboard && !silent && text.Length <= 20000) { clips.RemoveAll(c => c.Picture == null && c.Text == text); Keep(new(text, "", null)); }
                Say(new("clipboard", "#33474F", "Đã chép", copied));
            }
            else if (Clipboard.ContainsImage())
            {
                copied = "Ảnh"; var shot = IsShot();
                var image = Clipboard.GetImage() as BitmapSource;
                if (image == null) { if (shot) Say(new("camera", "#2A7AB8", "Đã chụp màn hình", "Ảnh đã được chép, dán được ngay")); return; }
                // Screenshots often come with an empty alpha channel: taken at its word, the whole picture would be invisible.
                image = new FormatConvertedBitmap(image, global::System.Windows.Media.PixelFormats.Bgr32, null, 0);
                image.Freeze(); var size = $"{image.PixelWidth} × {image.PixelHeight}"; copied = "Ảnh " + size;
                var small = await Task.Run(() => Small(image));
                if (s.Clipboard && !silent) Keep(new(size, small, image));
                if (!shot) Say(new("clipboard", "#33474F", "Đã chép ảnh", size) { Picture = small });
                else if (engine.Isle?.Title != "Đã chụp màn hình") Say(new("camera", "#2A7AB8", "Đã chụp màn hình", "Ảnh đã được chép, dán được ngay") { Picture = small });
            }
        }
        catch (Exception e) when (e is COMException or OutOfMemoryException or NotSupportedException or ArgumentException or IOException) { if (tries > 0) { await Task.Delay(120); Copied(tries - 1, silent); } } // another app holds it open
    }

    void Keep(Clip c) { clips.Insert(0, c); if (clips.Count > 12) clips.RemoveAt(12); }

    static string Small(BitmapSource image)
    {
        var k = Math.Min(1, 220.0 / Math.Max(1, image.PixelWidth));
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(new TransformedBitmap(image, new global::System.Windows.Media.ScaleTransform(k, k))));
        using var m = new MemoryStream(); e.Save(m);
        return "data:image/png;base64," + Convert.ToBase64String(m.ToArray());
    }

    void CopyBack(Clip c)
    {
        copyingBack = true;
        try { if (c.Picture != null) Clipboard.SetImage(c.Picture); else Clipboard.SetText(c.Text); } catch (COMException) { copyingBack = false; }
    }

    // ---------------------------------------------------------------- files: screenshots and downloads

    [DllImport("shell32")] static extern int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);
    static string Folder(string id) { if (SHGetKnownFolderPath(new Guid(id), 0x8000, 0, out var p) != 0) return ""; var s = Marshal.PtrToStringUni(p)!; Marshal.FreeCoTaskMem(p); return s; }

    void WatchFiles()
    {
        static bool Part(string? f) => Path.GetExtension(f)?.ToLowerInvariant() is ".crdownload" or ".part" or ".tmp" or ".partial" or ".opdownload" or ".download";
        Watch(Folder("374DE290-123F-4565-9164-39C4925E467B"), w =>
        {
            w.Renamed += (_, e) => { if (Part(e.OldName) && !Part(e.Name)) ui.BeginInvoke(() => { if (engine.Settings.Downloads) engine.Show(new("download", "#2C8F5B", "Tải xong", Path.GetFileName(e.FullPath), Do: () => Open(Path.GetDirectoryName(e.FullPath)!))); }); };
        });
        Watch(Folder("b7bede81-df94-4682-a7d8-57a52620b86f"), w =>
        {
            w.Created += async (_, e) =>
            {
                if (Path.GetExtension(e.FullPath).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg")) return;
                await Task.Delay(400); // it is still being written
                _ = ui.BeginInvoke(() => { if (engine.Settings.NoticeCopy) Now(new("camera", "#2A7AB8", "Đã chụp màn hình", "Bấm để mở ảnh", Do: () => Open(e.FullPath)) { Picture = e.FullPath }); });
            };
        });
    }

    void Watch(string folder, Action<FileSystemWatcher> wire)
    {
        if (!Directory.Exists(folder)) return;
        var w = new FileSystemWatcher(folder); wire(w); w.EnableRaisingEvents = true; watchers.Add(w);
    }

    // ---------------------------------------------------------------- power, load, who listens

    [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [StructLayout(LayoutKind.Sequential)] struct Memory { public uint Size, Load; public ulong a, b, c, d, e, f, g; }
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Memory m);

    double cpu; long idle0, all0; int hot, full;
    DateTime toldHot, toldFull, calendarRead;
    bool? plugged; int toldLow = 101;
    HashSet<string>? listening;
    List<Meeting> meetings = []; string calendar = "";
    readonly HashSet<string> toldMeetings = [];

    static int Ram() { var m = new Memory { Size = (uint)Marshal.SizeOf<Memory>() }; return GlobalMemoryStatusEx(ref m) ? (int)m.Load : 0; }
    static int Battery() { var p = global::System.Windows.Forms.SystemInformation.PowerStatus; return p.BatteryChargeStatus.HasFlag(global::System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) || p.BatteryLifePercent > 1 ? -1 : (int)Math.Round(p.BatteryLifePercent * 100); }

    async void Look()
    {
        deeds.Follow();
        var n = DateTime.Now;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var all = kernel + user; if (all > all0 && all0 > 0) cpu = 100.0 * (1 - (double)(idle - idle0) / (all - all0));
            (idle0, all0) = (idle, all);
        }
        hot = cpu > 92 ? hot + 1 : 0; full = Ram() > 93 ? full + 1 : 0;
        if (hot >= 8 && n - toldHot > TimeSpan.FromMinutes(30)) { toldHot = n; Tell(new("alarm", "#B36A1C", $"CPU đang chạy {cpu:0}%", "Bấm để mở Task Manager", Do: () => Open("taskmgr.exe"))); }
        if (full >= 8 && n - toldFull > TimeSpan.FromMinutes(30)) { toldFull = n; Tell(new("alarm", "#B36A1C", $"RAM đầy {Ram()}%", "Bấm để mở Task Manager", Do: () => Open("taskmgr.exe"))); }

        if (Battery() is >= 0 and var left)
        {
            var on = global::System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == global::System.Windows.Forms.PowerLineStatus.Online;
            if (plugged is { } was && was != on) Tell(new("battery", on ? "#2C8F5B" : "#33474F", on ? "Đang sạc" : "Đã rút sạc", $"Pin {left}%"));
            plugged = on;
            if (on) toldLow = 101;
            else if (left <= 20 && toldLow > 20 || left <= 10 && toldLow > 10) { toldLow = left; Tell(new("battery", "#B3402F", $"Pin yếu: {left}%", "Cắm sạc đi bạn")); }
        }

        var now = await Task.Run(Listening);
        if (listening != null) foreach (var who in now.Except(listening)) Tell(new(who.EndsWith("camera") ? "check" : "mic", "#2C8F5B", who, "Ctrl + Alt + M để tắt / bật mic"));
        listening = now;
        Meetings(n);
    }

    /// <summary>Apps using the microphone or the camera right now, as Windows itself notes them.</summary>
    static HashSet<string> Listening()
    {
        var found = new HashSet<string>();
        foreach (var (kind, word) in new[] { ("microphone", "mic"), ("webcam", "camera") })
        {
            using var root = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{kind}\NonPackaged");
            foreach (var name in root?.GetSubKeyNames() ?? [])
            {
                using var k = root!.OpenSubKey(name);
                if (k?.GetValue("LastUsedTimeStop") is long and 0 && k.GetValue("LastUsedTimeStart") is long and > 0)
                    found.Add(Path.GetFileNameWithoutExtension(name.Split('#')[^1]) + " đang dùng " + word);
            }
        }
        return found;
    }

    async void Meetings(DateTime n)
    {
        var url = engine.Settings.CalendarUrl;
        if (url != calendar) { calendar = url; calendarRead = default; meetings = []; }
        if (url.StartsWith("https://") && n - calendarRead > TimeSpan.FromMinutes(5))
        {
            calendarRead = n;
            try { var ics = await http.GetStringAsync(url); meetings = await Task.Run(() => CalendarFeed.Between(ics, n.AddMinutes(-1), n.AddHours(2))); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException or ArgumentException or FormatException or UriFormatException or global::System.Runtime.Serialization.SerializationException) { }
        }
        foreach (var m in meetings.Where(m => m.Start > n && m.Start - n < TimeSpan.FromMinutes(5) && toldMeetings.Add(m.Title + m.Start)).ToList())
            engine.Show(new("calendar", "#2A7AB8", "Họp lúc " + m.Start.ToString("HH:mm"), m.Title, m.Link.Length > 0 ? "Vào họp" : "", () => Open(m.Link)), true);
    }

    // ---------------------------------------------------------------- starting with Windows

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static bool StartsWithWindows
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("nhot") != null; }
        set { using var k = Registry.CurrentUser.CreateSubKey(RunKey); if (value) k.SetValue("nhot", $"\"{Environment.ProcessPath}\""); else k.DeleteValue("nhot", false); }
    }
}

/// <summary>Makes another device the one sound comes out of, as the Sound settings do.</summary>
static class Speaker
{
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class Client;
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void a(); void b(); void c(); void d(); void e(); void f(); void g(); void h(); void i(); void j();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
    public static void Use(string id) { var c = (IPolicyConfig)new Client(); for (var role = 0; role < 3; role++) c.SetDefaultEndpoint(id, role); }
}
