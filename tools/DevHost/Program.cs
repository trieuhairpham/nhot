// Runs the real engine and the real web UI in an ordinary browser, with a player that only counts seconds.
// Made for working on the UI, and testing it, without Windows:  dotnet run --project tools/DevHost -- <ui folder> <data folder> [port] [fixtures]
// With a fixtures folder every answer comes from recorded ones and nothing touches the network.
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Nhot.Core;

var ui = Path.GetFullPath(args[0]);
var port = args.Length > 2 ? args[2] : "5177";
var loop = new Loop();
SynchronizationContext.SetSynchronizationContext(loop);
var http = new HttpClient(args.Length > 3 ? new Recorded(args[3]) : new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(20) };
var player = new Silent();
var engine = new Engine(new Library(args[1]), player, new InnerTube(http), http)
{
    Suggested = args.Length > 3 ? () => Task.FromResult<(bool, JsonElement)?>((true, JsonDocument.Parse(File.ReadAllText(Path.Combine(args[3], "videos.json"))).RootElement)) : null,
    ColorsOf = u => Task.FromResult(new[] { ("#1E7A72", "#0A2A2E"), ("#D24B27", "#5B1A2E"), ("#3179CB", "#15306E"), ("#C94C7C", "#5A1F44") }[(uint)u.GetHashCode() % 4]),
};
var clients = new List<HttpListenerResponse>();
var shell = new List<string>(); var bar = new Dictionary<string, bool> { ["search"] = true, ["view"] = true, ["widgets"] = true, ["center"] = true };
double master = 62; var mic = true; var air = false; var bt = true; var clips = new List<object> { new { text = "Cuộc họp dời sang 15:00" }, new { text = "https://example.com" } };
engine.Shell += (a, m) =>
{
    shell.Add(a);
    if (a == "setVolume") master = m.GetProperty("v").GetDouble();
    if (a == "mic") mic = !mic;
    if (a == "flipBluetooth") bt = !bt;
    if (a == "flipAirplane") { air = !air; bt = !air; }
    if (a == "taskbar") bar[m.GetProperty("k").GetString()!] = m.GetProperty("v").GetBoolean();
    if (a == "tidy") bar["view"] = bar["widgets"] = bar["center"] = false;
    if (a == "clearClips") clips.Clear();
};
engine.Send += json =>
{
    foreach (var c in clients.ToList())
        try { c.OutputStream.Write(Encoding.UTF8.GetBytes("data: " + json + "\n\n")); c.OutputStream.Flush(); } catch { clients.Remove(c); }
};
player.Report += engine.Status;

var web = new HttpListener();
web.Prefixes.Add($"http://localhost:{port}/");
web.Start();
_ = Task.Run(async () =>
{
    while (true) { var c = await web.GetContextAsync(); loop.Post(_ => Serve(c), null); }
});
var last = DateTime.UtcNow; var ticks = 0;
var clock = new Timer(_ => loop.Post(_ =>
{
    var n = DateTime.UtcNow; player.Step((n - last).TotalSeconds); last = n;
    if (++ticks % 4 == 0) engine.Tick();
    engine.Flush();
}, null), null, 250, 250);
Console.WriteLine($"http://localhost:{port}/?mode=app  http://localhost:{port}/?mode=pop");
loop.Run();

