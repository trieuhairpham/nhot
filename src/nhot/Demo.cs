using System.Windows.Threading;
using Nhot.Core;

namespace Nhot;

/// <summary>A player that only counts seconds. With NHOT_DEMO set, nhot runs on it: for pictures of the bar where no browser is.</summary>
sealed class Silent : IPlayer
{
    Track? on; double at; bool playing;
    public event Action<PlayerStatus>? Report;
    public Silent()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        t.Tick += (_, _) => { if (on == null) return; if (playing) at += 0.25; Report?.Invoke(new(on.Id, at, on.Duration, playing, Ended: at >= on.Duration)); };
        t.Start();
    }
    public void Play(Track t, double from = 0, double fade = 0) { on = t; at = from; playing = true; }
    public void Cue(Track t) { }
    public void Pause() => playing = false;
    public void Resume() => playing = true;
    public void Seek(double to) => at = to;
    public void Volume(double v) { }
    public void Stop() => on = null;
}

static class Demo
{
    public static readonly bool On = Environment.GetEnvironmentVariable("NHOT_DEMO") != null;
    public static void Run(Engine e, Bar bar, WebWindow pop, WebWindow app)
    {
        var step = Environment.GetEnvironmentVariable("NHOT_DEMO");
        if (step == "idle") return;
        static System.Windows.Media.Imaging.BitmapImage? Shot(string k) => Environment.GetEnvironmentVariable(k) is { } f ? new(new(f)) : null;
        if (step == "columns")
        {
            async void Go()
            {
                await Task.Delay(1500); pop.Toggle(null, "menu"); pop.Fit(324, 850, "menu:"); await Task.Delay(2000);
                foreach (var (a, b, w) in new[] { ("NHOT_SMALL", "NHOT_LARGE", 638), ("NHOT_LARGE", "NHOT_SMALL", 324) })
                { pop.last = Shot(a); pop.turn = "col"; await pop.Hold(); pop.Fit(w, 850, "menu:" + w); pop.last = Shot(b); await Task.Delay(1500); }
            }
            Go(); return;
        }
        if (step == "searchbox") { async void Go() { await Task.Delay(2500); pop.Toggle(bar.Anchor, ""); await Task.Delay(2500); pop.Leave(); } Go(); return; }
        if (step == "volume")
        {
            async void Go()
            {
                await Task.Delay(2500);
                foreach (var v in new[] { 40, 44, 48, 52, 60, 70, 84, 100 }) { e.Show(new("volume", "#0A84FF", "Âm lượng", v + "%") { Level = v }); e.Flush(); await Task.Delay(90); }
            }
            Go();
        }
        if (step is "open" or "openidle")
        {
            async void Go()
            {
                var m = bar.Anchor ?? default; var me = new Win32.Rect { Left = m.Left - 20, Right = m.Left + 372, Top = m.Top - 184, Bottom = m.Top - 8 };
                app.last = Shot("NHOT_LARGE");
                await Task.Delay(3000); app.Open("", me, Shot("NHOT_SMALL"));
                await Task.Delay(3000); app.Away(bar.Anchor);
            }
            if (step == "open") e.Do("play", new { track = new Track("demo", "Bài thử", "Nghệ sĩ thử", "", "", 200) }); Go(); return;
        }
        e.Do("play", new { track = new Track("demo", "Một Bài Hát Có Cái Tên Khá Dài Để Thử Chữ Trôi", "Nghệ sĩ thử", "", Environment.GetEnvironmentVariable("NHOT_COVER") ?? "", 200) });
        e.Do("seek", new { v = 30 });
        if (step == "reply") e.Show(new("message", "#8A4FB0", "Minh", "Tối nay đi xem phim với cả nhóm không, mình đặt vé luôn nhé", "Trả lời", Message: true) { App = "Zalo" }, true);
        if (step == "notice") e.Show(new("message", "#2A7AB8", "Đã chụp màn hình", "Bấm để mở ảnh") { App = "nhot" }, true);
        if (step == "lyrics") bar.Sample(new Lyrics([new(0, 300, "Mình ngồi sát lại gần hơn một chút", [new(0, 4, 0, 1), new(5, 4, 1, 300)])]));
        if (step == "grow")
        {
            async void Go() { await Task.Delay(2500); pop.Toggle(bar.Anchor, ""); await Task.Delay(2500); pop.Leave(); await Task.Delay(1200); pop.Toggle(bar.Anchor, "menu"); await Task.Delay(1800); pop.Leave(); }
            Go();
        }
        if (step == "motion")
        {
            // Shrinks and grows, lets a notice come and go, and notes where everything was on each frame.
            bar.Trace = new();
            async void Go()
            {
                await Task.Delay(3000); e.Do("set", new { k = "barWidth", v = 560 }); e.Flush();
                await Task.Delay(1200); e.Show(new("message", "#2A7AB8", "Đã chụp màn hình", "Bấm để mở ảnh") { App = "nhot" }, true); e.Flush();
                await Task.Delay(1500); e.Dismiss(); e.Flush();
                await Task.Delay(1000); e.Do("set", new { k = "barDisc", v = true }); e.Flush();
                await Task.Delay(1200); System.IO.File.WriteAllText(System.IO.Path.Combine(App.DataFolder, "trace.csv"), bar.Trace.ToString());
            }
            Go();
        }
        if (step == "paused") { var o = new Outside("Chrome", "Nghe như tình yêu - MCK remixx prod. By K", "MCK // Nger", "", 3, 180, true); e.Do("toggle"); e.Outside(o); e.Outside(o with { Playing = false }); }
        if (step == "next") { async void Go() { await Task.Delay(3000); e.Do("play", new { track = new Track("demo2", "Bài khác", "Ca sĩ khác", "", Environment.GetEnvironmentVariable("NHOT_COVER2") ?? "", 200) }); e.Flush(); } Go(); }
        if (step == "size") { async void Go() { await Task.Delay(1500); app.PreviewMouseLeftButtonDown += (_, _) => app.Resize("se"); app.Open(""); await Task.Delay(Environment.GetEnvironmentVariable("NHOT_SOON") != null ? 2500 : 7000); async Task Turn(string a, string b) { app.last = Shot(a); app.Whole(); await Task.Delay(60); app.last = Shot(b); } await Turn("NHOT_SMALL", "NHOT_LARGE"); await Task.Delay(2000); await Turn("NHOT_LARGE", "NHOT_SMALL"); } Go(); }
        if (step == "stage") { async void Go() { await Task.Delay(1500); app.Open(""); var pg = new Page(() => Task.FromException<Microsoft.Web.WebView2.Core.CoreWebView2Environment>(new InvalidOperationException())); Stage.Changed += () => pg.Seen = Stage.Place != null; pg.Go("x"); await Task.Delay(1500); Stage.Set(new() { Left = 56, Top = 72, Right = 772, Bottom = 475 }); await Task.Delay(2000); app.Left += 90; app.Top -= 30; await Task.Delay(2000); Stage.Set(null); } Go(); }
        if (step == "disc") e.Do("set", new { k = "barDisc", v = true });
        if (step == "focus") { e.Do("focus", new { v = 25 }); e.Show(new("message", "#8A4FB0", "Minh", "hi", Message: true) { App = "Zalo" }); }
    }
}
