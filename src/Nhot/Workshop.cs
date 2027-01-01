using System.IO;
using System.Reflection;
using System.Windows.Threading;

namespace Nhot;

/// <summary>Only when run from the source: the pages come straight from src/Nhot/ui and follow every save.</summary>
static class Workshop
{
    /// <summary>The ui folder of the source, or null in the app people install.</summary>
    public static readonly string? Ui = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "Ui")?.Value is { Length: > 0 } p && Directory.Exists(p) ? Path.GetFullPath(p) : null;
    /// <summary>True: only styles changed, the page can stay as it is.</summary>
    public static event Action<bool>? Changed;
    static FileSystemWatcher? watcher;

    public static void Watch(Dispatcher ui)
    {
        if (Ui == null) return;
        var css = true;
        // Editors save in several goes: wait until it is quiet.
        var calm = new DispatcherTimer(DispatcherPriority.Normal, ui) { Interval = TimeSpan.FromMilliseconds(200) };
        calm.Tick += (_, _) => { calm.Stop(); var only = css; css = true; Changed?.Invoke(only); };
        void Saw(string file) { if (Path.GetExtension(file).ToLowerInvariant() is var x && x is ".css" or ".js" or ".html") ui.BeginInvoke(() => { css &= x == ".css"; calm.Stop(); calm.Start(); }); }
        watcher = new(Ui) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
        watcher.Changed += (_, e) => Saw(e.FullPath); watcher.Created += (_, e) => Saw(e.FullPath); watcher.Renamed += (_, e) => Saw(e.FullPath);
        watcher.EnableRaisingEvents = true;
    }
}
