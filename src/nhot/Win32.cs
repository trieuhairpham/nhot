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
    [DllImport("user32")] static extern bool ReleaseCapture();
    [DllImport("user32")] static extern bool PostMessage(nint h, int m, nint w, nint l);
    [DllImport("user32")] static extern bool GetCursorPos(out Spot p);
    [StructLayout(LayoutKind.Sequential)] struct MinMax { public Spot Spare, Size, At, Least, Most; }

    /// <summary>For a window that can be resized but draws everything itself: no frame around it, and when it is maximized it leaves the taskbar free.</summary>
    public static nint Frameless(nint h, int m, nint w, nint l, double leastWidth, double leastHeight, ref bool handled)
    {
        if (m == 0x83 && w != 0) { handled = true; return 0; } // WM_NCCALCSIZE: all of it is ours
        if (m != 0x24) return 0; // WM_GETMINMAXINFO
        var i = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref i)) return 0;
        var (x, k) = (Marshal.PtrToStructure<MinMax>(l), Scale(h));
        var hides = i.Work.Height == i.Monitor.Height ? 2 : 0; // a taskbar that hides itself must be able to come up
        x.At = new() { X = i.Work.Left - i.Monitor.Left, Y = i.Work.Top - i.Monitor.Top };
        x.Size = new() { X = i.Work.Width, Y = i.Work.Height - hides };
        x.Least = new() { X = (int)(leastWidth * k), Y = (int)(leastHeight * k) };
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

    /// <summary>A title bar in the dark of the rest.</summary>
    public static void Dark(nint h) { var v = 1; DwmSetWindowAttribute(h, 20, ref v, 4); }
    public static void Round(nint h) { var v = 2; DwmSetWindowAttribute(h, 33, ref v, 4); }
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

    public static void StartResize(nint h, string edge)
    {
        var hit = edge switch { "w" => 10, "e" => 11, "n" => 12, "nw" => 13, "ne" => 14, "s" => 15, "sw" => 16, "se" => 17, _ => 0 };
        if (hit == 0) return;
        GetCursorPos(out var at); ReleaseCapture();
        PostMessage(h, 0xA1, hit, (nint)(((at.Y & 0xFFFF) << 16) | (at.X & 0xFFFF))); // posted: Windows stays in there until the button is let go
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

    [StructLayout(LayoutKind.Sequential)] struct Spot { public int X, Y; }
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
