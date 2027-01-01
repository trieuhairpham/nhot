using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Nhot.Core;

namespace Nhot;

/// <summary>One song on YouTube Music's own page, in a browser nobody sees.
/// The page is left as it is: its adverts play, and an account signed in there counts.</summary>
sealed class Page : IPage
{
    // Runs in the page. It reads the page's player and passes orders on; it changes nothing else.
    const string Script = """
        (() => {
          if (location.hostname !== 'music.youtube.com' || window.top !== window) return;
          // The page would like to be asked before it goes. It goes when Nhot says so.
          window.addEventListener('beforeunload', e => e.stopImmediatePropagation(), true);
          const s = { play: null, volume: null, seek: 0, own: '', over: false };
          window.__nhot = s;
          setInterval(() => {
            const p = document.querySelector('#movie_player'), v = document.querySelector('video');
            if (!p || !p.getVideoData || !v) return;
            const ad = p.classList.contains('ad-showing') || p.classList.contains('ad-interrupting');
            const id = (p.getVideoData() || {}).video_id || '';
            if (s.volume !== null) { p.unMute(); p.setVolume(s.volume); s.volume = null; }
            if (!ad && !s.own && id && v.readyState > 1) s.own = id;
            if (!ad && s.own && id && id !== s.own) s.over = true; // the page went on to a song of its own
            if (s.over) p.pauseVideo();
            else if (s.own && !ad) {
              if (s.seek > 0) { p.seekTo(s.seek, true); s.seek = 0; }
              if (s.play !== null) { if (s.play) p.playVideo(); else p.pauseVideo(); s.play = null; }
            }
            chrome.webview.postMessage({ pos: v.currentTime || 0, dur: isFinite(v.duration) ? v.duration : 0, playing: !v.paused && v.readyState > 2, ad, ended: s.over || (v.ended && !ad), own: !!s.own, user: window.ytcfg && ytcfg.get ? !!ytcfg.get('LOGGED_IN') : null });
          }, 200);
        })();
        """;

    readonly WebView2 view = new();
    readonly Window window;
    readonly Func<Task<CoreWebView2Environment>> environment;
    CoreWebView2? core;
    bool dead, muted;
    public event Action<PageReport>? Said;
    public event Action<string>? Failed;

    public Page(Func<Task<CoreWebView2Environment>> environment)
    {
        this.environment = environment;
        window = new() { Content = view, Width = 480, Height = 320, Left = -30000, Top = -30000, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Title = "Nhot phát nhạc" };
        window.SourceInitialized += (_, _) => Win32.ToolWindow(new WindowInteropHelper(window).Handle, true);
    }

    public bool Muted { set { muted = value; if (core != null && !dead) core.IsMuted = value; } }

    public async void Go(string video)
    {
        try
        {
            await Task.Delay(120); // pressing "next" five times should not open five pages
            if (dead) return;
            window.Show();
            await view.EnsureCoreWebView2Async(await environment());
            if (dead) return;
            core = view.CoreWebView2;
            core.IsMuted = true; // until the page says its first word, and has been told how loud to be
            await core.AddScriptToExecuteOnDocumentCreatedAsync(Script);
            if (dead) return;
            var spoke = false;
            core.WebMessageReceived += async (_, e) =>
            {
                if (dead || !e.Source.StartsWith("https://music.youtube.com/")) return;
                using var d = JsonDocument.Parse(e.WebMessageAsJson); var m = d.RootElement;
                bool B(string k) => m.GetProperty(k).GetBoolean();
                Said?.Invoke(new(m.GetProperty("pos").GetDouble(), m.GetProperty("dur").GetDouble(), B("playing"), B("ad"), B("ended"), B("own"), m.GetProperty("user") is { ValueKind: JsonValueKind.True or JsonValueKind.False } u ? u.GetBoolean() : null));
                if (spoke) return;
                spoke = true; await Task.Delay(260);
                if (!dead) core.IsMuted = muted;
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.ProcessFailed += (_, _) => { if (!dead) Failed?.Invoke("process"); };
            core.NavigationCompleted += (_, e) => { if (!dead && !e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Failed?.Invoke(e.WebErrorStatus.ToString()); };
            core.Navigate("https://music.youtube.com/watch?v=" + Uri.EscapeDataString(video));
        }
        catch (Exception e) when (dead || e is WebView2RuntimeNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException) { if (!dead) Failed?.Invoke(e.Message); }
    }

    public async void Run(string script)
    {
        if (core == null || dead) return;
        try { await core.ExecuteScriptAsync(script); } catch (Exception e) when (dead || e is InvalidOperationException or System.Runtime.InteropServices.COMException) { /* the page is on its way out */ }
    }

    public void Kill()
    {
        if (dead) return;
        dead = true;
        try { if (core != null) core.IsMuted = true; } catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
        window.Dispatcher.BeginInvoke(() => { view.Dispose(); window.Close(); }); // closes the page for good; not from inside one of its own events
    }

    public static IPlayer Player(Func<Task<CoreWebView2Environment>> environment)
    {
        var p = new Decks(() => new Page(environment));
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        t.Tick += (_, _) => p.Tick();
        t.Start();
        return p;
    }
}
