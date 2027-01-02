using System.Runtime.InteropServices;

namespace Nhot;

static class Win32
{
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top;
        public readonly Rect Around(Rect o) => new() { Left = Math.Min(Left, o.Left), Top = Math.Min(Top, o.Top), Right = Math.Max(Right, o.Right), Bottom = Math.Max(Bottom, o.Bottom) }; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }
    delegate bool EnumProc(nint h, nint l);

    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint FindWindowEx(nint parent, nint after, string? cls, string? name);
    [DllImport("user32")] public static extern bool GetWindowRect(nint h, out Rect r);
    [DllImport("user32")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32")] static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("user32")] static extern nint SetWindowLongPtr(nint h, int i, nint v);
    [DllImport("user32")] public static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern nint GetShellWindow();
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(nint h, System.Text.StringBuilder s, int n);
    [DllImport("user32")] static extern nint MonitorFromWindow(nint h, int flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(nint m, ref MonitorInfo i);
    [DllImport("user32")] static extern int GetDpiForWindow(nint h);
    [DllImport("user32")] public static extern bool RegisterHotKey(nint h, int id, uint mods, uint key);
    [DllImport("user32")] public static extern bool AddClipboardFormatListener(nint h);
    [DllImport("user32")] public static extern bool GetCursorPos(out Spot p);
    [StructLayout(LayoutKind.Sequential)] struct MinMax { public Spot Spare, Size, At, Least, Most; }

    /// <summary>How small a window may get.</summary>
    public static nint Least(nint h, int m, nint l, double width, double height, ref bool handled)
    {
        if (m != 0x24) return 0; // WM_GETMINMAXINFO
        var (x, k) = (Marshal.PtrToStructure<MinMax>(l), Scale(h));
        x.Least = new() { X = (int)(width * k), Y = (int)(height * k) };
        Marshal.StructureToPtr(x, l, false); handled = true; return 0;
    }
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint h);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h, int a, ref int v, int size);
    [DllImport("shell32", CharSet = CharSet.Unicode)] public static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint SendMessageTimeout(nint h, uint m, nint w, string l, uint flags, uint ms, out nint r);
    /// <summary>Tells the taskbar to read its settings again.</summary>
    public static void TaskbarChanged() => SendMessageTimeout(0xFFFF, 0x1A, 0, "TraySettings", 2, 500, out _);

    public const nint Topmost = -1;
    public const uint NoActivate = 0x10, NoSize = 1, NoMove = 2, NoZOrder = 4;

    /// <summary>Keeps a window off Alt+Tab, and when asked from taking the focus.</summary>
    public static void ToolWindow(nint h, bool noActivate)
    {
        const int exStyle = -20;
        SetWindowLongPtr(h, exStyle, GetWindowLongPtr(h, exStyle) | 0x80 | (noActivate ? 0x08000000 : 0));
    }

    [DllImport("dwmapi")] static extern int DwmIsCompositionEnabled(out bool yes);
    /// <summary>Windows puts the screen together from glass. Not so under Wine, where nhot is tried out.</summary>
    public static bool Composed => !NativeLibrary.TryGetExport(NativeLibrary.Load("ntdll"), "wine_get_version", out _) && DwmIsCompositionEnabled(out var yes) == 0 && yes;
    public static void NoBorder(nint h) { var v = unchecked((int)0xFFFFFFFE); DwmSetWindowAttribute(h, 34, ref v, 4); }

    [DllImport("user32")] static extern nint GetDC(nint h);
    [DllImport("user32")] static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, uint how);
    /// <summary>A part of the screen as it is seen now. It takes a few milliseconds where a browser needs a quarter of a second for its picture.</summary>
    public static System.Windows.Media.Imaging.BitmapSource? Grab(Rect r)
    {
        nint screen = GetDC(0), dc = CreateCompatibleDC(screen), map = CreateCompatibleBitmap(screen, r.Width, r.Height), was = SelectObject(dc, map);
        try
        {
            if (map == 0 || !BitBlt(dc, 0, 0, r.Width, r.Height, screen, r.Left, r.Top, 0x00CC0020)) return null;
            SelectObject(dc, was);
            var b = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(map, 0, System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            b.Freeze(); return b;
        }
        catch (Exception e) when (e is COMException or ArgumentException or OutOfMemoryException) { return null; }
        finally { SelectObject(dc, was); DeleteObject(map); DeleteDC(dc); ReleaseDC(0, screen); }
    }

    /// <summary>A title bar in the dark of the rest.</summary>
    public static void Dark(nint h) { var v = 1; DwmSetWindowAttribute(h, 20, ref v, 4); }
    public static void Round(nint h, bool yes = true) { var v = yes ? 2 : 1; DwmSetWindowAttribute(h, 33, ref v, 4); }
    [StructLayout(LayoutKind.Sequential)] struct Accent { public int State, Flags; public uint Color; public int Animation; }
    [StructLayout(LayoutKind.Sequential)] struct Composition { public int What; public nint Data; public int Size; }
    [DllImport("user32")] static extern int SetWindowCompositionAttribute(nint h, ref Composition c);
    /// <summary>What lies behind the window shows through it, blurred, wherever the window itself draws nothing. Colour is AABBGGRR, and may not be all clear.</summary>
    public static bool Blur(nint h, uint colour)
    {
        var a = new Accent { State = 4, Color = colour }; var size = Marshal.SizeOf<Accent>(); var at = Marshal.AllocHGlobal(size);
        try { Marshal.StructureToPtr(a, at, false); var c = new Composition { What = 19, Data = at, Size = size }; return SetWindowCompositionAttribute(h, ref c) != 0; }
        catch (EntryPointNotFoundException) { return false; } // not a documented call: one day it may be gone
        finally { Marshal.FreeHGlobal(at); }
    }
    /// <summary>"Transparency effects" in the settings of Windows.</summary>
    public static bool Transparent => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) is not 0;

    /// <summary>Windows leaves this window's coming and going to us.</summary>
    public static void Still(nint h) { var v = 1; DwmSetWindowAttribute(h, 3, ref v, 4); }
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, int flags);
    /// <summary>Lets the whole window be seen through, 1 for not at all.</summary>
    public static void See(nint h, double how)
    {
        const int exStyle = -20; var now = GetWindowLongPtr(h, exStyle);
        if (how >= 1) { SetWindowLongPtr(h, exStyle, now & ~(nint)0x80000); return; }
        if ((now & 0x80000) == 0) SetWindowLongPtr(h, exStyle, now | 0x80000);
        SetLayeredWindowAttributes(h, 0, (byte)(how * 255), 2);
    }
    public static double Scale(nint h) => GetDpiForWindow(h) is > 0 and var d ? d / 96.0 : 1;
    /// <summary>The monitor without its taskbar. One that hides itself must still be able to come up.</summary>
    public static Rect WorkOf(nint h) { var i = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() }; GetMonitorInfo(MonitorFromWindow(h, 2), ref i); if (i.Work.Height == i.Monitor.Height) i.Work.Bottom -= 2; return i.Work; }
    public static Rect MonitorOf(nint h) { var i = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() }; GetMonitorInfo(MonitorFromWindow(h, 2), ref i); return i.Monitor; }

    [DllImport("user32")] static extern nint MonitorFromRect(ref Rect r, int flags);
    [DllImport("shcore")] static extern int GetDpiForMonitor(nint m, int kind, out uint x, out uint y);
    /// <summary>The monitor a place on the screen belongs to, and how much is enlarged there.</summary>
    public static (Rect Monitor, double Scale) ScreenAt(Rect at)
    {
        var m = MonitorFromRect(ref at, 2); var i = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(m, ref i);
        return (i.Monitor, GetDpiForMonitor(m, 0, out var x, out _) == 0 && x > 0 ? x / 96.0 : 1);
    }

    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    /// <summary>Resizes the window for as long as the button is held. Windows would do it too, but then it also draws a grey frame that shows through the glass.</summary>
    public static void StartResize(nint h, string edge, double leastWidth, double leastHeight, Action done)
    {
        if (edge.Length == 0 || !GetWindowRect(h, out var from) || !GetCursorPos(out var at)) return;
        var k = Scale(h); int w = (int)(leastWidth * k), t = (int)(leastHeight * k); var last = from;
        void Step(object? _, EventArgs e)
        {
            var held = (GetAsyncKeyState(1) | GetAsyncKeyState(2)) < 0;
            if (held && GetCursorPos(out var now))
            {
                int x = now.X - at.X, y = now.Y - at.Y; var r = from;
                if (edge.Contains('w')) r.Left = Math.Min(from.Left + x, from.Right - w);
                if (edge.Contains('e')) r.Right = Math.Max(from.Right + x, from.Left + w);
                if (edge.Contains('n')) r.Top = Math.Min(from.Top + y, from.Bottom - t);
                if (edge.Contains('s')) r.Bottom = Math.Max(from.Bottom + y, from.Top + t);
                if (!r.Equals(last)) { last = r; SetWindowPos(h, 0, r.Left, r.Top, r.Width, r.Height, NoActivate | NoZOrder); }
                return;
            }
            System.Windows.Media.CompositionTarget.Rendering -= Step; done();
        }
        System.Windows.Media.CompositionTarget.Rendering += Step;
    }

    /// <summary>Lets a double click on the top of a window without a frame ask for all of the screen.</summary>
    public static void CanMaximize(nint h) => SetWindowLongPtr(h, -16, GetWindowLongPtr(h, -16) | 0x10000);

    /// <summary>Puts a window in front of another and keeps it there, or lets it go again. One that is let go cannot take the focus.</summary>
    public static void Hold(nint h, nint owner)
    {
        SetWindowLongPtr(h, -8, owner); var now = GetWindowLongPtr(h, -20);
        SetWindowLongPtr(h, -20, owner != 0 ? now & ~(nint)0x08000000 : now | 0x08000000);
    }

    /// <summary>The taskbars, the main one first.</summary>
    public static List<nint> Taskbars()
    {
        var all = new List<nint>();
        if (FindWindowEx(0, 0, "Shell_TrayWnd", null) is not 0 and var main) all.Add(main);
        nint next = 0;
        while ((next = FindWindowEx(0, next, "Shell_SecondaryTrayWnd", null)) != 0) all.Add(next);
        return all;
    }

    [StructLayout(LayoutKind.Sequential)] public struct Spot { public int X, Y; }
    [DllImport("user32")] static extern nint WindowFromPoint(Spot p);
    [DllImport("user32")] static extern nint GetAncestor(nint h, uint what);
    /// <summary>Can the taskbar be seen right now? Over a game it comes up with the Start menu, while the game still covers the monitor.</summary>
    public static bool InSight(nint bar, Rect r)
    {
        var y = (r.Top + r.Bottom) / 2; // at both ends, where no bar of ours lies
        return GetAncestor(WindowFromPoint(new() { X = r.Left + 3, Y = y }), 2) == bar || GetAncestor(WindowFromPoint(new() { X = r.Right - 3, Y = y }), 2) == bar;
    }

    /// <summary>Is a game, a film or a slide show covering this monitor?</summary>
    public static bool Covered(Rect monitor)
    {
        var h = GetForegroundWindow();
        if (h == 0 || h == GetShellWindow()) return false;
        var name = new System.Text.StringBuilder(64);
        GetClassName(h, name, 64);
        if (name.ToString() is "WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "XamlExplorerHostIslandWindow" or "Windows.UI.Core.CoreWindow") return false;
        return GetWindowRect(h, out var r) && r.Left <= monitor.Left && r.Top <= monitor.Top && r.Right >= monitor.Right && r.Bottom >= monitor.Bottom;
    }
}
