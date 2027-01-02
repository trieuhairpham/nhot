using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Nhot;

/// <summary>YouTube's own home page, as it stands for whoever is signed in. It is opened unseen in the same browser as the players, read once and closed.</summary>
static class Feed
{
    /// <summary>Null when the page could not be read; the log says why.</summary>
    public static async Task<(bool SignedIn, JsonElement Page)?> Read(Func<Task<CoreWebView2Environment>> environment, Action<object> log)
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
            if (await Task.WhenAny(loaded.Task, Task.Delay(25000)) != loaded.Task || !await loaded.Task) { log("Trang chủ YouTube: không mở được"); return null; }
            if (!core.Source.StartsWith("https://www.youtube.com/")) { log("Trang chủ YouTube: bị chuyển sang " + new Uri(core.Source).Host); return null; }
            // It draws itself a little later, and gives more as it is scrolled.
            for (var i = 0; i < 14; i++)
            {
                await Task.Delay(450);
                if (int.TryParse(await core.ExecuteScriptAsync("window.scrollTo(0, document.documentElement.scrollHeight), document.querySelectorAll('ytd-rich-item-renderer').length"), out var n) && n >= 40) break;
            }
            var said = await core.ExecuteScriptAsync("""
                (() => {
                  if (!window.ytcfg || !ytcfg.get || !window.ytInitialData) return null;
                  const page = [window.ytInitialData.contents];
                  for (const e of document.querySelectorAll('ytd-rich-item-renderer')) try { const d = e.data || e.polymerController && e.polymerController.data; if (d) page.push(JSON.parse(JSON.stringify(d.content || d))); } catch { }
                  return { user: !!ytcfg.get('LOGGED_IN'), page };
                })()
                """);
            using var d = JsonDocument.Parse(said);
            return d.RootElement.ValueKind != JsonValueKind.Object ? null : (d.RootElement.GetProperty("user").GetBoolean(), d.RootElement.GetProperty("page").Clone());
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or InvalidOperationException or JsonException or System.Runtime.InteropServices.COMException) { log(e); return null; }
        finally { view.Dispose(); window.Close(); }
    }
}
