using System.Windows;

namespace Nhot;

/// <summary>The place in the large window where the video is seen. The page that plays it lies over it, and goes wherever the window goes.</summary>
static class Stage
{
    static WebWindow? window;
    static Win32.Rect? hole;
    public static event Action? Changed;
    public static nint Owner => window is { IsVisible: true } w ? w.Handle : 0;

    public static void On(WebWindow app)
    {
        window = app;
        app.LocationChanged += (_, _) => Move(); app.SizeChanged += (_, _) => Move(); app.StateChanged += (_, _) => Move(); app.IsVisibleChanged += (_, _) => Move();
    }

    /// <summary>In pixels from the corner of the window. Null while no video is to be seen.</summary>
    public static void Set(Win32.Rect? at) { hole = at; Move(); }
    static void Move() { if (hole != null || Shown) { Shown = Place != null; Changed?.Invoke(); } }
    static bool Shown;

    /// <summary>The same place on the screen.</summary>
    public static Win32.Rect? Place =>
        hole is { } h && Owner != 0 && window is { IsVisible: true, WindowState: not WindowState.Minimized } && Win32.GetWindowRect(Owner, out var w)
            ? new() { Left = w.Left + h.Left, Top = w.Top + h.Top, Right = w.Left + h.Right, Bottom = w.Top + h.Bottom } : null;
}
