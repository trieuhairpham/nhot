using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Nhot.Core;

namespace Nhot;

public partial class App : Application
{
    public static readonly string DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nhot");
    public static readonly string Version = typeof(App).Assembly.GetName().Version!.ToString(3);
    static readonly string Repo = typeof(App).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false).Cast<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "Repo")?.Value ?? "";
    Updates updates = null!; Release? newer; System.Version? told;
    Mutex? only;
    EventWaitHandle? wake;
    Engine engine = null!;
    Bar bar = null!;
    WebWindow app = null!, pop = null!;
    Machine machine = null!;
    Tray tray = null!;
    HttpClient http = null!;
    Task<CoreWebView2Environment>? browser;

    Task<CoreWebView2Environment> Browser() => browser ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(DataFolder, "WebView2"),
        new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required --disable-background-timer-throttling --disable-backgrounding-occluded-windows --disable-renderer-backgrounding"));

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        only = new(true, @"Local\Nhot.Only", out var first);
        wake = new(false, EventResetMode.AutoReset, @"Local\Nhot.Wake");
        if (!first) { wake.Set(); Shutdown(); return; } // it runs already: that one shows its panel
        Win32.SetCurrentProcessExplicitAppUserModelID("Nhot.App");
        var former = Path.Combine(Path.GetDirectoryName(DataFolder)!, "Nhots"); // its name until 1.1
        try { if (!Directory.Exists(DataFolder) && Directory.Exists(former)) Directory.Move(former, DataFolder); } catch (IOException) { /* still in use: starts afresh */ }
        // Until 0.4 the folder had a capital. To Windows it is the same one: only how it is written changes.
        try { if (Directory.GetDirectories(Path.GetDirectoryName(DataFolder)!, "nhot") is [var old] && Path.GetFileName(old) != "nhot") Directory.Move(old, DataFolder); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { /* works as it is */ }
        Directory.CreateDirectory(DataFolder);
        DispatcherUnhandledException += (_, x) => { Log(x.Exception); x.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, x) => Log(x.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, x) => Log(x.Exception);

        http = new() { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("nhot/" + Version);
        var demo = Environment.GetEnvironmentVariable("NHOT_DEMO") is { Length: > 0 };
        IPlayer player = demo ? new Silent() : Page.Player(Browser);
        engine = new(new Library(DataFolder), player, new InnerTube(http), http) { ColorsOf = ColorsOf, Suggested = demo ? null : () => Feed.Read(Browser, Log) };
        if (player is Decks p) { p.Report += engine.Status; Stage.Changed += () => p.Watch(Stage.Place != null); } else if (player is Silent s) s.Report += engine.Status;

        updates = new(Github(), Repo, new(Version));
        machine = new(engine, http);
        app = new("app", engine, Browser, Answer);
        pop = new("pop", engine, Browser, Answer);
        bar = new(engine, http);
        bar.OpenCard += () => pop.Toggle(bar.Anchor, "");
        bar.OpenPanel += () => pop.Toggle(bar.Anchor, "menu");
        tray = new(() => pop.Toggle(null, "menu"), () => WebWindow.Possible, () => Current.Shutdown());
        Stage.On(app);
        _ = Glass.Try(Log);
        app.Home = () => bar.Anchor; app.Tint = pop.Tint = () => bar.Tint; app.Art = pop.Art = () => bar.Art;
        bar.Themed += tray.Dress;
        engine.Shell += Shell;
        engine.Changed += () => { bar.Draw(); tray.Text(engine.Track is { } t ? t.Title + "\n" + t.Artist : "nhot"); };
        bar.Show();
        bar.Loudness = machine.Peak;
        machine.Start(bar.Handle);
        Workshop.Watch(Dispatcher);

        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        var n = 0;
        clock.Tick += (_, _) => { if (++n % 4 == 0) engine.Tick(); engine.Flush(); };
        clock.Start();
        ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => Dispatcher.BeginInvoke(() => pop.Toggle(null, "menu")), null, -1, false);
        engine.Flush(true);
        if (demo) Demo.Run(engine, bar, pop, app);
        else
        {
            // Once all is quiet: loads the small window out of sight, so that its first opening is as quick as the next.
            var soon = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            soon.Tick += (_, _) => { soon.Stop(); if (WebWindow.Possible) pop.Warm(); };
            soon.Start();
            if (updates.Possible)
            {
                var look = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
                look.Tick += (_, _) => { look.Interval = TimeSpan.FromHours(8); CheckForUpdate(false); };
                look.Start();
            }
        }
    }

    protected override void OnExit(ExitEventArgs e) { engine?.Close(); machine?.Stop(); tray?.Dispose(); base.OnExit(e); }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e) { engine.Close(); base.OnSessionEnding(e); }

    static void Log(object? x)
    {
        try { var f = Path.Combine(DataFolder, "log.txt"); if (new FileInfo(f) is { Exists: true, Length: > 500_000 }) File.Delete(f); File.AppendAllText(f, $"{DateTime.Now:s} {x}\n\n"); } catch (IOException) { }
    }

    /// <summary>What the UI asks of the computer.</summary>
    Task<object>? Answer(string a) => a == "system" ? machine.Describe() : null;

    /// <summary>The card itself becomes the large window. From the panel, the window grows out of the button.</summary>
    async void Larger(string view, Win32.Rect? button)
    {
        if (app.IsVisible) { pop.Leave(); app.Open(view); return; }
        if (await pop.Lift() is var (at, picture)) { app.Open(view, at, picture); pop.Hide(); }
        else { pop.Leave(); app.Open(view, button); }
    }

    void Shell(string a, JsonElement m)
    {
        string S(string k) => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        int N(string k = "v") => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : 0;
        switch (a)
        {
            case "openApp": case "settings": Larger(a == "settings" ? "settings" : S("view"), pop.On(m) ?? bar.Anchor); break;
            case "closeApp": app.Away(bar.Anchor); break;
            case "minimize": app.WindowState = WindowState.Minimized; break;
            case "maximize": app.Whole(); break;
            case "resize": app.Resize(S("edge")); break;
            case "hide": pop.Leave(); break;
            case "stage": Stage.Set(N("w") > 0 ? new() { Left = N("x"), Top = N("y"), Right = N("x") + N("w"), Bottom = N("y") + N("h") } : null); break;
            case "popSize": pop.Fit(N("w"), N(), S("s")); break;
            case "login": SignIn(); break;
            case "sample": engine.Show(new("message", "#8A4FB0", "Minh", "Tối nay đi cà phê không?", Message: true) { App = "Zalo" }, true); break;
            case "update": if (newer != null) InstallUpdate(); else CheckForUpdate(true); break;
            case "quit": Current.Shutdown(); break;
            default: machine.Do(a, m); break;
        }
    }

    static HttpClient Github() { var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("nhot/" + Version); return h; }

    async void CheckForUpdate(bool asked)
    {
        if (machine.Update == "busy") return;
        if (!updates.Possible) { if (asked) engine.Toast("Bản này chưa có nơi để tải bản mới"); return; }
        machine.Update = "busy";
        try
        {
            newer = await updates.Check();
            machine.Update = newer == null ? "none" : "found";
            if (newer == null) { if (asked) engine.Toast("Bạn đang dùng bản mới nhất"); }
            else if (asked || told != newer.Version) { told = newer.Version; engine.Show(new("download", "#2A7AB8", "Có bản mới", "nhot " + Release.Name(newer.Version), "Cài", InstallUpdate) { App = "nhot" }, asked); }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException) { machine.Update = "failed"; if (asked) engine.Toast("Chưa kiểm tra được, xem lại mạng nhé"); }
    }

    /// <summary>The installer closes nhot, puts the new files in place and opens it again.</summary>
    async void InstallUpdate()
    {
        if (newer is not { } r || machine.Update == "busy") return;
        machine.Update = "busy"; engine.Toast("Đang tải bản " + Release.Name(r.Version));
        try
        {
            var file = await updates.Fetch(r, Path.Combine(Path.GetTempPath(), "nhot-update"));
            engine.Close();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, "/S /UPDATE") { UseShellExecute = false });
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Log(e); machine.Update = "found"; engine.Toast("Không tải được bản mới, thử lại sau nhé"); }
    }

    Window? signing;

    /// <summary>Google's sign-in page in a window of its own. It shares the players' browser profile; nhot itself never sees the password.</summary>
    async void SignIn()
    {
        if (signing != null) { signing.Activate(); return; }
        pop.Hide();
        var view = new Microsoft.Web.WebView2.Wpf.WebView2();
        var before = engine.SignedIn == true; bool? now = null;
        var w = signing = new Window { Title = "Đăng nhập YouTube", Width = 480, Height = 700, MinWidth = 400, MinHeight = 480, Content = view, WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowInTaskbar = true };
        view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x20, 0x20, 0x22); w.SourceInitialized += (_, _) => Win32.Dark(new System.Windows.Interop.WindowInteropHelper(w).Handle);
        w.Closed += (_, _) => { signing = null; view.Dispose(); if (now is { } yes) engine.Account(yes); };
        w.Show(); w.Activate();
        try
        {
            await view.EnsureCoreWebView2Async(await Browser());
            var core = view.CoreWebView2;
            core.IsMuted = true;
            core.NavigationCompleted += async (_, _) =>
            {
                if (signing != w || !core.Source.StartsWith("https://www.youtube.com/")) return;
                var said = await core.ExecuteScriptAsync("window.ytcfg && ytcfg.get ? !!ytcfg.get('LOGGED_IN') : null");
                if (said is "true" or "false") now = said == "true";
                // Just signed in: done. Whoever was signed in already came to change something, and closes it when ready.
                if (now == true && !before && signing == w) { w.Close(); engine.Show(new("check", "#2C8F5B", "Đã đăng nhập", "Nhạc trong nhot dùng tài khoản của bạn") { App = "nhot" }, true); }
            };
            core.Navigate(before ? "https://www.youtube.com/" : "https://accounts.google.com/ServiceLogin?service=youtube&continue=" + Uri.EscapeDataString("https://www.youtube.com/signin?action_handle_signin=true&app=desktop&next=" + Uri.EscapeDataString("https://www.youtube.com/")));
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException) { Log(e); if (signing == w) w.Close(); }
    }

    async Task<(string, string)> ColorsOf(string url)
    {
        var image = await Covers.Load(http, url);
        if (image == null) throw new IOException("no cover");
        var small = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(32.0 / image.PixelWidth, 32.0 / image.PixelHeight)), PixelFormats.Bgra32, null, 0);
        var px = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(px, small.PixelWidth * 4, 0);
        return CoverColors.From(px);
    }
}

static class Covers
{
    static readonly Dictionary<string, BitmapSource?> kept = [];

    /// <summary>A cover from the web, a data: address or a file. Null when there is none to be had.</summary>
    public static async Task<BitmapSource?> Load(HttpClient http, string url)
    {
        if (url.Length == 0) return null;
        if (kept.TryGetValue(url, out var have)) return have;
        BitmapSource? image = null;
        try
        {
            var bytes = url.StartsWith("data:") ? Convert.FromBase64String(url[(url.IndexOf(',') + 1)..])
                : url.StartsWith("https:") ? await http.GetByteArrayAsync(url) : await File.ReadAllBytesAsync(url);
            image = await Task.Run(() =>
            {
                var b = new BitmapImage();
                b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelHeight = 160; b.StreamSource = new MemoryStream(bytes); b.EndInit(); b.Freeze();
                return (BitmapSource)b;
            });
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or NotSupportedException or FormatException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException) { }
        if (kept.Count > 60) kept.Clear();
        if (image != null) kept[url] = image;
        return image;
    }
}
