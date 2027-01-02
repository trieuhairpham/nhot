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
        Title = "nhot"; WindowStyle = WindowStyle.None; Background = plain = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x22)); Content = view;
        ResizeMode = small ? ResizeMode.NoResize : ResizeMode.CanMinimize;
        ShowInTaskbar = !small; Topmost = small;
        (Width, Height) = small ? (324, 300) : (1120, 740);
        if (!small) { MinWidth = 420; MinHeight = 480; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            SizeChanged += (_, _) => Zoom(Math.Round(Math.Clamp(Math.Min(ActualWidth / 1760, ActualHeight / 960), 1, 2) / 0.05) * 0.05); }
        view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x20, 0x20, 0x22);
        SourceInitialized += (_, _) => { Win32.Round(Handle); if (small) Win32.ToolWindow(Handle, false); else { Win32.CanMaximize(Handle); HwndSource.FromHwnd(Handle)!.AddHook((nint h, int m, nint w, nint l, ref bool done) => { if (m == 0x232) Keep(); if (m == 0x112 && (w & 0xFFF0) == 0xF030) { done = true; Whole(); return 0; } /* a double click on the top */ return Win32.Least(h, m, l, MinWidth, MinHeight, ref done); }); } Frost(); };
        Closing += (_, e) => { if (Application.Current != null && !Application.Current.Dispatcher.HasShutdownStarted) { e.Cancel = true; if (small) Hide(); else Away(Home?.Invoke()); } };
        IsVisibleChanged += (_, _) => { if (!IsVisible) { hiddenAt = DateTime.UtcNow; if (small) { held = aside = false; if (!sinking) flight?.Drop(); } } };
        if (small) DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible) Place(); }); // Windows resizes it when it crosses to a monitor with another scale
        if (small) Deactivated += (_, _) => { if (!Demo.On && Workshop.Ui == null) Leave(); }; // while it is being worked on it stays
    }

    void Frost()
    {
        if (!Win32.Transparent || !Win32.Blur(Handle, 0x66141211)) return; // it stays dark, as before
        glass = true; Background = Brushes.Transparent; view.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        HwndSource.FromHwnd(Handle)!.CompositionTarget!.BackgroundColor = Colors.Transparent;
    }

    /// <summary>How large the page is drawn: larger in a large window, smaller where the panel would not fit.</summary>
    double zoom = 1;
    void Zoom(double z) { if (Math.Abs(z - zoom) < 0.005) return; zoom = z; view.ZoomFactor = z; }

    /// <summary>The first time it takes its size from the monitor. Later it keeps what it was given.</summary>
    void Suit(Win32.Rect at)
    {
        if (suited) return;
        suited = true; var (m, k) = Win32.ScreenAt(at); double w = m.Width / k, h = m.Height / k;
        var (mine, tall) = engine.Settings is { AppWidth: > 0, AppHeight: > 0 } had ? (had.AppWidth, had.AppHeight) : (Math.Clamp(w * 0.58, 1120, 1760), Math.Clamp((h - 48) * 0.72, 740, 1160));
        Width = Math.Max(MinWidth, Math.Min(mine, w - 40)); Height = Math.Max(MinHeight, Math.Min(tall, h - 90));
    }
    bool suited;
    Win32.Rect? before;
    /// <summary>Over all of the monitor but the taskbar, or back to where it was. Windows would only do this for a window with a frame.
    /// It swells on a spring: a picture of it does, while the page takes its new size out of sight.</summary>
    public async void Whole()
    {
        if (flight is { Busy: true } || closing || !IsVisible || WindowState != WindowState.Normal) return;
        if (!Flies || !(heard || Demo.On)) { Whole(before == null); return; }
        closing = true; if (!Demo.On) last = null;
        try { await Task.WhenAny(Photograph(), Task.Delay(250)); } finally { closing = false; }
        if (!IsVisible || WindowState != WindowState.Normal || !Win32.GetWindowRect(Handle, out var from)) return;
        var to = before ?? Win32.WorkOf(Handle); before = before == null ? from : null;
        var (m, k) = (Win32.MonitorOf(Handle), Win32.Scale(Handle)); bool big = before != null, there = false;
        void Put(int x, int y) => Win32.SetWindowPos(Handle, 0, x, y, to.Width, to.Height, Win32.NoActivate | Win32.NoZOrder);
        Shape().Fly(from, to, k, new(big ? 110 : 140, big ? 0.6 : 0.68, plain) { Before = last, Logo = last == null, Bounce = m, RoundFrom = big ? 8 : 0, RoundTo = big ? 0 : 8, Wait = heard ? 0.5 : 0, Fade = 0.12 }, () =>
        {
            there = true; Win32.Round(Handle, !big); Put(to.Left, to.Top); Put(to.Left, to.Top); // twice: the first may bring it to a monitor with another scale
            Activate(); view.Focus(); Send("""{"t":"enter"}""");
        });
        await Task.Delay(30); // the shape covers it by now
        if (there) return;
        Win32.Still(Handle); Put(-30000, -30000); if (!Demo.On) last = null;
        await Task.Delay(90); if (there) return; // the page lays itself out
        await Photograph(); if (!there && last is { } now) flight?.Becomes(now);
    }
    void Whole(bool yes)
    {
        if (yes == (before != null) || WindowState != WindowState.Normal || !Win32.GetWindowRect(Handle, out var now)) return;
        var to = before ?? Win32.WorkOf(Handle); before = yes ? now : null;
        Win32.Round(Handle, before == null); Win32.SetWindowPos(Handle, 0, to.Left, to.Top, to.Width, to.Height, Win32.NoActivate | Win32.NoZOrder);
    }
    public void Resize(string edge) { if (before == null && flight is not { Busy: true } && WindowState == WindowState.Normal) Win32.StartResize(Handle, edge, MinWidth, MinHeight, Keep); }
    /// <summary>It was moved or resized by hand: the size is for the next start too.</summary>
    void Keep()
    {
        if (before is { } was && flight is not { Busy: true } && Win32.GetWindowRect(Handle, out var now) && Win32.GetCursorPos(out var at) && (now.Left, now.Top) != (Win32.WorkOf(Handle).Left, Win32.WorkOf(Handle).Top))
        {
            // It filled the screen and was dragged away: it is as large as before again, under the mouse.
            before = null; Win32.Round(Handle);
            Win32.SetWindowPos(Handle, 0, at.X - (int)((at.X - now.Left) * (double)was.Width / now.Width), now.Top, was.Width, was.Height, Win32.NoActivate | Win32.NoZOrder); return;
        }
        if (before != null || WindowState != WindowState.Normal || Math.Abs(Width - engine.Settings.AppWidth) + Math.Abs(Height - engine.Settings.AppHeight) < 1) return;
        engine.Do("set", new { k = "appWidth", v = Width }); engine.Do("set", new { k = "appHeight", v = Height });
    }

    /// <summary>Where the window sinks back to: the bar.</summary>
    public Func<Win32.Rect?>? Home;
    /// <summary>The colours of the song, for while there is no picture of the page.</summary>
    public Func<Brush>? Tint;
    Flight Shape() { if (flight is { Old: true } f) { f.Close(); flight = null; } return flight ??= new(); }
    Flight? flight; internal BitmapSource? last;
    bool Flies => SystemParameters.ClientAreaAnimation;

    /// <summary>Part of this window, in the page's own measure, as a place on the screen.</summary>
    public Win32.Rect? On(JsonElement m)
    {
        if (!IsVisible || !m.TryGetProperty("r", out var r) || r.ValueKind != JsonValueKind.Array || r.GetArrayLength() != 4 || !Win32.GetWindowRect(Handle, out var me)) return null;
        var k = Win32.Scale(Handle) * zoom; int N(int i) => (int)(r[i].GetDouble() * k);
        return new() { Left = me.Left + N(0), Top = me.Top + N(1), Right = me.Left + N(0) + N(2), Bottom = me.Top + N(1) + N(3) };
    }

    /// <summary>The card as it stands there, for the large window to grow out of. Null when it is the panel that is open.</summary>
    public async Task<(Win32.Rect, BitmapSource)?> Lift()
    {
        if (!IsVisible || !Flies || edge || coming || held || aside || flight is { Busy: true }) return null;
        last = null; await Task.WhenAny(Photograph(), Task.Delay(180));
        return last is { } p && IsVisible && Win32.GetWindowRect(Handle, out var me) ? (me, p) : null;
    }

    /// <summary>Grows out of the button that was pressed, or out of the whole card, to the middle of that monitor.</summary>
    public void Open(string place, Win32.Rect? button, BitmapSource? before = null)
    {
        if (flight is { Busy: true }) return;
        if (IsVisible || button is not { } from || !Flies) { Open(place); return; }
        Suit(from); var (m, k) = Win32.ScreenAt(from);
        var w = (int)Math.Min(Width * k, m.Width - 40 * k); var h = (int)Math.Min(Height * k, m.Height - 90 * k);
        var x = (m.Left + m.Right - w) / 2; var y = m.Top + (int)((m.Height - 48 * k - h) / 2);
        var to = new Win32.Rect { Left = x, Top = y, Right = x + w, Bottom = y + h };
        // The page gets ready out of sight while the shape grows.
        WindowStartupLocation = WindowStartupLocation.Manual; WindowState = WindowState.Normal; Win32.Still(Handle);
        ShowActivated = false; Win32.SetWindowPos(Handle, 0, -30000, -30000, w, h, Win32.NoActivate | Win32.NoZOrder); Show(); ShowActivated = true;
        Win32.SetWindowPos(Handle, 0, -30000, -30000, w, h, Win32.NoActivate | Win32.NoZOrder); Begin();
        if (place.Length > 0) Post(new { t = "show", view = place });
        Shape().Fly(from, to, k, new(185, 1, Tint?.Invoke() ?? plain) { Picture = last, Before = before, Logo = before == null, Seen = p => Math.Clamp((p - 0.12) / 0.4, 0, 1), RoundFrom = before != null ? 10 : Math.Min(from.Width, from.Height) / k / 2, Wait = heard ? 0.5 : 2, Fade = 0.14 }, () =>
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
        if (home is not { } to || !Flies || WindowState == WindowState.Minimized || !Win32.GetWindowRect(Handle, out var from)) { Hide(); Whole(false); return; }
        closing = true;
        try { await Task.WhenAny(Photograph(), Task.Delay(300)); } finally { closing = false; }
        if (!IsVisible) return;
        var k = Win32.ScreenAt(from).Scale;
        if (Art?.Invoke() == null)
        {
            // Nothing plays: it becomes the round button.
            Shape().Fly(from, Button(to, k), k, new(225, 1, plain) { Picture = last, Logo = true, RoundTo = 20, Fade = 0.1, Seen = p => Math.Clamp((0.85 - p) / 0.3, 0, 1) }, () => { });
            Hide(); Whole(false); return;
        }
        // It gets dark as it sinks, and the last of it goes down behind the taskbar.
        Shape().Fly(from, to, k, new(225, 1, Tint?.Invoke() ?? plain) { Picture = last, RoundTo = Math.Min(to.Width, to.Height) / k / 2, Floor = to.Top, Fade = 0.06,
            Seen = p => Math.Clamp((0.94 - p) / 0.3, 0, 1), Solid = p => Math.Clamp((1.05 - p) / 0.4, 0, 1) }, () => { });
        Hide(); Whole(false);
    }
    bool closing;
    /// <summary>The round button, which stands at the right end of the place for the bar.</summary>
    static Win32.Rect Button(Win32.Rect on, double k) { var side = (int)Math.Min(40 * k, on.Height); return new() { Left = on.Right - side, Right = on.Right, Top = on.Bottom - side, Bottom = on.Bottom }; }

    /// <summary>What the window looks like. In front of all others it is simply taken off the screen; out of sight the browser has to draw it.</summary>
    async Task Photograph()
    {
        if (view.CoreWebView2 is not { } core) return;
        try
        {
            if (Win32.GetForegroundWindow() == Handle && Win32.GetWindowRect(Handle, out var me) && me.Left > -20000 && await Task.Run(() => Win32.Grab(me)) is { } seen) { last = seen; return; }
            var said = await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", """{"format":"png","optimizeForSpeed":true}""");
            last = await Task.Run(() => // not where the shapes are drawn: that would stutter
            {
                using var d = JsonDocument.Parse(said); using var png = new MemoryStream(d.RootElement.GetProperty("data").GetBytesFromBase64());
                var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = png; b.EndInit(); b.Freeze(); return b;
            });
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or NotSupportedException or FileFormatException or JsonException or KeyNotFoundException or ArgumentException) { }
    }

    public void Open(string place)
    {
        if (!IsVisible && Home?.Invoke() is { } near) Suit(near);
        Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate(); Begin();
        if (place.Length > 0) Post(new { t = "show", view = place });
    }

    /// <summary>Opens over the bar, or over the tray when there is no bar to point at.</summary>
    public void Toggle(Win32.Rect? over, string tool)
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
        var (m, k) = Win32.ScreenAt(anchor); var high = (anchor.Top - m.Top) / k - 16;
        // On a low screen all of the panel is drawn smaller, down to what can still be read. On a large one it grows.
        Zoom(edge && high < 800 ? Math.Max(0.82, high / 800) : Math.Clamp(Math.Min(high / 1040, (m.Width / k - 16) / 650), 1, 1.25)); wide = (m.Width / k - 16) / zoom;
        if ((heard || Demo.On) && Flies) { Grow(tool); return; }
        rise = SystemParameters.ClientAreaAnimation ? 26 : 0; speed = 0;
        Place(); Show(); Place(); Activate(); // there before it is seen: it may have been on the other monitor last
        if (rise > 0) { frame = default; CompositionTarget.Rendering -= Rise; CompositionTarget.Rendering += Rise; } Win32.SetForegroundWindow(Handle); view.Focus();
        Begin();
        Post(new { t = "show", tool, wide });
    }

    public void Fit(int width, int height, string looks = "")
    {
        if (width < 200 || height < 40) return;
        (Width, Height) = (width * zoom, height * zoom);
        if (key != null) { sizes[key] = height; if (coming) Launch(); }
        if (held) Turn(looks); else if (!aside) Place();
    }

    // ---- The card and the panel: a shape comes up first, the window takes its place, and what is in it appears one after the other.

    /// <summary>How tall each of them was last.</summary>
    readonly Dictionary<string, int> sizes = [];
    /// <summary>The room there is from side to side, in the page's own measure.</summary>
    double wide;
    string? key; bool coming, held, aside;
    /// <summary>The cover, as the bar shows it.</summary>
    public Func<Brush?>? Art;

    async void Grow(string tool)
    {
        key = tool == "" ? "card" : tool; coming = true;
        (Width, Height) = ((tool == "" ? 392 : 324) * zoom, sizes.GetValueOrDefault(key, 176) * zoom);
        Post(new { t = "show", tool, wide, grow = true });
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
        // Nothing plays: the search box comes out of the round button itself.
        var art = Art?.Invoke(); button = card && art == null;
        if (button) from = Button(anchor, k);
        Shape().Fly(from, to, k, button ? new(200, 0.84, plain) { Wait = 0.4, RoundFrom = 20, RoundTo = 22, Solid = p => Math.Clamp(p / 0.12, 0, 1) } : card
            ? new(210, 0.72, Tint?.Invoke() ?? plain) { Art = art, Floor = anchor.Top, Wait = 0.4, Solid = p => Math.Clamp(p / 0.2, 0, 1) }
            : new(380, 1, plain) { Wait = 0.4, Solid = p => Math.Clamp(p / 0.7, 0, 1) }, () =>
        {
            Win32.Still(Handle); // Windows would fade it in once more
            Place(); Show(); Place(); Activate(); Win32.SetForegroundWindow(Handle); view.Focus();
            Send("""{"t":"enter"}""");
        });
    }

    /// <summary>The page is about to look different. Its picture is laid over it, so that nobody sees the change itself.</summary>
    internal async Task<bool> Hold()
    {
        if (mode != "pop" || !IsVisible || !Flies || coming || flight is { Busy: true }) return false;
        if (!Demo.On) last = null; await Task.WhenAny(Photograph(), Task.Delay(200));
        if (last == null || !IsVisible || flight is { Busy: true } || !Win32.GetWindowRect(Handle, out var me)) return false;
        var (m, k) = Win32.ScreenAt(anchor);
        var area = new Win32.Rect { Left = Math.Max(m.Left, me.Right - (int)(980 * k * zoom)), Top = m.Top, Right = Math.Min(m.Right, me.Right + (int)(330 * k)), Bottom = anchor.Top };
        Shape().Cover(me, area.Around(me), k, new(1, 1, plain) { Picture = last, Stretched = false, Seen = _ => 1 });
        key = null; held = true; await Task.Delay(25);
        return true;
    }

    /// <summary>What each page and each set of columns looked like last, to have something to show at once.</summary>
    readonly Dictionary<string, BitmapSource> shots = [];

    /// <summary>From the size it had to the one it gets now. What is new fades in while the shape is on its way, not after it.</summary>
    async void Turn(string looks)
    {
        held = false;
        if (flight is not { Busy: true } f) { Place(); return; }
        var (to, _) = Spot(); aside = true;
        // Out of sight meanwhile, but not hidden: that would take the keyboard from it.
        Win32.SetWindowPos(Handle, 0, -30000, -30000, to.Width, to.Height, Win32.NoActivate | Win32.NoZOrder);
        var wider = turn == "col"; var there = false;
        f.Go(to, new(wider ? 150 : 220, wider ? 0.88 : 0.95, plain) { Picture = last, Stretched = false, Wait = 0.4, Seen = p => wider ? 1 : Math.Clamp(1 - p / 0.6, 0, 1) }, () =>
        {
            there = true; aside = false; if (!IsVisible) return;
            Place(); Place(); Send("""{"t":"enter"}""");
        });
        if (shots.GetValueOrDefault(looks) is { } old && Math.Abs((double)old.PixelWidth / old.PixelHeight - (double)to.Width / to.Height) < 0.01) f.Becomes(old);
        await Task.Delay(40); // the page lays itself out
        if (there || !aside) return;
        if (!Demo.On) last = null;
        await Photograph();
        if (last is not { } now) return;
        shots[looks] = now; if (!there && aside) f.Becomes(now);
    }
    internal string turn = "";

    /// <summary>Goes out in an eighth of a second.</summary>
    public void Leave()
    {
        if (!IsVisible || leaving) return;
        if (!Flies || aside || held) { Hide(); return; }
        if (key == "card" && flight is not { Busy: true }) { Back(); return; }
        leaving = true; var since = System.Diagnostics.Stopwatch.StartNew(); hiddenAt = DateTime.UtcNow;
        void Step(object? _, EventArgs e)
        {
            var left = 1 - since.Elapsed.TotalSeconds / 0.12;
            if (left > 0 && IsVisible) { Win32.See(Handle, left); return; }
            CompositionTarget.Rendering -= Step; if (IsVisible) Hide(); Win32.See(Handle, 1); leaving = false;
        }
        CompositionTarget.Rendering += Step;
    }
    bool leaving, button, sinking;
    /// <summary>Hidden, while its shape is still on its way out.</summary>
    void Sink() { sinking = true; Hide(); sinking = false; }

    /// <summary>The search box goes back into the round button it came out of. The card gets flat and goes down behind the taskbar, into the bar.</summary>
    async void Back()
    {
        leaving = true; hiddenAt = DateTime.UtcNow; last = null;
        try { await Task.WhenAny(Photograph(), Task.Delay(90)); } finally { leaving = false; }
        if (!IsVisible) return;
        if (!Win32.GetWindowRect(Handle, out var me)) { Hide(); return; }
        var k = Win32.ScreenAt(anchor).Scale; hiddenAt = DateTime.UtcNow;
        if (!button)
        {
            int w = (int)(me.Width * 0.72), h = (int)(me.Height * 0.2), mid = (me.Left + me.Right) / 2, low = me.Bottom + (int)(40 * k);
            Shape().Fly(me, new() { Left = mid - w / 2, Right = mid - w / 2 + w, Top = low - h, Bottom = low }, k, new(1, 1, Tint?.Invoke() ?? plain) { Picture = last, Lasts = 0.28, Floor = anchor.Top, Fade = 0.03,
                RoundFrom = 10, RoundTo = 14, Seen = p => Math.Clamp(1.15 - p, 0, 1), Solid = p => Math.Clamp((1 - p) / 0.45, 0, 1) }, () => { });
            Sink(); return;
        }
        Shape().Fly(me, Button(anchor, k), k, new(420, 1, plain) { Picture = last, RoundFrom = 22, RoundTo = 20, Fade = 0.06, Seen = p => Math.Clamp(1 - p / 0.4, 0, 1), Solid = p => Math.Clamp((1.05 - p) / 0.25, 0, 1) }, () => { });
        Sink();
    }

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
        var h = edge ? room : Math.Min((int)(Height * k), room); // the panel takes the whole height, whatever it holds
        var w = Math.Min((int)(Width * k), m.Width - (int)(16 * k));
        var x = Math.Clamp((anchor.Left + anchor.Right - w) / 2, m.Left + 8, Math.Max(m.Left + 8, m.Right - w - (edge ? 0 : 12)));
        var y = anchor.Top - h - (int)(8 * k) + (int)Math.Round(rise * k);
        return (new() { Left = x, Top = y, Right = x + w, Bottom = y + h }, k);
    }

    void Place()
    {
        if (warming || aside) return;
        var (at, _) = Spot();
        Win32.SetWindowPos(Handle, Win32.Topmost, at.Left, at.Top, at.Width, at.Height, Win32.NoActivate);
    }

    /// <summary>It is the panel, flush with the side of the screen.</summary>
    bool edge;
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
            if (MessageBox.Show("nhot cần WebView2 của Microsoft để chạy, máy này chưa có. Mở trang tải về?", "nhot", MessageBoxButton.YesNo) == MessageBoxResult.Yes) Machine.Open("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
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