async void Serve(HttpListenerContext c)
{
    try
    {
        var path = c.Request.Url!.AbsolutePath;
        if (path == "/events")
        {
            c.Response.ContentType = "text/event-stream"; c.Response.SendChunked = true;
            c.Response.OutputStream.Write(": hi\n\n"u8); c.Response.OutputStream.Flush();
            clients.Add(c.Response); return;
        }
        if (path == "/msg")
        {
            var m = (await JsonDocument.ParseAsync(c.Request.InputStream)).RootElement;
            var a = m.GetProperty("a").GetString()!;
            object? answer = a switch
            {
                "system" => new
                {
                    master, volumes = new[] { new { id = "chrome", name = "Chrome", volume = 41 }, new { id = "zoom", name = "Zoom", volume = 75 }, new { id = "dc", name = "Discord", volume = 100 }, new { id = "st", name = "Steam", volume = 88 } },
                    outputs = new[] { new { id = "1", name = "Loa", sub = "High Definition Audio Device", on = true }, new { id = "2", name = "Tai nghe", sub = "USB Audio Device", on = false } },
                    mic, radio = new { air, bt }, brightness = 70, clips, monitors = 2, taskbar = bar, version = "0.4", update = "", startup = true, notifications = "ok", cpu = 17, ram = 58, disk = 64, battery = 82, net = new { name = "Ethernet", down = 135000.0, up = 158000.0 }, meeting = "Không có họp trong 1 giờ tới",
                    specs = new List<Specs.Line> { new("cpu", "AMD Ryzen 7 7800X3D 8-Core Processor", "AMD · 8 nhân, 16 luồng · 4,2 GHz") }.Concat(Specs.Ram([new(17179869184, 34, 6000, "04CD", "F5-6000J3038F16G"), new(17179869184, 34, 6000, "04CD", "F5-6000J3038F16G")])).Concat([new("gpu", "NVIDIA GeForce RTX 4070", "12 GB VRAM · 2560 × 1440, 165 Hz"), new("board", "B650M GAMING WIFI", "Mainboard · Gigabyte Technology Co., Ltd."), new("disk", "Samsung SSD 990 PRO 2TB", "SSD NVMe · 2 TB"), new("monitor", "Windows 11 Pro", "25H2 · bản dựng 26200 · 64-bit")]),
                    buds = new { name = "AirPods Pro", left = 92, right = 95, @case = 80, single = -1 },
                },
                "shellLog" => shell,
                "jumpTo" => player.Jump(m.GetProperty("left").GetDouble()),
                _ => await engine.Handle(a, m),
            };
            await c.Response.OutputStream.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(answer, Engine.Json));
        }
        else
        {
            var file = Path.GetFullPath(Path.Combine(ui, path == "/" ? "index.html" : path[1..]));
            if (!file.StartsWith(ui) || !File.Exists(file)) c.Response.StatusCode = 404;
            else
            {
                c.Response.ContentType = Path.GetExtension(file) switch { ".html" => "text/html; charset=utf-8", ".js" => "text/javascript", ".css" => "text/css", ".svg" => "image/svg+xml", _ => "application/octet-stream" };
                await c.Response.OutputStream.WriteAsync(await File.ReadAllBytesAsync(file));
            }
        }
        c.Response.Close();
    }
    catch (Exception e) { Console.Error.WriteLine(e); try { c.Response.Abort(); } catch { } }
}

class Silent : IPlayer
{
    Track? on; double at; bool playing;
    public event Action<PlayerStatus>? Report;
    public void Play(Track t, double from = 0, double fade = 0) { on = t; at = from; playing = true; }
    public void Cue(Track t) { }
    public void Pause() => playing = false;
    public void Resume() => playing = true;
    public void Seek(double to) => at = to;
    public void Volume(double v) { }
    public void Stop() { on = null; }
    public object? Jump(double left) { if (on != null) at = Math.Max(0, on.Duration - left); return null; }
    public void Step(double dt) { if (on == null) return; if (playing) at += dt; Report?.Invoke(new(on.Id, at, on.Duration, playing, Ended: at >= on.Duration && on.Duration > 0)); }
}

class Loop : SynchronizationContext
{
    readonly BlockingCollection<(SendOrPostCallback, object?)> q = [];
    public override void Post(SendOrPostCallback d, object? s) => q.Add((d, s));
    public void Run() { SetSynchronizationContext(this); foreach (var (d, s) in q.GetConsumingEnumerable()) try { d(s); } catch (Exception e) { Console.Error.WriteLine(e); } }
}

class Recorded(string folder) : HttpMessageHandler
{
    /// <summary>Whatever is asked for, these lyrics are its.</summary>
    static string Sung(string url, int k) { var q = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query); return (k == 0 ? q["track_name"] ?? q["q"] : q["artist_name"] ?? q["q"])?.Replace("\"", "") ?? ""; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        await Task.Delay(120, ct);
        var url = r.RequestUri!.ToString(); var body = r.Content == null ? "" : await r.Content.ReadAsStringAsync(ct);
        string? name = url.Contains("/search?") && !url.Contains("lrclib") ? body.Contains("zzz") ? "" : body.Contains("EgIQAg") ? "channels" : body.Contains("EgIQAw") ? "music" : "videos"
            : url.Contains("/next?") ? body.Contains("continuation\":") ? "comments" : body.Contains("playlistId") ? "mix" : "watch" : body.Contains("PL4fGSI1pDJn4") ? "top" : body.Contains("UC-9-kyTW8") ? "music" : body.Contains("browseId\":\"UC") ? "channel" : url.Contains("/browse?") ? "playlist" : null;
        var text = url.Contains("lrclib") ? """[{"trackName":"@T","artistName":"@A","duration":0,"syncedLyrics":"[00:01.00]Củi nổ lách tách giữa sương\n[00:05.00]Mình ngồi sát lại gần hơn\n[00:09.00]Guitar lạc một phím đàn\n[00:13.00]Mà ai cũng hát theo vang\n[00:17.00]Đêm nay đừng ai về nhé\n[00:21.00]Lửa còn hồng như má em\n[00:25.00]\n[00:30.00]Ở lại thêm chút nữa thôi"}]""".Replace("@T", Sung(url, 0)).Replace("@A", Sung(url, 1))
            : name == "" ? "{}" : name != null ? await File.ReadAllTextAsync(Path.Combine(folder, name + ".json"), ct) : null;
        return text == null ? throw new HttpRequestException("not recorded: " + url) : new(HttpStatusCode.OK) { Content = new StringContent(text) };
    }
}
