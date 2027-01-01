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
                static System.Windows.Media.Imaging.BitmapImage? Shot(string k) => Environment.GetEnvironmentVariable(k) is { } f ? new(new(f)) : null;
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
        if (step == "size") { async void Go() { await Task.Delay(1500); app.Open(""); await Task.Delay(6000); app.WindowState = System.Windows.WindowState.Maximized; await Task.Delay(2000); app.WindowState = System.Windows.WindowState.Normal; } Go(); var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3500) }; t.Tick += (_, _) => { t.Stop(); Win32.StartResize(app.Handle, "se"); }; t.Start(); }
        if (step == "disc") e.Do("set", new { k = "barDisc", v = true });
        if (step == "focus") { e.Do("focus", new { v = 25 }); e.Show(new("message", "#8A4FB0", "Minh", "hi", Message: true) { App = "Zalo" }); }
    }
}
