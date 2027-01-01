using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Nhot;

/// <summary>YouTube's own home page, as it stands for whoever is signed in. It is opened unseen in the same browser as the players, read once and closed.</summary>
static class Feed
{
    /// <summary>Null when the page could not be read.</summary>
    public static async Task<(bool SignedIn, JsonElement Page)?> Read(Func<Task<CoreWebView2Environment>> environment)
    {
        var view = new WebView2();
        var window = new Window { Content = view, Width = 1200, Height = 800, Left = -30000, Top = -30000, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Title = "nhot đọc trang chủ" };
        window.SourceInitialized += (_, _) => Win32.ToolWindow(new WindowInteropHelper(window).Handle, true);
        try
        {
            window.Show();
            await view.EnsureCoreWebView2Async(await environment());
            var core = view.CoreWebView2; core.IsMuted = true; core.NewWindowRequested += (_, e) => e.Handled = true;
            var loaded = new TaskCompletionSource<bool>();
            core.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
            core.Navigate("https://www.youtube.com/");
            if (await Task.WhenAny(loaded.Task, Task.Delay(20000)) != loaded.Task || !await loaded.Task || !core.Source.StartsWith("https://www.youtube.com/")) return null;
            var said = await core.ExecuteScriptAsync("window.ytcfg && ytcfg.get && window.ytInitialData ? { user: !!ytcfg.get('LOGGED_IN'), page: window.ytInitialData } : null");
            using var d = JsonDocument.Parse(said);
            return d.RootElement.ValueKind != JsonValueKind.Object ? null : (d.RootElement.GetProperty("user").GetBoolean(), d.RootElement.GetProperty("page").Clone());
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or InvalidOperationException or JsonException or System.Runtime.InteropServices.COMException) { return null; }
        finally { view.Dispose(); window.Close(); }
    }
}
