using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Nhot.Core;

namespace Nhot;

/// <summary>A window filled by the web UI: the music app, or the small one over the taskbar. Nothing opens by itself.</summary>
sealed class WebWindow : Window
{
    readonly string mode;
    readonly Engine engine;
    readonly Func<Task<CoreWebView2Environment>> environment;
    readonly Func<string, Task<object>?> answer;
    readonly WebView2 view = new();
    /// <summary>What a shape on its way is filled with: the window itself may be clear.</summary>
    readonly Brush plain;
    /// <summary>The window is clear, and Windows blurs what is behind it.</summary>
    bool glass;
    bool started, heard, warming;
    DateTime hiddenAt;
    object? pending;
    Win32.Rect anchor;
    public nint Handle => new WindowInteropHelper(this).EnsureHandle();
    /// <summary>Is the browser that draws the UI on this computer? Windows 11 comes with it.</summary>
    public static bool Possible { get { try { return CoreWebView2Environment.GetAvailableBrowserVersionString().Length > 0; } catch (Exception) { return false; } } }

    public WebWindow(string mode, Engine engine, Func<Task<CoreWebView2Environment>> environment, Func<string, Task<object>?> answer)
    {
        (this.mode, this.engine, this.environment, this.answer) = (mode, engine, environment, answer);
        var small = mode == "pop";
        Title = "Nhot"; WindowStyle = WindowStyle.None; Background = plain = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x22)); Content = view;
        ResizeMode = small ? ResizeMode.NoResize : ResizeMode.CanMinimize;
        ShowInTaskbar = !small; Topmost = small;
        (Width, Height) = small ? (324, 300) : (1120, 740);
        if (!small) { MinWidth = 420; MinHeight = 480; WindowStartupLocation = WindowStartupLocation.CenterScreen; MaxHeight = SystemParameters.MaximizedPrimaryScreenHeight - 14; }
        view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x20, 0x20, 0x22);
        SourceInitialized += (_, _) => { Win32.Round(Handle); if (small) { Win32.ToolWindow(Handle, false); Frost(); } };
        Closing += (_, e) => { if (Application.Current != null && !Application.Current.Dispatcher.HasShutdownStarted) { e.Cancel = true; if (small) Hide(); else Away(Home?.Invoke()); } };
        IsVisibleChanged += (_, _) => { if (!IsVisible) { hiddenAt = DateTime.UtcNow; halo?.Hide(); if (small) { held = aside = false; flight?.Drop(); } } };
        if (small) DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible) Place(); }); // Windows resizes it when it crosses to a monitor with another scale
        if (small) Deactivated += (_, _) => { if (!Demo.On && Workshop.Ui == null) Leave(); }; // while it is being worked on it stays
    }

    void Frost()
    {
        if (!Win32.Transparent || !Win32.Blur(Handle, 0x66141211)) return; // it stays dark, as before
        glass = true; Background = Brushes.Transparent; view.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        HwndSource.FromHwnd(Handle)!.CompositionTarget!.BackgroundColor = Colors.Transparent;
    }

    /// <summary>Where the window sinks back to: the bar.</summary>
    public Func<Win32.Rect?>? Home;
    /// <summary>The colours of the song, for while there is no picture of the page.</summary>
    public Func<Brush>? Tint;
    Flight? flight; BitmapSource? last;
    bool Flies => SystemParameters.ClientAreaAnimation;

    /// <summary>Part of this window, in the page's own measure, as a place on the screen.</summary>
    public Win32.Rect? On(JsonElement m)
    {
        if (!IsVisible || !m.TryGetProperty("r", out var r) || r.ValueKind != JsonValueKind.Array || r.GetArrayLength() != 4 || !Win32.GetWindowRect(Handle, out var me)) return null;
        var k = Win32.Scale(Handle); int N(int i) => (int)(r[i].GetDouble() * k);
        return new() { Left = me.Left + N(0), Top = me.Top + N(1), Right = me.Left + N(0) + N(2), Bottom = me.Top + N(1) + N(3) };
    }

    /// <summary>Grows out of the button that was pressed to the middle of that monitor.</summary>
    public void Open(string place, Win32.Rect? button)
    {
        if (flight is { Busy: true }) return;
        if (IsVisible || button is not { } from || !Flies) { Open(place); return; }
        var (m, k) = Win32.ScreenAt(from);
        var w = (int)Math.Min(Width * k, m.Width - 40 * k); var h = (int)Math.Min(Height * k, m.Height - 90 * k);
        var x = (m.Left + m.Right - w) / 2; var y = m.Top + (int)((m.Height - 48 * k - h) / 2);
        var to = new Win32.Rect { Left = x, Top = y, Right = x + w, Bottom = y + h };
        // The page gets ready out of sight while the shape grows.
        WindowStartupLocation = WindowStartupLocation.Manual; WindowState = WindowState.Normal; Win32.Still(Handle);
        ShowActivated = false; Win32.SetWindowPos(Handle, 0, -30000, -30000, w, h, Win32.NoActivate | Win32.NoZOrder); Show(); ShowActivated = true;
        Win32.SetWindowPos(Handle, 0, -30000, -30000, w, h, Win32.NoActivate | Win32.NoZOrder); Begin();
        if (place.Length > 0) Post(new { t = "show", view = place });
        (flight ??= new()).Fly(from, to, k, new(330, 0.85, Tint?.Invoke() ?? plain) { Picture = last, Logo = true, RoundFrom = Math.Min(from.Width, from.Height) / k / 2, Wait = heard ? 0.5 : 2, Fade = 0.14 }, () =>
        {
            void Put() => Win32.SetWindowPos(Handle, 0, x, y, w, h, Win32.NoActivate | Win32.NoZOrder);
            Put(); Put(); // twice: the first may bring it to a monitor with another scale
            Activate(); Win32.SetForegroundWindow(Handle); view.Focus(); Send("""{"t":"enter"}""");
        });
    }

    /// <summary>Sinks back into the bar.</summary>
    public async void Away(Win32.Rect? home)
    {
        if (!IsVisible || flight is { Busy: true } || closing) return;
        if (home is not { } to || !Flies || WindowState == WindowState.Minimized || !Win32.GetWindowRect(Handle, out var from)) { Hide(); return; }
        closing = true;
        try { await Task.WhenAny(Photograph(), Task.Delay(300)); } finally { closing = false; }
        if (!IsVisible) return;
        var whole = WindowState == WindowState.Maximized;
        var k = Win32.ScreenAt(from).Scale;
        // It gets dark as it sinks, and the last of it goes down behind the taskbar.
        (flight ??= new()).Fly(from, to, k, new(200, 1, Tint?.Invoke() ?? plain) { Picture = last, RoundTo = Math.Min(to.Width, to.Height) / k / 2, Floor = to.Top, Fade = 0.06,
            Seen = p => Math.Clamp((0.94 - p) / 0.3, 0, 1), Solid = p => Math.Clamp((1.05 - p) / 0.4, 0, 1) }, () => { });
        Hide(); if (whole) WindowState = WindowState.Normal;
    }
    bool closing;

    async Task Photograph()
    {
        if (view.CoreWebView2 is not { } core) return;
        try
        {
            using var png = new MemoryStream(); await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, png); png.Position = 0;
            var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = png; b.EndInit(); b.Freeze(); last = b;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or NotSupportedException or FileFormatException) { }
    }

    public void Open(string place)
    {
        Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate(); Begin();
        if (place.Length > 0) Post(new { t = "show", view = place });
    }

    /// <summary>Opens over the bar, or over the tray when there is no bar to point at.</summary>
    public void Toggle(Win32.Rect? over, string tool, bool search = false)
    {
        // Pressing the icon again first takes the focus away, which hides the window: that press meant "close".
        if (IsVisible && !warming) { Leave(); return; }
        if (coming || flight is { Busy: true }) return;
        warming = false;
        if (DateTime.UtcNow - hiddenAt < TimeSpan.FromMilliseconds(250)) return;
        edge = tool != "";
        if (edge)
        {
            // The panel always stands in the right corner of the main monitor, whichever bar was pressed.
            var all = System.Windows.Forms.Screen.PrimaryScreen!.Bounds; var main = Win32.Taskbars().FirstOrDefault();
            var top = main != 0 && Win32.GetWindowRect(main, out var t) && t.Top > all.Top ? t.Top : all.Bottom;
            over = new() { Left = all.Right - 2, Right = all.Right, Top = Math.Min(top, all.Bottom - 2), Bottom = all.Bottom };
        }
        if (over == null)
        {
            var main = Win32.Taskbars().FirstOrDefault();
            if (main != 0 && Win32.GetWindowRect(main, out var t)) over = new() { Left = t.Right - 400, Right = t.Right - 12, Top = t.Top, Bottom = t.Bottom };
        }
        anchor = over ?? new() { Left = (int)SystemParameters.WorkArea.Right - 400, Right = (int)SystemParameters.WorkArea.Right, Top = (int)SystemParameters.WorkArea.Bottom, Bottom = (int)SystemParameters.PrimaryScreenHeight };
        pill = search; if (search) (Width, Height) = (392, 56);
        if ((heard || Demo.On) && Flies && !search) { Grow(tool); return; }
        rise = SystemParameters.ClientAreaAnimation ? 26 : 0; speed = 0;
        Place(); Show(); Place(); Activate(); // there before it is seen: it may have been on the other monitor last
        if (rise > 0) { frame = default; CompositionTarget.Rendering -= Rise; CompositionTarget.Rendering += Rise; } Win32.SetForegroundWindow(Handle); view.Focus();
        Begin();
        Post(new { t = "show", tool, search });
    }

    public void Fit(int width, int height, bool pill)
    {
        if (width < 200 || height < 40) return;
        this.pill = pill;
        (Width, Height) = (width, height);
        if (key != null) { sizes[key] = height; if (coming) Launch(); }
        if (held) Turn(); else if (!aside) Place();
    }

    // ---- The card and the panel: a shape comes up first, the window takes its place, and what is in it appears one after the other.

    /// <summary>How tall each of them was last.</summary>
    readonly Dictionary<string, int> sizes = [];
    string? key; bool coming, held, aside;
    /// <summary>The cover, as the bar shows it.</summary>
    public Func<Brush?>? Art;

    async void Grow(string tool)
    {
        key = tool == "" ? "card" : tool; coming = true;
        (Width, Height) = (tool == "" ? 392 : 324, sizes.GetValueOrDefault(key, 176));
        Post(new { t = "show", tool, grow = true });
        if (sizes.ContainsKey(key)) { Launch(); return; }
        await Task.Delay(500); // the page has not been measured yet: it says how tall it is
        if (coming) Launch();
    }

    void Launch()
    {
        coming = false;
        var (to, k) = Spot(); var card = key == "card";
        int w = (int)(to.Width * 0.55), h = (int)(to.Height * 0.55), mid = Math.Clamp((anchor.Left + anchor.Right) / 2, to.Left + w / 2, to.Right - w / 2), low = to.Bottom + (int)(to.Height * 0.3);
        var from = card ? new Win32.Rect { Left = mid - w / 2, Right = mid - w / 2 + w, Top = low - h, Bottom = low } : new() { Left = to.Left, Right = to.Right, Top = to.Top + (int)(14 * k), Bottom = to.Bottom + (int)(14 * k) };
        (flight ??= new()).Fly(from, to, k, card
            ? new(210, 0.76, Tint?.Invoke() ?? plain) { Art = Art?.Invoke(), Floor = anchor.Top, Wait = 0.4, Solid = p => Math.Clamp(p / 0.2, 0, 1) }
            : new(380, 1, plain) { Wait = 0.4, Solid = p => Math.Clamp(p / 0.7, 0, 1) }, () =>
        {
            Win32.Still(Handle); // Windows would fade it in once more
            Place(); Show(); Place(); Activate(); Win32.SetForegroundWindow(Handle); view.Focus();
            Send("""{"t":"enter"}""");
        });
    }

    /// <summary>The page is about to look different. Its picture is laid over it, so that nobody sees the change itself.</summary>
    async Task<bool> Hold()
    {
        if (mode != "pop" || !IsVisible || pill || !Flies || coming || flight is { Busy: true }) return false;
        last = null; await Task.WhenAny(Photograph(), Task.Delay(200));
        if (last == null || !IsVisible || flight is { Busy: true } || !Win32.GetWindowRect(Handle, out var me)) return false;
        var (m, k) = Win32.ScreenAt(anchor);
        var area = new Win32.Rect { Left = Math.Max(m.Left, me.Right - (int)(980 * k)), Top = m.Top, Right = Math.Min(m.Right, me.Right + (int)(330 * k)), Bottom = anchor.Top };
        (flight ??= new()).Cover(me, area.Around(me), k, new(1, 1, plain) { Picture = last, Stretched = false, Seen = _ => 1 });
        key = null; held = true; await Task.Delay(25);
        return true;
    }

    /// <summary>From the size it had to the one it gets now.</summary>
    void Turn()
    {
        held = false;
        if (flight is not { Busy: true } f) { Place(); return; }
        var (to, _) = Spot(); aside = true;
        // Out of sight meanwhile, but not hidden: that would take the keyboard from it.
        Win32.SetWindowPos(Handle, 0, -30000, -30000, to.Width, to.Height, Win32.NoActivate | Win32.NoZOrder);
        var wider = turn == "col";
        f.Go(to, new(wider ? 190 : 300, wider ? 0.9 : 1, plain) { Picture = last, Stretched = false, Wait = 0.4, Seen = p => wider ? 1 : Math.Clamp(1 - p / 0.45, 0, 1) }, () =>
        {
            aside = false; if (!IsVisible) return;
            Place(); Place(); Send("""{"t":"enter"}""");
        });
    }
    string turn = "";

    /// <summary>Goes out in an eighth of a second.</summary>
    public void Leave()
    {
        if (!IsVisible || leaving) return;
        if (!Flies || pill || aside || held) { Hide(); return; }
        leaving = true; var since = System.Diagnostics.Stopwatch.StartNew(); hiddenAt = DateTime.UtcNow;
        void Step(object? _, EventArgs e)
        {
            var left = 1 - since.Elapsed.TotalSeconds / 0.12;
            if (left > 0 && IsVisible) { Win32.See(Handle, left); return; }
            CompositionTarget.Rendering -= Step; if (IsVisible) Hide(); Win32.See(Handle, 1); leaving = false;
        }
        CompositionTarget.Rendering += Step;
    }
    bool leaving;

    /// <summary>Loads the page far off the screen and hides again.</summary>
    public void Warm()
    {
        if (started || IsVisible) return;
        warming = true; ShowActivated = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -30000;
        Show(); ShowActivated = true; Begin();
    }

    (Win32.Rect, double) Spot()
    {
        var (m, k) = Win32.ScreenAt(anchor); // not where this window is: it comes from wherever it was last
        var room = Math.Max((int)(56 * k), anchor.Top - m.Top - (int)(16 * k));
        var h = Math.Min((int)(Height * k), room); var w = (int)(Width * k);
        var x = Math.Clamp((anchor.Left + anchor.Right - w) / 2, m.Left + 8, Math.Max(m.Left + 8, m.Right - w - (edge ? 0 : 12)));
        var y = anchor.Top - h - (int)(8 * k) + (int)Math.Round(rise * k);
        return (new() { Left = x, Top = y, Right = x + w, Bottom = y + h }, k);
    }

    void Place()
    {
        if (warming || aside) return;
        var (at, k) = Spot(); var (x, y, w, h) = (at.Left, at.Top, at.Width, at.Height);
        Win32.SetWindowPos(Handle, Win32.Topmost, x, y, w, h, Win32.NoActivate);
        var cut = pill ? (w, h, Math.Min(h / 2, (int)(28 * k))) : default;
        if (cut != shape) { shape = cut; Win32.Frame(Handle, !pill); Win32.Cut(Handle, w, h, cut.Item3); }
        if (!pill || !IsVisible) { halo?.Hide(); return; }
        halo ??= new();
        halo.Under(Handle, x, y, w, h, cut.Item3 / k, k);
    }

    /// <summary>It is the panel, flush with the side of the screen.</summary>
    bool edge;
    bool pill; (int, int, int) shape; Halo? halo;
    double rise, speed; TimeSpan frame;
    /// <summary>The window comes up from the taskbar on a spring.</summary>
    void Rise(object? _, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if (at == frame) return;
        var dt = frame == default ? 1 / 60.0 : Math.Min(0.05, (at - frame).TotalSeconds); frame = at;
        for (; dt > 0; dt -= 0.004) { var h = Math.Min(dt, 0.004); speed += (-rise * 300 - speed * 2 * 0.9 * Math.Sqrt(300)) * h; rise += speed * h; }
        if (Math.Abs(rise) < 0.3 && Math.Abs(speed) < 4 || !IsVisible) { rise = 0; CompositionTarget.Rendering -= Rise; }
        if (IsVisible) Place();
    }

    object? shown;
    void Post(object o) { shown = o; if (heard) Send(JsonSerializer.Serialize(o, Engine.Json)); else pending = o; }
    void Send(string json) { if (heard) view.CoreWebView2?.PostWebMessageAsJson(json); }

    async void Begin()
    {
        if (started || Demo.On) return;
        started = true;
        try
        {
            await view.EnsureCoreWebView2Async(await environment());
        }
        catch (WebView2RuntimeNotFoundException)
        {
            started = false; Hide();
            if (MessageBox.Show("Nhot cần WebView2 của Microsoft để chạy, máy này chưa có. Mở trang tải về?", "Nhot", MessageBoxButton.YesNo) == MessageBoxResult.Yes) Machine.Open("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
            return;
        }
        var core = view.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = core.Settings.IsStatusBarEnabled = core.Settings.IsZoomControlEnabled = core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.AreDevToolsEnabled = Workshop.Ui != null;
        if (Workshop.Ui != null) core.Settings.AreBrowserAcceleratorKeysEnabled = true; // F12
        core.Settings.IsNonClientRegionSupportEnabled = true;
        core.SetVirtualHostNameToFolderMapping("nhot.ui", Workshop.Ui ?? Path.Combine(AppContext.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.DenyCors);
        core.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith("https://nhot.ui/")) e.Cancel = true; };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += async (_, e) =>
        {
            if (!e.Source.StartsWith("https://nhot.ui/")) return;
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var m = doc.RootElement.Clone();
            var a = m.GetProperty("a").GetString()!;
            if (a == "hello" && !heard) { heard = true; engine.Send += Send; }
            if (a == "painted") { flight?.Drawn(); return; }
            if (a == "hold") { turn = m.TryGetProperty("k", out var kind) ? kind.GetString()! : ""; var yes = await Hold(); Send(JsonSerializer.Serialize(new { t = "reply", n = m.GetProperty("n").GetInt32(), data = yes }, Engine.Json)); return; }
            var got = answer(a) is { } job ? await job : await engine.Handle(a, m);
            if (a == "hello" && warming) { await Task.Delay(600); if (warming) { warming = false; Hide(); hiddenAt = default; } }
            if (m.TryGetProperty("n", out var n)) Send(JsonSerializer.Serialize(new { t = "reply", n = n.GetInt32(), data = got }, Engine.Json));
            if (a == "hello" && pending != null) { Send(JsonSerializer.Serialize(pending, Engine.Json)); pending = null; }
        };
        Workshop.Changed += css => Dispatcher.BeginInvoke(async () =>
        {
            if (css) await core.ExecuteScriptAsync("document.querySelectorAll('link[rel=stylesheet]').forEach(l => l.href = l.href.split('?')[0] + '?' + Date.now())");
            else { pending = shown; core.Reload(); } // and back to the page that was open
        });
        core.Navigate("https://nhot.ui/index.html?mode=" + mode + (glass ? "&glass=1" : ""));
    }
}
