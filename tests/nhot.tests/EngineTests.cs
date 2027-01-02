using System.Text.Json;
using Nhot.Core;
using Xunit;

namespace Nhot.Tests;

public class EngineTests : IDisposable
{
    class Fake : IPlayer
    {
        public List<string> Log = [];
        public void Play(Track t, double at = 0, double fade = 0) => Log.Add($"play {t.Id} at {at:0} fade {fade:0}");
        public void Cue(Track t) => Log.Add("cue " + t.Id);
        public void Pause() => Log.Add("pause");
        public void Resume() => Log.Add("resume");
        public void Seek(double to) => Log.Add($"seek {to:0}");
        public void Volume(double v) { }
        public void Stop() => Log.Add("stop");
    }
    class Apps : IMediaApps { public int Toggles; public void Toggle() => Toggles++; public int Pauses; public void Pause() => Pauses++; public void Next() { } public void Previous() { } public double Went = -1; public void Seek(double to) => Went = to; }
    class Offline : HttpMessageHandler { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) => throw new HttpRequestException("offline"); }

    readonly string dir = Directory.CreateTempSubdirectory("nhot").FullName;
    readonly Fake player = new();
    DateTime now = new(2026, 5, 4, 6, 29, 0);
    readonly Engine e;
    static Track T(string id, double d = 200) => new(id, "Bài " + id, "Ca sĩ", "", "", d);
    public EngineTests() => e = New();
    static EngineTests() => Engine.Again = [0.02, 0.02, 0.02, 0.02];
    Engine New() { var h = new HttpClient(new Offline()); return new(new Library(dir), player, new InnerTube(h), h, () => now); }
    public void Dispose() => Directory.Delete(dir, true);
    void At(string id, double pos, double dur = 200, bool playing = true) => e.Status(new(id, pos, dur, playing));
    void All(params string[] ids) => e.Do("playAll", new { tracks = ids.Select(i => T(i)) });

    async Task<Page> Home(bool again = false)
    {
        var m = JsonSerializer.SerializeToElement(new { a = "open", id = "home", again });
        return (Page)JsonSerializer.SerializeToElement(await e.Handle("open", m), Engine.Json).GetProperty("data").Deserialize<Page>(Engine.Json)!;
    }
    static JsonElement Videos() => JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "videos.json"))).RootElement;

    [Fact] public async Task The_home_page_is_the_accounts_own_and_says_why_when_it_is_not()
    {
        (bool, JsonElement)? page = null; var read = 0; e.Suggested = () => { read++; return Task.FromResult(page); };
        Assert.Equal("failed", (await Home()).How);
        page = (false, Videos()); var h = await Home(); Assert.Equal("out", h.How); Assert.Empty(h.Tracks); Assert.False(e.SignedIn);
        await Home(); Assert.Equal(2, read); // it knows that for half an hour
        e.Account(true); page = (true, Videos()); h = await Home(); Assert.Equal("", h.How); Assert.NotEmpty(h.Tracks); Assert.Equal(3, read);
        page = (true, JsonDocument.Parse("[]").RootElement); h = await Home(); Assert.NotEmpty(h.Tracks); // still the same half hour
        h = await Home(again: true); Assert.Equal("empty", h.How); Assert.Equal(4, read);
    }

    [Fact] public async Task Signing_in_while_the_home_page_is_read_reads_it_anew()
    {
        var first = new TaskCompletionSource<(bool, JsonElement)?>(); var read = 0;
        e.Suggested = () => ++read == 1 ? first.Task : Task.FromResult<(bool, JsonElement)?>((true, Videos()));
        var h = Home(); e.Account(true); first.SetResult((false, Videos()));
        Assert.NotEmpty((await h).Tracks); Assert.Equal(2, read); Assert.True(e.SignedIn);
    }

    [Fact] public async Task The_page_keeps_the_speed_of_the_video()
    {
        var states = new List<JsonElement>(); e.Send += x => { var d = JsonDocument.Parse(x).RootElement; if (d.GetProperty("t").GetString() == "state") states.Add(d); };
        All("a"); e.Status(new("a", 10, 200, true, Rate: 2)); e.Flush(); await Task.Delay(300); e.Flush(); e.Flush(); // suggestions and words have been looked for
        Assert.Equal(2, states[^1].GetProperty("rate").GetDouble()); var n = states.Count;
        now = now.AddSeconds(3); e.Status(new("a", 16, 200, true, Rate: 2)); e.Flush(); Assert.Equal(n, states.Count); // just where the page thinks it is
        now = now.AddSeconds(3); e.Status(new("a", 20, 200, true, Rate: 2)); e.Flush(); Assert.Equal(n + 1, states.Count); // it was held up
        Assert.Equal(20, states[^1].GetProperty("pos").GetDouble());
        now = now.AddSeconds(1); e.Status(new("a", 22, 200, true)); e.Flush(); Assert.Equal(1, states[^1].GetProperty("rate").GetDouble());
    }

    [Fact] public void Words_are_moved_for_one_song_only()
    {
        All("a", "b"); At("a", 1); e.Flush(); e.Do("set", new { k = "lyricOffset", v = -1.5 }); Assert.Equal(-1.5, e.Settings.LyricOffset);
        e.Do("next"); e.Flush(); Assert.Equal(0, e.Settings.LyricOffset);
        All("a"); e.Flush(); Assert.Equal(-1.5, e.Settings.LyricOffset);
    }

    class Tube(List<string> asked) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            if (!r.RequestUri!.Host.StartsWith("youtubei")) throw new HttpRequestException("offline");
            asked.Add(r.RequestUri.AbsolutePath.Split('/')[^1] + " " + await r.Content!.ReadAsStringAsync(c));
            return new(System.Net.HttpStatusCode.OK) { Content = new StringContent(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", r.RequestUri.AbsolutePath.EndsWith("next") ? "mix.json" : "playlist.json"))) };
        }
    }

    [Fact] public async Task A_link_to_a_list_on_YouTube_is_kept_and_played()
    {
        var asked = new List<string>(); var h = new HttpClient(new Tube(asked));
        var x = new Engine(new Library(dir), player, new InnerTube(h), h, () => now);
        async Task<JsonElement> Do(string a, string text) => JsonSerializer.SerializeToElement(await x.Handle(a, JsonSerializer.SerializeToElement(new { text })), Engine.Json);
        var r = await Do("import", "https://youtu.be/FN7ALfpGxiI?list=RDFN7ALfpGxiI");
        Assert.True(r.GetProperty("ok").GetBoolean()); Assert.True(r.GetProperty("plays").GetBoolean()); Assert.True(r.GetProperty("count").GetInt32() > 5);
        Assert.Contains("FN7ALfpGxiI", asked[0]); Assert.Contains("RDFN7ALfpGxiI", asked[0]); Assert.StartsWith("next", asked[0]);
        Assert.Single(x.Lib.Data.Playlists); Assert.DoesNotContain("kết hợp", x.Lib.Data.Playlists[0].Name); Assert.True(x.Loading); Assert.NotEmpty(x.Queue.Next);
        asked.Clear(); r = await Do("link", "youtube.com/playlist?list=PLabc"); Assert.True(r.GetProperty("ok").GetBoolean()); Assert.Contains("VLPLabc", asked[0]); Assert.Single(x.Lib.Data.Playlists);
        r = await Do("link", "https://www.youtube.com/playlist?list=WL"); Assert.Contains("chỉ mình bạn", r.GetProperty("why").GetString());
    }

    [Theory]
    [InlineData("https://youtu.be/XYzWM2MFGwg?list=RDgBACwYxyheg", "XYzWM2MFGwg", "RDgBACwYxyheg")] [InlineData("https://www.youtube.com/watch?v=L_z9YHX5ous&list=PL1-_a&index=3", "L_z9YHX5ous", "PL1-_a")]
    [InlineData("music.youtube.com/playlist?list=OLAK5uy_x", "", "OLAK5uy_x")] [InlineData(" https://youtube.com/shorts/L_z9YHX5ous?si=abc ", "L_z9YHX5ous", "")] [InlineData("https://m.youtube.com/watch?v=L_z9YHX5ous", "L_z9YHX5ous", "")]
    public void Links_are_read_however_they_are_written(string link, string video, string list) => Assert.Equal((video, list), InnerTube.Link(link));
    [Theory] [InlineData("https://youtube.com/@kenh")] [InlineData("https://notyoutube.com/watch?v=L_z9YHX5ous")] [InlineData("Sơn Tùng - youtu.be")] [InlineData("")] [InlineData("https://open.spotify.com/playlist/1")]
    public void Other_links_are_left_alone(string link) => Assert.Null(InnerTube.Link(link));

    [Fact] public void Cues_then_fades_into_the_next()
    {
        All("a", "b"); At("a", 1); At("a", 170); At("a", 171); At("a", 193);
        Assert.Equal(["play a at 0 fade 0", "cue b", "play b at 0 fade 7"], player.Log);
        Assert.True(e.Mixing); Assert.Equal("b", e.Track!.Id);
        At("a", 194); // the old deck still talks while it fades
        Assert.Equal(0, e.Position);
    }
    [Fact] public void Without_crossfade_waits_for_the_end()
    {
        e.Do("set", new { k = "crossfade", v = 0 }); All("a", "b"); At("a", 1); At("a", 195); Assert.Equal("a", e.Track!.Id);
        At("a", 199.8); Assert.Equal("play b at 0 fade 0", player.Log[^1]);
    }
    [Fact] public void Stops_when_nothing_follows() { All("a"); At("a", 1); At("a", 199.9); Assert.False(e.On); Assert.Equal("stop", player.Log[^1]); }
    [Fact] public void Repeat_one_starts_over() { All("a", "b"); e.Do("repeat"); e.Do("repeat"); At("a", 1); At("a", 199.9); Assert.Equal(["seek 0", "resume"], player.Log[^2..]); Assert.Equal("a", e.Track!.Id); }
    [Fact] public void Counts_a_play_once() { All("a"); At("a", 1); At("a", 31); At("a", 40); Assert.Equal(1, e.Lib.Data.Plays["a"].Count); }
    [Fact] public void Broken_tracks_are_skipped_but_not_for_ever()
    {
        All("a", "b", "c", "d"); foreach (var id in new[] { "a", "b", "c" }) e.Status(new(id, 0, 0, false, Error: "x"));
        Assert.Equal("stop", player.Log[^1]); Assert.Equal("c", e.Queue.Current!.Id);
    }
    [Fact] public void An_ad_moves_nothing() { All("a", "b"); At("a", 1); e.Status(new("a", 14.9, 15, true, Ad: true)); Assert.True(e.Ad); Assert.Equal("a", e.Track!.Id); Assert.Equal(200, e.Duration); }
    [Fact] public void Picks_up_where_it_closed()
    {
        All("a", "b"); At("a", 50); e.Close(); player.Log.Clear();
        var again = New(); Assert.Equal("a", again.Track!.Id); Assert.False(again.On); again.Do("toggle");
        Assert.Equal("play a at 50 fade 0", player.Log[^1]); Assert.Equal("b", again.Queue.Next.Single().Id);
    }
    [Fact] public void Seeking_elsewhere_stays_where_it_was_sent()
    {
        var apps = new Apps(); e.Apps = apps; var web = new Outside("Chrome", "Video", "Kênh", "", 20, 200, true); e.Outside(web);
        e.Do("seek", new { v = 120 }); Assert.Equal(120, apps.Went); Assert.Equal(120, e.At);
        now = now.AddSeconds(0.5); e.Outside(web with { Position = 20.5 }); Assert.Equal(120.5, e.At, 2); // the browser has not noticed yet
        now = now.AddSeconds(0.5); e.Outside(web with { Position = 121 }); Assert.Equal(121, e.At);
        e.Outside(web with { Position = 30 }); Assert.Equal(30, e.At); // moved by hand there
        e.Do("seek", new { v = 90 }); now = now.AddSeconds(4); e.Outside(web with { Position = 34 }); Assert.Equal(34, e.At); // it cannot be moved
        e.Do("seek", new { v = 90 }); e.Outside(web with { Title = "Khác", Position = 1 }); Assert.Equal(1, e.At);
    }
    [Fact] public void Gives_way_to_other_apps()
    {
        var apps = new Apps(); e.Apps = apps; All("a"); At("a", 1);
        var o = new Outside("Spotify", "Sóng", "Khơi", "", 5, 100, true); e.Outside(o);
        Assert.True(e.External); Assert.Equal("Sóng", e.Track!.Title);
        e.Do("play", new { track = T("z") }); Assert.Equal((1, 0), (apps.Pauses, apps.Toggles)); Assert.False(e.External);
        e.Do("play", new { track = T("y") }); Assert.Equal((2, 0), (apps.Pauses, apps.Toggles)); // pressed twice: never started again
    }
    [Fact] public void Signing_in()
    {
        All("a", "b"); At("a", 1);
        e.Status(new("a", 1, 30, true, Ad: true, SignedIn: false)); Assert.Equal("Đăng nhập", e.Isle!.Button);
        e.Dismiss(); e.Status(new("a", 2, 30, true, Ad: true, SignedIn: false)); Assert.Null(e.Isle); // said once
        At("a", 40); e.Account(true); Assert.True(e.SignedIn); Assert.Equal("play a at 40 fade 0", player.Log[^1]); // the page is opened anew
        At("a", 50); e.Do("toggle"); e.Account(true); e.Do("toggle"); Assert.Equal("play a at 50 fade 0", player.Log[^1]);
    }
    [Fact] public void A_browser_that_starts_to_play_stops_Nhot()
    {
        var apps = new Apps(); e.Apps = apps; All("a", "b"); At("a", 20);
        var web = new Outside("Chrome", "Video", "Kênh", "", 0, 100, false); e.Outside(web); Assert.True(e.On); // paused there: nothing happens
        e.Outside(web with { Playing = true }); Assert.Equal("pause", player.Log[^1]); Assert.True(e.External); Assert.Equal("Video", e.Track!.Title);
        // Back to nhot: the browser pauses, and a late report of it still playing stops nothing.
        e.Do("play", new { track = T("c") }); var n = player.Log.Count(l => l == "pause"); Assert.Equal(1, apps.Pauses);
        e.Outside(web with { Playing = true, Position = 1 }); Assert.Equal(n, player.Log.Count(l => l == "pause")); At("c", 1); Assert.Equal("Bài c", e.Track!.Title);
        e.Outside(web); e.Outside(web with { Playing = true }); Assert.Equal(n + 1, player.Log.Count(l => l == "pause")); // pressed there again
        // Paused there, the video stays on show, and play starts it again, not nhot' song.
        e.Outside(web with { Position = 9 }); Assert.Equal("Video", e.Track!.Title); Assert.False(e.On); Assert.Equal(9, e.At);
        e.Do("toggle"); Assert.Equal(1, apps.Toggles); Assert.Equal(n + 1, player.Log.Count(l => l == "pause"));
        e.Outside(null); Assert.Equal("Bài c", e.Track!.Title); // the tab is closed
    }
    [Fact] public void Does_not_take_itself_for_another_app()
    {
        All("a"); At("a", 20); var n = player.Log.Count;
        e.Outside(new("WebView", "Bài a (Official)", "", "", 20, 200, true, "", false)); e.Outside(new("WebView", "x", "", "", 21, 200, true, "", false));
        Assert.Equal(n, player.Log.Count); Assert.True(e.On);
        e.Outside(new("Chrome", "Bài a", "", "", 0, 200, true)); Assert.Equal("pause", player.Log[^1]); // the same song, but truly elsewhere
    }
    class Service(Func<int, string?> answer) : HttpMessageHandler
    {
        public int Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) =>
            r.RequestUri!.Host != "lrclib.net" || answer(++Asked) is not { } json ? throw new HttpRequestException("offline") : Task.FromResult(new HttpResponseMessage { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
    }
    static string Lrc(params (string Text, double Length)[] l) => System.Text.Json.JsonSerializer.Serialize(l.Select(x => new { trackName = "Bài a", artistName = "Ca sĩ", duration = x.Length, syncedLyrics = "[00:01.00]" + x.Text }));
    async Task<Engine> Sings(Func<int, string?> answer, Func<Engine, bool> until, Action<Engine> act)
    {
        var h = new HttpClient(new Service(answer)); var x = new Engine(new Library(dir), player, new InnerTube(h), h, () => now);
        act(x); for (var i = 0; i < 200 && !until(x); i++) { x.Flush(); await Task.Delay(10); }
        return x;
    }
    [Fact] public async Task Lyrics_are_asked_for_again_when_the_net_fails()
    {
        var x = await Sings(n => n < 3 ? null : Lrc(("câu đầu", 200)), x => x.Lyrics != null, x => x.Do("playAll", new { tracks = new[] { T("a") } }));
        Assert.Equal("câu đầu", x.Lyrics!.Lines[0].Text);
    }
    [Fact] public async Task Lyrics_follow_the_length_a_browser_corrects()
    {
        var web = new Outside("Chrome", "Bài a", "Ca sĩ", "", 1, 90, true); // still the last video's length
        var x = await Sings(_ => Lrc(("bản ngắn", 180), ("bản dài", 200)), _ => false, x => { x.Outside(web); x.Flush(); });
        Assert.Null(x.Lyrics);
        x.Outside(web with { Duration = 200 }); for (var i = 0; i < 100 && x.Lyrics == null; i++) { x.Flush(); await Task.Delay(10); }
        Assert.Equal("bản dài", x.Lyrics!.Lines[0].Text);
    }
    [Fact] public void Closing_what_is_on_show_goes_back_to_the_one_before()
    {
        var spotify = new Outside("Spotify", "Sóng", "Khơi", "", 5, 100, true); var web = new Outside("Chrome", "Video 2", "Kênh", "", 5, 100, true, "ảnh 2");
        e.Outside(spotify); e.Outside(web); Assert.Equal("Video 2", e.Track!.Title);
        // one browser, two tabs: it reports the tab before, paused, and its picture a moment later
        e.Outside(web with { Title = "Video 1", Playing = false }); e.Outside(web with { Title = "Video 1", Playing = false, Cover = "ảnh 1" });
        Assert.Equal(("Video 1", "ảnh 1"), (e.Track!.Title, e.Track.Cover));
        e.Outside(spotify with { Playing = false }); Assert.Equal("Sóng", e.Track!.Title); // the browser is closed
        All("a"); At("a", 5); e.Outside(web); Assert.True(e.External);
        e.Outside(spotify with { Playing = false }); Assert.Equal("Bài a", e.Track!.Title); // nhot played after Spotify did
    }
    [Fact] public void Rests_when_all_is_closed()
    {
        Assert.True(e.Resting); var web = new Outside("Chrome", "Video", "Kênh", "", 5, 100, true);
        e.Outside(web); Assert.False(e.Resting); e.Outside(web with { Playing = false }); Assert.False(e.Resting); e.Outside(null); Assert.True(e.Resting);
        All("a"); Assert.False(e.Resting); At("a", 5); e.Close();
        var again = New(); Assert.Equal("a", again.Track!.Id); Assert.True(again.Resting); again.Do("toggle"); Assert.False(again.Resting); // kept from last time, not on show
    }
    [Fact] public void Volume_is_shown_over_a_message_which_then_comes_back()
    {
        Notice Loud(int v) => new("volume", "", "Âm lượng", v + "%") { Level = v };
        e.Show(new("x", "", "Minh", "hi", Message: true)); now = now.AddSeconds(1); e.Show(Loud(40)); e.Show(Loud(44));
        Assert.Equal(44, e.Isle!.Level); now = now.AddSeconds(6); e.Tick(); Assert.Equal("Minh", e.Isle!.Title); now = now.AddSeconds(6); e.Tick(); Assert.Null(e.Isle);
        e.Do("set", new { k = "quiet", v = true }); e.Show(Loud(50)); Assert.Equal(50, e.Isle!.Level); e.Show(new("clipboard", "", "Đã chép", "a")); Assert.Equal(50, e.Isle!.Level);
    }
    [Fact] public void Alarm_of_the_panel()
    {
        e.Do("setAlarm", new { at = "06:05", on = true }); e.Do("setAlarm", new { at = "07:05", on = false }); var a = Assert.Single(e.Settings.Alarms); Assert.Equal("07:05", a.At); Assert.False(a.On);
        foreach (var k in new[] { "noticeVolume", "noticePicture", "noticeReply" }) e.Do("set", new { k, v = false });
        Assert.False(e.Settings.NoticeVolume || e.Settings.NoticePicture || e.Settings.NoticeReply); e.Do("set", new { k = "hideBanners", v = true }); Assert.True(e.Settings.HideBanners);
    }
    [Fact] public void Parts_in_words()
    {
        var r = Assert.Single(Specs.Ram([new(17179869184, 34, 6000, "04CD", "F5-6000 "), new(17179869184, 34, 6000, "04CD", "F5-6000 ")]));
        Assert.Equal("RAM 32 GB DDR5", r.Title); Assert.Equal("6000 MT/s\n2 thanh 16 GB · G.Skill F5-6000", r.Text);
        r = Assert.Single(Specs.Ram([new(8589934592, 0, 0, "Undefined", "")])); Assert.Equal("RAM 8 GB", r.Title); Assert.Equal("1 thanh 8 GB", r.Text);
        Assert.Equal("", Specs.RamMaker("0xABCD")); Assert.Equal("Kingston", Specs.RamMaker("Kingston")); Assert.Equal("Intel Core i5", Specs.Clean("Intel(R) Core(TM) i5 ")); Assert.Equal("2 TB", Specs.Size(2000398934016)); Assert.Empty(Specs.Ram([]));
        Assert.Equal("18° · Nhiều mây", Weather.Now("{\"current\":{\"temperature_2m\":18.2,\"weather_code\":3}}")); Assert.Equal("", Weather.Now("{}"));
    }
    [Theory, InlineData("Facebook", "", 30, true), InlineData("(3) Facebook", "", 30, true), InlineData("Chrome", "", 30, true), InlineData("Clip lạ", "", 0, true), InlineData("Clip lạ", "", 30, false), InlineData("Facebook", "Minh", 30, false)]
    public void A_page_left_behind_by_a_video_goes_away(string title, string artist, double length, bool gone)
    {
        var web = new Outside("Chrome", title, artist, "", 1, length, true); e.Outside(web); Assert.False(e.Resting);
        e.Outside(web with { Playing = false }); now = now.AddSeconds(3); e.Outside(web with { Playing = false }); Assert.False(e.Resting);
        now = now.AddSeconds(3); e.Outside(web with { Playing = false }); Assert.Equal(gone, e.Resting); now = now.AddMinutes(1); e.Outside(web with { Playing = false }); Assert.Equal(gone, e.Resting);
        e.Outside(web); Assert.False(e.Resting); e.Outside(web with { Playing = false }); Assert.False(e.Resting); // played again: the grace starts anew
    }
    [Fact] public void Clocks()
    {
        e.Do("addAlarm", new { at = "06:30", label = "Chạy bộ" }); e.Tick(); Assert.Null(e.Isle);
        now = now.AddMinutes(1); e.Tick(); Assert.Equal("Chạy bộ", e.Isle!.Text); e.Dismiss(); e.Tick(); Assert.Null(e.Isle);
        e.Do("focus", new { v = 25 }); e.Do("focusPause"); now = now.AddHours(1); e.Tick(); Assert.Equal(1500, e.FocusLeft);
        e.Show(new("x", "", "Minh", "1", Message: true)); e.Show(new("x", "", "Minh", "2", Message: true)); Assert.Null(e.Isle); Assert.Equal(2, e.Held.Single().Count);
        e.Do("focusPause"); now = now.AddMinutes(26); e.Tick(); Assert.Equal("Xong một phiên", e.Isle!.Title);
        All("a"); At("a", 1); e.Do("sleep", new { v = 15 }); now = now.AddMinutes(16); e.Tick(); Assert.Equal("pause", player.Log[^1]);
        At("a", 2); e.Do("sleep", new { v = -1 }); At("a", 199.9); Assert.Equal("pause", player.Log[^1]); Assert.Equal("a", e.Track!.Id);
    }
    [Fact] public void Unread_messages_become_bubbles()
    {
        e.Show(new("x", "", "Minh", "hi", Message: true)); now = now.AddSeconds(4); e.Tick(); Assert.NotNull(e.Isle); e.Linger(); now = now.AddSeconds(4); e.Tick(); Assert.NotNull(e.Isle); now = now.AddSeconds(2); e.Tick(); Assert.Null(e.Isle); Assert.Empty(e.Held);
        e.Do("set", new { k = "quiet", v = true }); e.Show(new("x", "", "Minh", "hi", Message: true)); e.Unhold(e.Held.Single()); e.Dismiss(); Assert.Empty(e.Held); Assert.Null(e.Isle);
    }
    [Fact] public void Nothing_but_the_song_stays_on_the_bar()
    {
        e.Show(new("alarm", "", "Báo thức", ""), true); now = now.AddSeconds(6); e.Tick(); Assert.Null(e.Isle);
        e.Do("set", new { k = "quiet", v = true }); e.Show(new("x", "", "Minh", "hi", Message: true)); now = now.AddSeconds(4); e.Tick(); Assert.Single(e.Held);
        e.LingerHeld(); now = now.AddSeconds(4); e.Tick(); Assert.Single(e.Held); now = now.AddSeconds(2); e.Tick(); Assert.Empty(e.Held);
    }
    [Fact] public async Task Lists()
    {
        var id = (string)(await e.Handle("newList", System.Text.Json.JsonSerializer.SerializeToElement(new { name = " Đi làm " })))!;
        e.Do("addTo", new { list = id, track = T("a") }); e.Do("addTo", new { list = id, track = T("a") });
        Assert.Equal("Đi làm", new Library(dir).Data.Playlists.Single().Name); Assert.Single(new Library(dir).Data.Playlists[0].Tracks);
        e.Do("removeFrom", new { list = id, id = "a" }); Assert.Empty(new Library(dir).Data.Playlists[0].Tracks);
        e.Do("deleteList", new { list = id }); Assert.Empty(e.Lib.Data.Playlists);
    }
    [Fact] public void Jumping_skips_what_stood_before() { All("a", "b", "c", "d"); e.Do("jump", new { v = 1 }); Assert.Equal("c", e.Track!.Id); Assert.Equal("d", e.Queue.Next.Single().Id); e.Do("previous"); Assert.Equal("a", e.Track!.Id); }
}
