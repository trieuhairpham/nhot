using Microsoft.Win32;

namespace Nhot;

/// <summary>What Windows itself shows on the taskbar. The same values its Settings app writes, for this user only.</summary>
static class TaskbarSettings
{
    const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", Searching = @"Software\Microsoft\Windows\CurrentVersion\Search";
    static int box = 1;

    static int Read(string key, string name, int otherwise) { using var k = Registry.CurrentUser.OpenSubKey(key); return k?.GetValue(name) is int v ? v : otherwise; }
    static void Write(string key, string name, int v) { using var k = Registry.CurrentUser.CreateSubKey(key); k.SetValue(name, v, RegistryValueKind.DWord); }

    public static object Now => new { search = Read(Searching, "SearchboxTaskbarMode", 2) != 0, view = Read(Advanced, "ShowTaskViewButton", 1) != 0, widgets = Read(Advanced, "TaskbarDa", 1) != 0, center = Read(Advanced, "TaskbarAl", 1) != 0 };

    /// <summary>False when Windows keeps this one to itself.</summary>
    public static bool Set(string what, bool on)
    {
        try
        {
            switch (what)
            {
                case "search":
                    if (!on && Read(Searching, "SearchboxTaskbarMode", 2) is > 0 and var was) box = was; // comes back the way it was
                    Write(Searching, "SearchboxTaskbarMode", on ? box : 0); break;
                case "view": Write(Advanced, "ShowTaskViewButton", on ? 1 : 0); break;
                case "widgets": Write(Advanced, "TaskbarDa", on ? 1 : 0); break;
                case "center": Write(Advanced, "TaskbarAl", on ? 1 : 0); break;
                default: return true;
            }
            Task.Run(Win32.TaskbarChanged);
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { return false; }
    }
}
