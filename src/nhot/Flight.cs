using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Nhot;

/// <summary>How a shape gets from one place to the other.</summary>
sealed record Way(double Stiff, double Damp, Brush Back)
{
    /// <summary>What the window looked like last, if that is known.</summary>
    public BitmapSource? Picture { get; init; }
    /// <summary>The picture is as large as the shape; otherwise it keeps its size, and the shape shows more or less of it.</summary>
    public bool Stretched { get; init; } = true;
    /// <summary>How much of the picture is seen along the way, 0 at the start and 1 at the end.</summary>
    public Func<double, double> Seen { get; init; } = p => Math.Clamp((p - 0.15) / 0.5, 0, 1);
    /// <summary>The same for the whole shape.</summary>
    public Func<double, double> Solid { get; init; } = _ => 1;
    /// <summary>The cover at the left end of the card.</summary>
    public Brush? Art { get; init; }
    /// <summary>What it grows out of, as it looked. It gets larger with the shape and gives way to what comes.</summary>
    public BitmapSource? Before { get; init; }
    public bool Logo { get; init; }
    public double RoundFrom { get; init; } = 8;
    public double RoundTo { get; init; } = 8;
    /// <summary>Nothing is drawn below this line of the screen: what comes from the bar comes from behind the taskbar.</summary>
    public int? Floor { get; init; }
    /// <summary>How long it waits at the end for the window under it to be drawn, in seconds.</summary>
    public double Wait { get; init; }
    public double Fade { get; init; } = 0.12;
    /// <summary>Seconds, for what leaves: it sets off slowly and is fastest when it is gone. 0 is the spring.</summary>
    public double Lasts { get; init; }
}

/// <summary>A shape that grows from a button into a window, sinks from a window back into the bar, or turns one window into the next. The window itself
/// only takes its place at the end: a page that is resized on every frame stutters, a picture of it does not.</summary>
sealed class Flight : Window
{
    const double Spare = 50;
    readonly Canvas canvas = new();
    readonly Grid shape = new();
    readonly Rectangle back = new(), view = new(), was = new();
    readonly Rectangle art = new() { HorizontalAlignment = HorizontalAlignment.Left, OpacityMask = new LinearGradientBrush([new(Colors.White, 0.45), new(Colors.Transparent, 1)], 0) };
    readonly RectangleGeometry round = new();
    readonly Mark logo = new() { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    Spring at = new(1, 1, 1);
    Way way = new(1, 1, Brushes.Black);
    Rect from, to; double leaving, waited, gone, scale = 1; int left, top; bool done, drawn; TimeSpan frame; Action? landed;
    public bool Busy { get; private set; }

    public Flight()
    {
        Title = "nhot"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        ResizeMode = ResizeMode.NoResize; IsHitTestVisible = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -30000; Width = Height = 100;
        foreach (UIElement e in new UIElement[] { back, art, logo, was, view }) shape.Children.Add(e);
        shape.Clip = round; canvas.Children.Add(shape); Content = canvas;
        SourceInitialized += (_, _) => Win32.ToolWindow(new WindowInteropHelper(this).Handle, true);
    }

    public void Fly(Win32.Rect a, Win32.Rect b, double k, Way how, Action then) { Cover(a, a.Around(b), k, how); Go(b, how, then); }

    /// <summary>Lies still over a window, as its picture, until it is told where to go.</summary>
    public void Cover(Win32.Rect a, Win32.Rect area, double k, Way how)
    {
        var spare = (int)(Spare * k);
        (left, top, scale) = (area.Left - spare, area.Top - spare, k);
        from = to = In(a); way = how; at = new(0, 1, 1);
        (done, drawn, waited, leaving, frame, landed, Busy, gone) = (false, false, 0, 0, default, null, true, 0);
        var (w, h) = (area.Width + 2 * spare, area.Height + 2 * spare);
        canvas.Clip = how.Floor is { } f ? new RectangleGeometry(new(0, 0, w / k, Math.Max(0, (f - top) / k))) : null;
        Dress(); Opacity = 1; Draw();
        var me = new WindowInteropHelper(this).EnsureHandle();
        void Put() => Win32.SetWindowPos(me, Win32.Topmost, left, top, w, h, Win32.NoActivate);
        Put(); Show(); Put();
        CompositionTarget.Rendering -= Frame; CompositionTarget.Rendering += Frame;
    }

    public void Go(Win32.Rect b, Way how, Action then)
    {
        way = how; to = In(b); landed = then; at = new(0, how.Stiff, how.Damp) { To = 1 }; Dress();
    }

    /// <summary>The window under it is drawn: it may go.</summary>
    public void Drawn() => drawn = true;
    public new void Drop() { if (!Busy) return; CompositionTarget.Rendering -= Frame; Busy = false; landed = null; Hide(); view.Fill = was.Fill = art.Fill = null; }

    Rect In(Win32.Rect x) => new((x.Left - left) / scale, (x.Top - top) / scale, Math.Max(1, x.Width / scale), Math.Max(1, x.Height / scale));

    void Dress()
    {
        back.Fill = way.Back; art.Fill = way.Art; logo.Visibility = way.Logo ? Visibility.Visible : Visibility.Collapsed;
        was.Fill = way.Before == null ? null : new ImageBrush(way.Before) { Stretch = Stretch.UniformToFill };
        view.Fill = way.Picture == null ? null : way.Stretched ? new ImageBrush(way.Picture) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top }
            : new ImageBrush(way.Picture) { Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute, Viewport = new(0, 0, from.Width, from.Height) };
    }

    void Frame(object? _, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == frame) return;
        var dt = frame == default ? 1 / 60.0 : Math.Min(0.05, (now - frame).TotalSeconds); frame = now;
        if (landed == null && !done) { if ((waited += dt) > 1) Drop(); return; } // nobody said where to go
        if (way.Lasts > 0) at.X = Math.Pow(Math.Min(1, (gone += dt) / way.Lasts), 2.2); else at.Step(dt, false);
        Draw();
        // The window takes over the moment it gets there; the little it swings beyond fades with the shape.
        if (!done && at.X > 0.985) { done = true; waited = 0; Dispatcher.BeginInvoke(landed!); }
        if (!done) return;
        if (!drawn && (waited += dt) < way.Wait) return;
        leaving += dt / way.Fade; Opacity = Math.Clamp(1 - leaving, 0, 1);
        if (leaving >= 1) Drop();
    }

    void Draw()
    {
        double Mid(double a, double b) => a + (b - a) * at.X;
        var (w, h) = (Math.Max(1, Mid(from.Width, to.Width)), Math.Max(1, Mid(from.Height, to.Height)));
        shape.Width = w; shape.Height = h; Canvas.SetLeft(shape, Mid(from.X, to.X)); Canvas.SetTop(shape, Mid(from.Y, to.Y));
        var p = Math.Clamp(at.X, 0, 1); var r = Math.Min(way.RoundFrom + (way.RoundTo - way.RoundFrom) * p, Math.Min(w, h) / 2);
        round.Rect = new(0, 0, w, h); round.RadiusX = round.RadiusY = r;
        art.Width = h; logo.Width = logo.Height = Math.Clamp(Math.Min(w, h) * 0.5, 8, 72);
        view.Opacity = way.Seen(p); was.Opacity = Math.Clamp(1 - (p - 0.12) / 0.5, 0, 1); shape.Opacity = way.Solid(p);
    }
}
