using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Nhot.Core;

namespace Nhot;

/// <summary>What sits on the taskbar: the song, and next to it a notice for the few seconds there is one.</summary>
sealed class Bar : Window
{
    static readonly FontFamily Face = new(new Uri("pack://application:,,,/Assets/"), "./#Inter, Segoe UI Variable Text, Segoe UI");
    const double Tall = 48, Song = 40, Gap = 14, Rim = 4;
    readonly Engine engine;
    readonly HttpClient http;
    readonly StackPanel row = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid song = new() { Height = Song, Cursor = Cursors.Hand };
    readonly Border past = new() { CornerRadius = new(Song / 2) }, back = new() { CornerRadius = new(Song / 2) };
    /// <summary>Everything of the long form; the disc is the short one.</summary>
    readonly Grid inner = new();
    /// <summary>Where the words begin: a little after the picture has faded out.</summary>
    const double TextAt = 71;
    readonly Rectangle cover = new() { Width = 64, HorizontalAlignment = HorizontalAlignment.Left };
    readonly FrameworkElement note = Glyph("music", 18, 2);
    /// <summary>Null when nothing plays: then only notices show on the taskbar.</summary>
    Track? Shown => engine.Resting ? null : engine.Track;
    readonly Mark mark = new() { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(8, 0, 0, 0) };
    readonly Grid shell = new();
    bool light = Logo.LightTaskbar;
    public event Action<bool>? Themed;
    readonly Ellipse disc = new() { Width = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(2, 0, 0, 0), RenderTransformOrigin = new(0.5, 0.5), RenderTransform = new RotateTransform() };
    readonly Line top = new(14.5, FontWeights.Bold) { Margin = new(TextAt, 2, 50, 0), VerticalAlignment = VerticalAlignment.Top };
    readonly Line under = new(12, FontWeights.Medium) { Margin = new(TextAt, 19, 50, 0), VerticalAlignment = VerticalAlignment.Top, Opacity = 0.66 };
    readonly Progress track = new() { Height = 12, Margin = new(TextAt, 0, 20, 0), VerticalAlignment = VerticalAlignment.Bottom };
    readonly Waves waves = new() { Width = 20, Height = 22, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, 20, 2) };
    readonly StackPanel bubbles = new() { Orientation = Orientation.Horizontal };
    readonly Border clock = new() { Visibility = Visibility.Collapsed, Height = 32, CornerRadius = new(16), Padding = new(12, 0, 12, 0), Margin = new(0, 0, 8, 0), Background = Deep };
    readonly TextBlock left = Words(13, FontWeights.SemiBold);
    readonly Grid isle = new() { Height = Tall, Visibility = Visibility.Collapsed };
    static readonly Brush Deep = Frozen(Color.FromArgb(0xF2, 0x26, 0x26, 0x28));
    Notice? shown;
    Lyrics? sample;
    /// <summary>0: the title over its singer. 1: nothing but the line being sung, in the middle.</summary>
    readonly Spring solo = new(0, 190, 0.85);
    readonly TranslateTransform sink = new();
    (double, bool, int, bool, bool) place;
    /// <summary>The pet next to the bar: hops with the music, sleeps without.</summary>
    readonly Image pet = new() { Height = 34, Width = 34, Margin = new(0, 0, 5, 0), Visibility = Visibility.Collapsed, RenderTransformOrigin = new(0.5, 1), VerticalAlignment = VerticalAlignment.Center };
    readonly ScaleTransform squash = new(1, 1); readonly TranslateTransform hop = new();
    readonly Falling falling = new() { IsHitTestVisible = false }; string petOf = ""; double beat;
    double? moved; double startShift, startX;
    string? dressed; DateTime said; double heard; bool ran;
    // What moves, and where it is going. Every frame brings it a little closer.
    readonly Spring wide = new(0, 170, 0.78), room = new(0, 190, 1), press = new(1, 520, 0.5);
    // A notice: the song makes room, a drop comes up, its icon springs out, and the drop stretches into a pill. It goes the other way round.
    readonly Spring drop = new(0, 420, 0.72), icon = new(0, 330, 0.62), reach = new(0, 180, 0.8);
    double since; Border? pill; FrameworkElement? badge, says; Grid? close; double span;
    readonly ScaleTransform give = new(1, 1);
    double pos, spin; TimeSpan frame; bool moving; string colors = "";
    double? pull; Point pressed; bool down, onLine;
    /// <summary>The time line and a little around it: pressing there goes to that place in the song.</summary>
    bool OnLine(Point p) => Shown != null && engine.Length > 0 && !engine.Ad && p.Y > Song - 14 && p.X > TextAt - 8 && p.X < song.ActualWidth - 12;
    void Pull(double x) { pull = Math.Clamp((x - TextAt) / Math.Max(1, song.ActualWidth - TextAt - 20), 0, 1) * engine.Length; Wake(); }
    public nint Handle => new WindowInteropHelper(this).EnsureHandle();
    public event Action? OpenCard, OpenPanel;

    public Bar(Engine engine, HttpClient http)
    {
        (this.engine, this.http) = (engine, http);
        Title = "nhot trên taskbar"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        ResizeMode = ResizeMode.NoResize; Width = 800; Height = Tall; FontFamily = Face; Foreground = Brushes.White; UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        cover.OpacityMask = Frozen(new LinearGradientBrush([new(Colors.White, 0.3), new(Color.FromArgb(0xB0, 255, 255, 255), 0.5), new(Color.FromArgb(0x40, 255, 255, 255), 0.74), new(Colors.Transparent, 0.96)], 0));
        note.HorizontalAlignment = HorizontalAlignment.Left; note.Margin = new(22, 0, 0, 0); note.Opacity = 0.6;
        foreach (UIElement e in new UIElement[] { cover, falling, note, top, under, track, waves }) inner.Children.Add(e);
        shell.Children.Add(past); shell.Children.Add(back);
        foreach (UIElement e in new UIElement[] { shell, inner, disc, mark }) song.Children.Add(e);
        // The rim of glass: light falls on it from above.
        song.Children.Add(new Border { CornerRadius = new(Song / 2), BorderThickness = new(1), IsHitTestVisible = false, BorderBrush = Frozen(new LinearGradientBrush(Color.FromArgb(0x50, 255, 255, 255), Color.FromArgb(0x1A, 255, 255, 255), 90)) });
        System.Windows.Automation.AutomationProperties.SetName(song, "nhot");
        top.RenderTransform = sink;
        pet.RenderTransform = new TransformGroup { Children = { squash, hop } }; RenderOptions.SetBitmapScalingMode(pet, BitmapScalingMode.HighQuality);
        pet.MouseLeftButtonUp += (_, _) => { beat = 0; poke = 1; Wake(); };
        song.Background = Brushes.Transparent;
        song.Width = 0; isle.Width = 0;
        song.RenderTransform = give; song.RenderTransformOrigin = new(0.5, 0.5);
        song.SizeChanged += (_, _) => song.Clip = new RectangleGeometry(new(0, 0, song.ActualWidth, Song), Song / 2, Song / 2);
        clock.Child = left;
        foreach (UIElement e in new UIElement[] { bubbles, clock, pet, song, isle }) row.Children.Add(e);
        row.Margin = new(Rim, 0, Rim, 0); // room for the round button to grow
        Content = row;
        song.MouseLeftButtonDown += (_, e) => { down = true; pressed = e.GetPosition(song); onLine = OnLine(pressed); if (onLine) Pull(pressed.X); else press.To = 0; Wake(); startX = PointToScreen(e.GetPosition(this)).X; startShift = engine.Settings.BarShift; song.CaptureMouse(); };
        song.MouseMove += (_, e) =>
        {
            var hot = onLine || !down && OnLine(e.GetPosition(song));
            if (track.Hot != hot) { track.Hot = hot; Wake(); }
            if (down && !onLine && engine.Settings.BarDrag)
            {
                var by = (PointToScreen(e.GetPosition(this)).X - startX) / Win32.Scale(Handle);
                if (moved == null && Math.Abs(by) < 6) return;
                moved = Math.Clamp(startShift + (engine.Settings.BarLeft ? by : -by), 0, 1600); Place(); return;
            }
            var x = e.GetPosition(song).X;
            if (!down || Shown == null || engine.Length <= 0 || pull == null && Math.Abs(x - pressed.X) < 6) return;
            Pull(x); track.Hot = true;
        };
        song.MouseLeave += (_, _) => { if (!down && track.Hot) { track.Hot = false; Wake(); } };
        song.MouseLeftButtonUp += (_, _) =>
        {
            if (!down) return;
            down = onLine = false; press.To = 1; track.Hot = false; Wake(); song.ReleaseMouseCapture();
            if (moved is { } shift) { engine.Do("set", new { k = "barShift", v = shift }); moved = null; }
            else if (pull is { } to) { pull = null; pos = to; engine.Do("seek", new { v = to }); } else if (Shown != null) OpenCard?.Invoke();
        };
        song.MouseWheel += (_, e) => { engine.Do("set", new { k = "barWidth", v = engine.Settings.BarWidth + Math.Sign(e.Delta) * 16 }); Aim(); };
        row.MouseRightButtonUp += (_, e) => { e.Handled = true; OpenPanel?.Invoke(); };
        clock.MouseLeftButtonUp += (_, _) => OpenPanel?.Invoke();
        SourceInitialized += (_, _) => Win32.ToolWindow(Handle, true);
        var place = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        place.Tick += (_, _) => { Place(); if (light != Logo.LightTaskbar) { light = !light; Draw(); Themed?.Invoke(light); } if (shown != null && isle.IsMouseOver) engine.Linger(); if (bubbles.IsMouseOver) engine.LingerHeld(); };
        place.Start();
        IsVisibleChanged += (_, _) => Wake();
        Loaded += (_, _) => { Draw(); Place(); };
    }

    /// <summary>Only for measuring: time, width, notice and position of every frame.</summary>
    public System.Text.StringBuilder? Trace;
    public void Sample(Lyrics l) { sample = l; Draw(); }

    public Win32.Rect? Anchor
    {
        get
        {
            if (!IsVisible) return null;
            var (a, b) = (song.PointToScreen(new(0, 0)), song.PointToScreen(new(song.ActualWidth, Song)));
            var bar = Taskbar();
            if (song.ActualWidth < Song) a.X = b.X - Song * Win32.Scale(Handle); // nothing plays: the place where the bar would come up
            return new() { Left = (int)a.X, Right = (int)b.X, Top = bar != 0 && Win32.GetWindowRect(bar, out var r) && r.Width > 600 ? r.Top : (int)a.Y, Bottom = (int)b.Y };
        }
    }

    nint Taskbar() { var all = Win32.Taskbars(); return all.Count == 0 ? 0 : all[Math.Clamp(engine.Settings.Monitor, 0, all.Count - 1)]; }

    void Place()
    {
        var bar = Taskbar();
        var s = engine.Settings;
        if (!s.BarOn) { if (Visibility == Visibility.Visible) Visibility = Visibility.Hidden; return; }
        var shift = moved ?? s.BarShift;
        Win32.Rect r;
        double k;
        int edge;
        if (bar != 0 && Win32.GetWindowRect(bar, out r) && (r.Width > 600 || r.Height > r.Width))
        {
            var m = Win32.MonitorOf(bar);
            var hidden = !Win32.IsWindowVisible(bar) || r.Width < r.Height || s.BarHide && r.Top >= m.Bottom - 6;
            if (hidden || Win32.Covered(m) && !Win32.InSight(bar, r)) { if (Visibility == Visibility.Visible) Visibility = Visibility.Hidden; return; }
            if (r.Bottom > m.Bottom) { var up = r.Bottom - m.Bottom; r.Top -= up; r.Bottom -= up; } // the taskbar hid itself, the bar stays
            k = Win32.Scale(bar);
            var tray = Win32.FindWindowEx(bar, 0, "TrayNotifyWnd", null);
            // The other monitors' taskbars only carry a clock there.
            edge = tray != 0 && Win32.GetWindowRect(tray, out var t) && t.Width > 0 && t.Left > r.Left ? t.Left : r.Right - (int)(150 * k);
        }
        else { var w = SystemParameters.PrimaryScreenWidth; k = Win32.Scale(Handle); r = new() { Right = (int)(w * k), Bottom = (int)(SystemParameters.PrimaryScreenHeight * k) }; r.Top = r.Bottom - (int)(Tall * k); edge = r.Right - (int)(230 * k); }
        if (Visibility != Visibility.Visible) Visibility = Visibility.Visible;
        row.HorizontalAlignment = s.BarLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        // Always as wide as it could ever need to be: a window that is resized while something moves in it flickers.
        var wide = (int)Math.Min(1260 * k, r.Width);
        var third = Math.Max(200, r.Width / k * 0.34); if (Math.Abs(third - most) > 1) { most = third; Aim(); }
        var x = s.BarLeft ? r.Left + (int)((12 - Rim + shift) * k) : edge - (int)((10 - Rim + shift) * k) - wide;
        x = Math.Max(Math.Min(x, r.Right - (int)(Across * k)), r.Left - wide + (int)(Across * k));
        var tall = (int)(Tall * k);
        // Told again and again: the taskbar comes to the front whenever it is clicked.
        Win32.SetWindowPos(Handle, Win32.Topmost, x, r.Top + (r.Height - tall) / 2, wide, tall, Win32.NoActivate);
    }

    /// <summary>Takes over the state of the engine.</summary>
    public async void Draw()
    {
        var t = Shown; var s = engine.Settings;
        Aim();
        if (place != (s.BarShift, s.BarLeft, s.Monitor, s.BarOn, s.BarHide)) { place = (s.BarShift, s.BarLeft, s.Monitor, s.BarOn, s.BarHide); Place(); }
        falling.Wear(engine.Season);
        var sits = s.Pet == "none" ? "" : s.Pet + (engine.On ? "" : "-z");
        if (petOf != sits)
        {
            petOf = sits; pet.Visibility = sits == "" ? Visibility.Collapsed : Visibility.Visible;
            if (sits != "") pet.Source = Picture(sits);
        }
        if (colors != engine.Colors.Item1 + engine.Colors.Item2 && (soft == null || t == null)) Paint(); // a cover paints once it is here
        DrawIsle(); DrawHeld(); Wake();
        clock.Visibility = engine.FocusOf > 0 ? Visibility.Visible : Visibility.Collapsed;
        var key = t == null ? "" : t.Cover + (engine.Settings.CoverColors ? "" : "-");
        mark.Visibility = t != null && disc.Fill == null ? Visibility.Visible : Visibility.Collapsed;
        if (key == dressed && !(missing && colors != painted)) return;
        dressed = key; painted = colors;
        var image = t == null ? null : await Covers.Load(http, t.Cover);
        if (dressed != key) return;
        missing = image == null && t?.Cover is { Length: > 0 };
        Ease(cover, OpacityProperty, 1, 420, null, 0);
        if (t != null) { soft = image != null && engine.Settings.CoverColors ? Soft(image) : null; Paint(); }
        cover.Fill = image == null ? null : Frozen(new ImageBrush(image) { Stretch = Stretch.UniformToFill });
        note.Visibility = image == null && t != null ? Visibility.Visible : Visibility.Collapsed;
        disc.Fill = image != null ? cover.Fill : null;
        mark.Visibility = image == null && t != null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The cover of what plays, made large and blurred.</summary>
    Brush? soft;
    static Brush Soft(BitmapSource image)
    {
        const int N = 64; // so small that stretching it blurs it once more
        var side = Math.Min(image.PixelWidth, image.PixelHeight);
        var middle = new CroppedBitmap(image, new((image.PixelWidth - side) / 2, (image.PixelHeight - side) / 2, side, side));
        var small = new FormatConvertedBitmap(new TransformedBitmap(middle, new ScaleTransform((double)N / side, (double)N / side)), PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight; var px = new byte[w * h * 4]; small.CopyPixels(px, w * 4, 0);
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, CoverColors.Soften(px, w, h), w * 4); b.Freeze();
        var brush = new ImageBrush(b) { Stretch = Stretch.UniformToFill }; RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality); return Frozen(brush);
    }

    /// <summary>The new song's background comes up over the old one's.</summary>
    void Paint()
    {
        colors = engine.Colors.Item1 + engine.Colors.Item2;
        var (a, b) = ((Color)ColorConverter.ConvertFromString(engine.Colors.Item1), (Color)ColorConverter.ConvertFromString(engine.Colors.Item2));
        past.Background = back.Background;
        back.Background = soft ?? Frozen(new LinearGradientBrush(Mix(a, 0.10), Mix(b, 0.10), 0));
        if (past.Background == null || !SystemParameters.ClientAreaAnimation) { back.OpacityMask = null; return; }
        // It sweeps in from the right with a soft edge.
        var (near, far) = (new GradientStop(Colors.Transparent, 1), new GradientStop(Colors.White, 1.26));
        back.OpacityMask = new LinearGradientBrush([near, far], 0);
        DoubleAnimation Sweep(double a, double b) => new(a, b, TimeSpan.FromSeconds(1.3)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        var last = Sweep(1.26, 0); var mask = back.OpacityMask; last.Completed += (_, _) => { if (back.OpacityMask == mask) back.OpacityMask = null; };
        near.BeginAnimation(GradientStop.OffsetProperty, Sweep(1, -0.26)); far.BeginAnimation(GradientStop.OffsetProperty, last);
    }

    /// <summary>The colours of the song that plays.</summary>
    bool missing; string painted = "";
    public Brush? Art => Shown != null ? cover.Fill : null;
    public Brush Tint => Shown != null && back.Background is { } b ? b : Frozen(Color.FromRgb(0x20, 0x20, 0x22));

    void Aim() { wide.To = Shown == null ? 0 : engine.Settings.BarDisc ? Song : Across; Wake(); }
    /// <summary>As wide as was chosen, but never more than a third of the taskbar.</summary>
    double Across => Math.Min(engine.Settings.BarWidth, most);
    double most = 1260;

    static Color Mix(Color c, double dark) => Color.FromRgb((byte)(c.R * (1 - dark)), (byte)(c.G * (1 - dark)), (byte)(c.B * (1 - dark)));

    /// <summary>Frames are only asked for while something moves: a still bar costs nothing.</summary>
    void Wake()
    {
        if (moving || !IsVisible) return;
        moving = true; frame = default;
        CompositionTarget.Rendering += Frame;
    }

    /// <summary>Once for every picture the screen shows.</summary>
    void Frame(object? _, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if (at == frame) return; // WPF sometimes asks twice for one picture
        var dt = frame == default ? 1 / 60.0 : Math.Min(0.1, (at - frame).TotalSeconds);
        frame = at;
        var on = Move(dt);
        Trace?.Append(FormattableString.Invariant($"{at.TotalMilliseconds:0.0},{wide.X:0.00},{room.X:0.00},{drop.X:0.00},{icon.X:0.00},{reach.X:0.00},{pos:0.000}\n"));
        if (!on || !IsVisible) { moving = false; CompositionTarget.Rendering -= Frame; }
    }

    /// <summary>One thing after the other, each setting off while the one before it still moves.</summary>
    bool Unfold(double dt, bool still)
    {
        if (pill == null) return false;
        since += dt; var waits = true;
        if (shown != null)
        {
            if (since > 0.07) drop.To = 1;
            if (since > 0.18) icon.To = 1;
            if (since > 0.28) { reach.To = 1; waits = false; }
        }
        else
        {
            reach.To = 0;
            if (reach.X < 0.16) { icon.To = 0; room.To = 0; }
            if (icon.To == 0 && icon.X < 0.1 && room.X < span * 0.5) { drop.To = 0; waits = false; }
        }
        if (still) { drop.To = icon.To = reach.To = shown != null ? 1 : 0; if (shown == null) room.To = 0; waits = false; }
        return drop.Step(dt, still) | icon.Step(dt, still) | reach.Step(dt, still) | waits;
    }

    /// <summary>Puts the notice where its springs say. It stands at the far end of the room made for it.</summary>
    void Lay()
    {
        if (pill == null) return;
        var all = span - Gap - 6; var w = Math.Max(38, 38 + (all - 38) * reach.X);
        pill.Width = w; Canvas.SetLeft(pill, engine.Settings.BarLeft ? Gap : room.X - 6 - w);
        Canvas.SetLeft(close!, (engine.Settings.BarLeft ? Gap : room.X - 6 - w) + w - 13);
        var d = Math.Max(0, drop.X); ((ScaleTransform)pill.RenderTransform).ScaleX = ((ScaleTransform)pill.RenderTransform).ScaleY = d; pill.Opacity = Math.Clamp(d * 1.6, 0, 1);
        var g = (TransformGroup)badge!.RenderTransform; var i = Math.Max(0, icon.X);
        ((ScaleTransform)g.Children[0]).ScaleX = ((ScaleTransform)g.Children[0]).ScaleY = i; ((RotateTransform)g.Children[1]).Angle = -40 * (1 - Math.Min(1, i));
        says!.Opacity = Math.Clamp((reach.X - 0.35) / 0.5, 0, 1);
    }

    /// <summary>Moves everything on by a moment. False once all of it stands still.</summary>
    bool Move(double dt)
    {
        var still = !SystemParameters.ClientAreaAnimation;
        var busy = wide.Step(dt, still) | Unfold(dt, still) | room.Step(dt, still) | press.Step(dt, still);
        // Pressed, it gets flat; a round button just gets smaller.
        var flat = Math.Clamp((wide.X - 60) / 110, 0, 1); give.ScaleX = 1 - (0.07 - 0.055 * flat) * (1 - press.X); give.ScaleY = 1 - 0.07 * (1 - press.X);
        if (Math.Abs(song.Width - wide.X) > 0.01) song.Width = Math.Max(0, wide.X);
        song.Opacity = Math.Clamp(wide.X / Song, 0, 1);
        var full = Math.Clamp((wide.X - 60) / 110, 0, 1);
        inner.Opacity = full; disc.Opacity = mark.Opacity = 1 - full;
        inner.Visibility = full > 0 ? Visibility.Visible : Visibility.Collapsed; disc.Visibility = full < 1 ? Visibility.Visible : Visibility.Collapsed;
        isle.Width = Math.Max(0, room.X); Lay();
        if (shown == null && drop.To == 0 && room.To == 0 && !drop.Busy && !room.Busy && isle.Children.Count > 0) { isle.Children.Clear(); isle.Visibility = Visibility.Collapsed; pill = null; }

        if (engine.FocusOf > 0) { var f = TimeSpan.FromSeconds(engine.FocusLeft); var w = $"{(int)f.TotalMinutes}:{f.Seconds:00}"; if (left.Text != w) left.Text = w; busy = true; }
        if (petOf != "")
        {
            beat += dt; poke = Math.Max(0, poke - dt * 1.6);
            var lively = Math.Max(engine.On ? 1 : 0, poke); calm += (lively - calm) * Math.Min(1, dt * 6);
            var h = Math.Abs(Math.Sin(beat * 5.4)); if (still) calm = 0;
            hop.Y = -4.5 * h * calm; squash.ScaleY = 1 - 0.09 * (1 - h) * calm; squash.ScaleX = 1 + 0.06 * (1 - h) * calm;
            busy |= calm > 0.01;
        }
        if (Shown is not { } t) return busy;
        var runs = engine.On && !engine.Loading && !engine.Ad;
        // The player says where it is now and then, never exactly on time. Small differences are caught up with unseen.
        if (runs) pos += dt * engine.Rate;
        if (!runs || !ran || heard != engine.At) (heard, said) = (engine.At, DateTime.UtcNow);
        ran = runs;
        var off = engine.At + (runs ? (DateTime.UtcNow - said).TotalSeconds * engine.Rate : 0) - pos;
        if (Math.Abs(off) > 1.2) pos += off; else pos += off * Math.Min(1, dt * 2);
        busy |= engine.On || pull != null || Math.Abs(off) > 0.02;

        spin = engine.On ? Math.Min(1, spin + dt * 2.5) : Math.Max(0, spin - dt * 2);
        busy |= spin > 0;
        if (full < 1) { var r = (RotateTransform)disc.RenderTransform; r.Angle = (r.Angle + 40 * spin * dt) % 360; }
        if (engine.On && (sampled += dt) > 0.03) { sampled = 0; loud = Loudness?.Invoke() ?? -1; }
        waves.Step(dt, spin, loud); if (falling.Step(dt * spin)) busy |= spin > 0;
        top.Opacity = 0.72 + 0.28 * spin; // a paused song steps back a little
        if (full <= 0) return busy;

        var at = pull ?? pos;
        busy |= track.Warm(dt);
        busy |= track.Step(engine.Length > 0 ? Math.Clamp(at / engine.Length, 0, 1) : 0, pull != null || still ? 1 : dt * 14);
        var sing = at + engine.Settings.LyricOffset;
        var line = pull == null && engine.Settings.BarLyrics && !engine.Ad ? Now(sing) : null;
        if (line is { Text.Length: > 0 }) { top.Say(line.Text, Sung(line, sing)); under.Say(t.Title + " · " + t.Artist); }
        else
        {
            top.Say(t.Title);
            if (pull is { } p) under.Say($"{Time(p)} / {Time(engine.Length)}", turn: false);
            else under.Say(engine.Ad ? "Quảng cáo YouTube" : engine.Loading && !engine.External ? "Đang mở bài" : engine.Mixing ? "Đang hòa bài" : t.Artist);
        }
        solo.To = line is { Text.Length: > 0 } && engine.On ? 1 : 0;
        busy |= solo.Step(dt, still);
        sink.Y = 7.5 * solo.X; under.Opacity = 0.66 * Math.Clamp(1 - solo.X * 1.6, 0, 1);
        return busy | top.Step(dt, still) | under.Step(dt, still);
    }

    /// <summary>How loud the sound is, asked about thirty times a second while a song plays.</summary>
    public Func<double>? Loudness;
    double loud = -1, sampled;
    double poke, calm;
    static BitmapImage? Picture(string name)
    {
        try { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new(System.IO.Path.Combine(AppContext.BaseDirectory, "ui", "pets", name + ".png")); b.EndInit(); b.Freeze(); return b; }
        catch (Exception e) when (e is System.IO.IOException or NotSupportedException) { return null; }
    }

    static string Time(double s) => $"{(int)s / 60}:{(int)s % 60:00}";

    LyricLine? Now(double t) => (sample ?? engine.Lyrics)?.Lines.LastOrDefault(l => l.Start <= t) is { } l && t < l.End + 4 ? l : null;

    static double Sung(LyricLine l, double t)
    {
        double n = 0;
        foreach (var w in l.Words)
        {
            if (t >= w.End) { n = w.At + w.Length; continue; }
            if (t > w.Start) n = w.At + w.Length * (t - w.Start) / Math.Max(0.01, w.End - w.Start);
            break;
        }
        return Math.Min(n, l.Text.Length);
    }

    // ---------------------------------------------------------------- notices

    Action<Notice>? level; (string, string) levelOf;
    void DrawIsle()
    {
        var n = engine.Isle;
        if (ReferenceEquals(n, shown)) return;
        var had = shown != null; var same = n is { Level: >= 0 } && shown is { Level: >= 0 } && level != null; shown = n;
        if (n is { Message: true } && !engine.Settings.NoticePicture) n = n with { Picture = "" };
        if (same && (n!.Title, n.Icon) == levelOf) { level!(n); return; } // the volume goes on changing: the bar glides along
        level = null;
        if (n == null) { since = 0; Wake(); return; } // it shrinks away; Move clears it
        isle.Children.Clear();
        var s = engine.Settings;
        var tint = (Color)ColorConverter.ConvertFromString(n.Color.Length > 0 ? n.Color : "#33474F");
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(9, 0, 16, 1) };
        var head = Words(12.5, FontWeights.Bold); head.TextTrimming = TextTrimming.CharacterEllipsis; head.MaxWidth = 220;
        head.Inlines.Add(n.Title);
        if (s.NoticeApp && n.App.Length > 0) head.Inlines.Add(new System.Windows.Documents.Run("  " + n.App) { FontWeight = FontWeights.Medium, FontSize = 11, Foreground = Frozen(Color.FromArgb(0x90, 255, 255, 255)) });
        words.Children.Add(head);
        var text = n.Message && !s.NoticeText ? "Có tin nhắn mới" : n.Text.ReplaceLineEndings(" ");
        if (n.Level >= 0)
        {
            var said = new System.Windows.Documents.Run("  " + n.Text) { FontWeight = FontWeights.SemiBold, Foreground = Frozen(Color.FromArgb(0xA8, 255, 255, 255)) }; head.Inlines.Add(said);
            const double long_ = 150;
            var fill = new Border { Height = 4, CornerRadius = new(2), Background = Frozen(tint), HorizontalAlignment = HorizontalAlignment.Left, Width = long_ * n.Level / 100 };
            words.Children.Add(new Grid { Width = long_, Height = 4, Margin = new(0, 5, 0, 1), HorizontalAlignment = HorizontalAlignment.Left, Children = { new Border { CornerRadius = new(2), Background = Frozen(Color.FromArgb(0x30, 255, 255, 255)) }, fill } });
            levelOf = (n.Title, n.Icon);
            level = x => { said.Text = "  " + x.Text; Ease(fill, WidthProperty, long_ * x.Level / 100, 160); };
        }
        else if (text.Length > 0) { var body = Words(11.5, FontWeights.Medium); body.Text = text; body.Opacity = 0.75; body.MaxWidth = 220; body.TextTrimming = TextTrimming.CharacterEllipsis; words.Children.Add(body); }
        var inside = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(4, 0, 0, 0), Height = 36 };
        badge = Badge(n, tint, 28); badge.RenderTransformOrigin = new(0.5, 0.5); badge.RenderTransform = new TransformGroup { Children = { new ScaleTransform(), new RotateTransform() } };
        var says = new StackPanel { Orientation = Orientation.Horizontal }; says.Children.Add(words); this.says = says;
        inside.Children.Add(badge); inside.Children.Add(says);
        if (n.Button.Length > 0)
        {
            var b = new Border { CornerRadius = new(13), Height = 26, Padding = new(11, 0, 11, 0), Margin = new(-4, 0, 6, 0), Background = Frozen(Color.FromArgb(0x33, 255, 255, 255)), Cursor = Cursors.Hand, Child = Words(11.5, FontWeights.SemiBold, n.Button) };
            b.MouseLeftButtonUp += (_, e) => { e.Handled = true; engine.Dismiss(); n.Do?.Invoke(); };
            says.Children.Add(b);
        }
        // In a canvas its words keep their width while the pill is still short; the pill cuts them off.
        var hold = new Canvas { HorizontalAlignment = HorizontalAlignment.Stretch }; hold.Children.Add(inside);
        var pill = new Border
        {
            Height = 38, Width = 38, RenderTransformOrigin = new(0.5, 0.5), RenderTransform = new ScaleTransform(), CornerRadius = new(19), BorderThickness = new(1), BorderBrush = Frozen(new LinearGradientBrush(Color.FromArgb(0x50, 255, 255, 255), Color.FromArgb(0x1A, 255, 255, 255), 90)), Child = hold, Cursor = Cursors.Hand,
            Background = Frozen(new LinearGradientBrush([new(Glass(Blend(tint, 0.42)), 0), new(Glass(Color.FromRgb(0x3A, 0x3A, 0x3E)), 0.6)], 0)),
        };
        pill.MouseLeftButtonUp += (_, _) => { engine.Dismiss(); if (n.Button.Length == 0 || n.Message) n.Do?.Invoke(); };
        hold.SizeChanged += (_, _) => hold.Clip = new RectangleGeometry(new(0, 0, hold.ActualWidth, 36), 18, 18);
        var close = new Grid { Width = 17, Height = 17, Cursor = Cursors.Hand, Opacity = 0 };
        close.Children.Add(new Ellipse { Fill = Frozen(Color.FromRgb(0x5A, 0x5A, 0x5E)) }); close.Children.Add(Glyph("x", 9, 3));
        close.MouseLeftButtonUp += (_, e) => { e.Handled = true; engine.Dismiss(); };
        var c = new Canvas { Height = Tall, Background = Brushes.Transparent };
        c.Children.Add(pill); c.Children.Add(close); isle.Children.Add(c); isle.Visibility = Visibility.Visible;
        Canvas.SetTop(pill, (Tall - 38) / 2); Canvas.SetTop(close, 1);
        // It is measured in its place: outside the window its words have another font, and another width.
        inside.Measure(new(double.PositiveInfinity, Tall));
        span = Math.Max(196, Math.Ceiling(inside.DesiredSize.Width) + 2) + Gap + 6;
        pill.MouseEnter += (_, _) => Ease(close, OpacityProperty, 1, 120); c.MouseLeave += (_, _) => Ease(close, OpacityProperty, 0, 160);
        (this.pill, this.close, room.To) = (pill, close, span);
        if (!had && reach.X < 0.05) { since = 0; drop.To = icon.To = reach.To = 0; } else { since = 1; Ease(words, OpacityProperty, 1, 220, null, 0); }
        Lay(); Wake();
    }

    /// <summary>The taskbar shows through a little.</summary>
    static Color Glass(Color c) => Color.FromArgb(0xC8, c.R, c.G, c.B);

    static Color Blend(Color c, double of) { var d = Color.FromRgb(0x1F, 0x21, 0x24); byte M(byte a, byte b) => (byte)(a * of + b * (1 - of)); return Color.FromRgb(M(c.R, d.R), M(c.G, d.G), M(c.B, d.B)); }

    FrameworkElement Badge(Notice n, Color tint, double size)
    {
        var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        Shape disc = new Ellipse { Fill = Frozen(tint) };
        g.Children.Add(disc);
        if (n.Message && n.Picture.Length == 0) { var w = Words(size * 0.46, FontWeights.Bold, n.Title.Length > 0 ? n.Title[..1].ToUpperInvariant() : "?"); w.HorizontalAlignment = HorizontalAlignment.Center; g.Children.Add(w); }
        else if (n.Picture.Length == 0) g.Children.Add(Glyph(n.Icon, size * 0.54, 2));
        else Fill();
        return g;
        async void Fill() { var i = await Covers.Load(http, n.Picture); if (i != null) disc.Fill = Frozen(new ImageBrush(i) { Stretch = Stretch.UniformToFill }); else g.Children.Add(Glyph(n.Icon, size * 0.54, 2)); }
    }

    void DrawHeld()
    {
        var now = string.Join("\n", engine.Held.Select(h => h.Title + h.Count));
        if ((string?)bubbles.Tag == now) return;
        bubbles.Tag = now; bubbles.Children.Clear();
        foreach (var h in engine.Held)
        {
            var g = new Grid { Width = 38, Height = 38, Margin = new(0, 0, 4, 0), Cursor = Cursors.Hand, ToolTip = h.Title + ": " + (engine.Settings.NoticeText ? h.Text : "tin nhắn mới") };
            g.Children.Add(Badge(h, (Color)ColorConverter.ConvertFromString(h.Color), 32));
            if (h.Count > 1) g.Children.Add(new Border { MinWidth = 16, Height = 16, CornerRadius = new(8), Padding = new(4, 0, 4, 0), Background = Frozen(Color.FromRgb(0xD9, 0x47, 0x2A)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = Words(10, FontWeights.Bold, h.Count.ToString()) });
            g.MouseLeftButtonUp += (_, _) => engine.Unhold(h);
            bubbles.Children.Add(g);
        }
    }

    // ---------------------------------------------------------------- little things

    static TextBlock Words(double size, FontWeight w, string s = "") => new() { Text = s, FontSize = size, FontWeight = w, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };

    static FrameworkElement Glyph(string name, double size, double stroke, Brush? ink = null) => new Viewbox
    {
        Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Child = new Path { Width = 24, Height = 24, Data = Geometry.Parse(Icons.All.GetValueOrDefault(name, Icons.All["message"])), Stroke = ink ?? Brushes.White, StrokeThickness = stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round },
    };

    static void Ease(UIElement e, DependencyProperty p, double to, int ms, Action? then = null, double? from = null)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? ms : 0)) { From = from, EasingFunction = new CubicEase() };
        if (then != null) a.Completed += (_, _) => then();
        e.BeginAnimation(p, a);
    }

    static SolidColorBrush Frozen(Color c) => Frozen(new SolidColorBrush(c));
    static T Frozen<T>(T b) where T : Freezable { b.Freeze(); return b; }

    /// <summary>Four bars. Drawn, not laid out: layout only knows whole pixels, and they would hop.</summary>
    /// <summary>Four bars that dance as high as the music is loud. Still, and short, when it is paused.</summary>
    sealed class Waves : FrameworkElement
    {
        const double High = 17, Low = 4;
        double n, level, top = 0.3, quiet; readonly double[] tall = [Low, Low, Low, Low];
        /// <param name="loud">0 to 1, or below 0 when nobody can tell.</param>
        public void Step(double dt, double to, double loud)
        {
            if (to == 0 && level == 0 && n > 0) return;
            n += dt; level = to;
            quiet = loud > 0.002 ? 0 : quiet + dt;
            double beat = 0.75;
            if (loud >= 0 && quiet < 3) // a song that is always soft should dance too: measured against its own loudest moment
            {
                top = Math.Max(Math.Max(0.06, loud), top - top * dt * 0.12);
                beat = Math.Pow(Math.Clamp(loud / top, 0, 1), 1.4);
            }
            for (var i = 0; i < 4; i++)
            {
                var own = 0.62 + 0.38 * Math.Sin(n * (7.3 + i * 2.1) + i * 1.9);
                var goal = Low + (High - Low) * beat * own * level;
                tall[i] += (goal - tall[i]) * Math.Min(1, dt * (goal > tall[i] ? 26 : 10)); // up at once, down slowly
            }
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext d) { for (var i = 0; i < 4; i++) d.DrawRoundedRectangle(Brushes.White, null, new(2 + i * 4.5, (22 - tall[i]) / 2, 2.7, tall[i]), 1.35, 1.35); }
    }

    /// <summary>Snow in December, blossoms around Tết. Falls only while music plays.</summary>
    sealed class Falling : FrameworkElement
    {
        static readonly Brush Snow = Frozen(Color.FromArgb(0xC8, 255, 255, 255)), Peach = Frozen(Color.FromArgb(0xD8, 0xFF, 0x9F, 0xB8)), Gold = Frozen(Color.FromArgb(0xD8, 0xFF, 0xD3, 0x4D));
        readonly double[] x = new double[14], y = new double[14]; string season = ""; double t;
        public Falling() { var r = new Random(7); for (var i = 0; i < x.Length; i++) (x[i], y[i]) = ((i + r.NextDouble()) / x.Length, r.NextDouble()); }
        public void Wear(string s) { if (s != season) { season = s; InvalidateVisual(); } }
        public bool Step(double dt)
        {
            if (season == "" || dt <= 0) return false;
            t += dt;
            for (var i = 0; i < y.Length; i++) { y[i] += dt * (0.16 + i % 4 * 0.05); if (y[i] > 1.1) y[i] = -0.1; }
            InvalidateVisual(); return true;
        }
        protected override void OnRender(DrawingContext d)
        {
            if (season == "") return;
            for (var i = 0; i < x.Length; i++)
            {
                var p = new Point(x[i] * ActualWidth + 5 * Math.Sin(t * 1.3 + i), y[i] * ActualHeight);
                if (season == "noel") { var r = 1.1 + i % 3 * 0.5; d.DrawEllipse(Snow, null, p, r, r); continue; }
                d.PushTransform(new RotateTransform(t * 50 + i * 47, p.X, p.Y));
                d.DrawEllipse(i % 3 == 0 ? Gold : Peach, null, p, 3.2, 1.9);
                d.Pop();
            }
        }
    }

    /// <summary>The thin line that says how far the song is, to a fraction of a pixel.</summary>
    sealed class Progress : FrameworkElement
    {
        static readonly Brush Rest = Frozen(Color.FromArgb(0x4A, 255, 255, 255));
        double x, hot;
        /// <summary>The mouse is on it: it gets thicker, and shows where to take hold of it.</summary>
        public bool Hot;
        public bool Warm(double dt)
        {
            var to = Hot ? 1.0 : 0; if (hot == to) return false;
            hot += (to - hot) * Math.Min(1, dt * 16); if (Math.Abs(to - hot) < 0.01) hot = to;
            InvalidateVisual(); return true;
        }
        public bool Step(double to, double part)
        {
            var w = Math.Max(1, ActualWidth);
            if (Math.Abs(to - x) * w < 0.02) return false;
            x = Math.Abs(to - x) * w < 0.3 ? to : x + (to - x) * Math.Min(1, part);
            InvalidateVisual();
            return true;
        }
        protected override void OnRender(DrawingContext d)
        {
            d.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight)); // all of it can be pressed
            double h = 2 + 2 * hot, y = 8.5 - 1.5 * hot, w = ActualWidth * x;
            d.DrawRoundedRectangle(Rest, null, new(0, y - h / 2, ActualWidth, h), h / 2, h / 2);
            if (x > 0) d.DrawRoundedRectangle(Brushes.White, null, new(0, y - h / 2, Math.Max(h, w), h), h / 2, h / 2);
            if (hot > 0) d.DrawEllipse(Brushes.White, null, new(Math.Clamp(w, 4, Math.Max(4, ActualWidth - 4)), y), 4.5 * hot, 4.5 * hot);
        }
    }

    /// <summary>One line of text that fades at its end, drifts when it is too long, and can be sung along to. New words push the old ones out.</summary>
    sealed class Line : FrameworkElement
    {
        static readonly Brush Both = Frozen(new LinearGradientBrush([new(Colors.Transparent, 0), new(Colors.White, 0.07), new(Colors.White, 0.9), new(Colors.Transparent, 1)], 0));
        static readonly Brush Past = Frozen(new LinearGradientBrush([new(Colors.Transparent, 0), new(Colors.White, 0.07)], 0));
        static readonly Brush Fade = Frozen(new LinearGradientBrush([new(Colors.White, 0.9), new(Colors.Transparent, 1)], 0));
        static readonly Color Lit = Colors.White, Unlit = Color.FromArgb(0x80, 255, 255, 255);
        readonly double size; readonly FontWeight weight;
        string text = ""; double sung = -1, x, oldX, oldTo, drift, turned = 1; FormattedText? ink, old; double[] ends = [];

        public Line(double size, FontWeight weight)
        {
            (this.size, this.weight) = (size, weight);
            TextOptions.SetTextHintingMode(this, TextHintingMode.Animated); // letters may stand between two pixels while they move
        }

        public void Say(string s, double upTo = -1, bool turn = true)
        {
            if (s != text || ink == null)
            {
                if (turn && ink != null) (old, oldX, oldTo, turned) = (ink, x, sung >= 0 ? Upto(sung) : -1, 0);
                text = s; x = drift = 0; ends = new double[s.Length + 1]; Array.Fill(ends, -1); ends[0] = 0;
                ink = new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Face, FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.White, null, TextFormattingMode.Ideal, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                InvalidateVisual();
            }
            if (Math.Abs(sung - upTo) > 0.002) { sung = upTo; InvalidateVisual(); }
        }

        /// <summary>A long title drifts to its end, waits, and drifts back. Words being sung stay in view.</summary>
        public bool Step(double dt, bool still)
        {
            if (ink == null) return false;
            var busy = turned < 1;
            if (busy) { turned = still ? 1 : Math.Min(1, turned + dt / 0.38); if (turned >= 1) old = null; InvalidateVisual(); }
            var over = ink.WidthIncludingTrailingWhitespace - ActualWidth * 0.92;
            double to = 0;
            if (over > 0 && ActualWidth > 20)
            {
                if (sung >= 0) to = Math.Clamp(Upto(sung) - ActualWidth * 0.45, 0, over);
                else if (!still)
                {
                    drift += dt; busy = true;
                    var run = over / 26 + 1; var t = drift % (2 * run + 6);
                    double Soft(double k) { k = Math.Clamp(k, 0, 1); return k * k * (3 - 2 * k); }
                    to = over * (t < run + 3 ? Soft((t - 3) / run) : 1 - Soft((t - run - 6) / run));
                }
            }
            if (Math.Abs(to - x) < 0.01) return busy;
            x += (to - x) * (sung >= 0 && !still ? Math.Min(1, dt * 6) : 1); InvalidateVisual();
            return true;
        }

        /// <summary>How far from the start the n-th letter is. Measured once: it is asked for on every frame.</summary>
        double Upto(double n)
        {
            var whole = Math.Clamp((int)n, 0, text.Length);
            double W(int k) => ends[k] >= 0 ? ends[k] : ends[k] = ink!.BuildHighlightGeometry(new(0, 0), 0, k)?.Bounds.Width ?? 0;
            return W(whole) + (whole < text.Length ? (W(whole + 1) - W(whole)) * (n - whole) : 0);
        }

        protected override Size MeasureOverride(Size a) => new(double.IsInfinity(a.Width) ? 100 : a.Width, size * 1.35);

        protected override void OnRender(DrawingContext d)
        {
            if (ink == null || ActualWidth < 1) return;
            d.PushClip(new RectangleGeometry(new(0, -1, ActualWidth, size * 1.6 + 1)));
            var k = 1 - Math.Pow(1 - turned, 3);
            if (old != null) Write(d, old, oldX, oldTo, -size * 0.75 * k, 1 - Math.Min(1, turned * 1.8));
            Write(d, ink, x, sung >= 0 ? Upto(sung) : -1, size * 0.75 * (1 - k), old == null ? 1 : k);
            d.Pop();
        }

        void Write(DrawingContext d, FormattedText t, double from, double lit, double y, double see)
        {
            if (see <= 0 || t.Text.Length == 0) return;
            var mask = (from > 1, t.WidthIncludingTrailingWhitespace - from > ActualWidth) switch { (true, true) => Both, (true, false) => Past, (false, true) => Fade, _ => null };
            if (see < 1) d.PushOpacity(see);
            if (mask != null) { d.PushOpacityMask(mask); d.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, size * 1.35)); }
            // The light runs over the words with a soft edge.
            t.SetForegroundBrush(lit < 0 ? Brushes.White : Frozen(new LinearGradientBrush([new(Lit, 0), new(Unlit, 1)], new(lit - from - 1, 0), new(lit - from + 9, 0)) { MappingMode = BrushMappingMode.Absolute }));
            d.DrawText(t, new(-from, y));
            if (mask != null) d.Pop();
            if (see < 1) d.Pop();
        }
    }
}
