using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Nhot;

/// <summary>A window that is seen through wherever nothing is drawn.
/// With AllowsTransparency all of it goes through the processor on every frame, which a 4K screen is too large for. A sheet of glass over the whole window never leaves
/// the graphics card. Not every computer draws that one right, so it is tried on a few pixels first, and only used where it was seen to work.</summary>
static class Glass
{
    public static bool Works { get; private set; }

    public static void Make(Window w)
    {
        System.Windows.Shell.WindowChrome.SetWindowChrome(w, new() { GlassFrameThickness = new(-1), ResizeBorderThickness = new(0), CaptionHeight = 0, CornerRadius = new(0), UseAeroCaptionButtons = false });
        w.SourceInitialized += (_, _) =>
        {
            var me = new WindowInteropHelper(w).Handle; Win32.Round(me, false); Win32.NoBorder(me); Win32.Still(me);
            HwndSource.FromHwnd(me)!.CompositionTarget!.BackgroundColor = Colors.Transparent;
        };
    }

    public static async Task Try(Action<object> log)
    {
        if (!Win32.Composed || RenderCapability.Tier >> 16 < 2) return;
        await Task.Delay(1500);
        for (var i = 0; i < 4 && !Works; i++) { if (i > 0) await Task.Delay(20000); Works = await Seen(); } // a game may be in front of everything just now
        if (!Works) log("Kính trong suốt không dùng được trên máy này, chuyển động vẽ theo cách cũ");
    }

    /// <summary>Shows a red dot in an otherwise empty window, somewhere on the screen that is not dark, and looks whether what was there is still there.</summary>
    static async Task<bool> Seen()
    {
        var all = System.Windows.Forms.Screen.PrimaryScreen!.Bounds; const int side = 16;
        Win32.Rect? place = null; byte[] was = [];
        for (var y = 1; y < 12 && place == null; y++)
            for (var x = 1; x < 16 && place == null; x++)
            {
                var r = new Win32.Rect { Left = all.Left + all.Width * x / 16, Top = all.Top + all.Height * (12 - y) / 12 }; r.Right = r.Left + side; r.Bottom = r.Top + side;
                if (Pixel(r, side - 2) is { } p && p.Max(b => (int)b) > 70) (place, was) = (r, p);
            }
        if (place is not { } at) return false;
        var dot = new Rectangle { Fill = Brushes.Red, Width = 5, Height = 5, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var w = new Window { Title = "nhot", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, IsHitTestVisible = false, Left = -30000, Top = -30000, Width = side, Height = side, Content = dot };
        Make(w);
        try
        {
            var me = new WindowInteropHelper(w).EnsureHandle(); Win32.ToolWindow(me, true); w.Show();
            await Task.Delay(120); // it is drawn before it is seen
            Win32.SetWindowPos(me, Win32.Topmost, at.Left, at.Top, side, side, Win32.NoActivate);
            await Task.Delay(120);
            return Pixel(at, 1) is [var b, var g, var r, ..] && r > 150 && g < 90 && b < 90 && Pixel(at, side - 2) is { } now && now.Take(3).Zip(was, (a, c) => Math.Abs(a - c)).Max() < 40;
        }
        finally { w.Close(); }
    }

    /// <summary>Blue, green and red of one pixel, as far from the corner in both ways.</summary>
    static byte[]? Pixel(Win32.Rect r, int at)
    {
        if (Win32.Grab(r) is not { } picture) return null;
        var p = new byte[4]; new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0).CopyPixels(new Int32Rect(at, at, 1, 1), p, 4, 0); return p[..3];
    }
}
