using System.Text.Json;
using Nhot.Core;
using Xunit;

public class LyricsTests
{
    [Fact] public void Shares_a_line_between_its_words()
    {
        var l = Lyrics.Parse("[00:10.00]Biển hát câu cuối cùng\n[00:14.50]\n[00:16.00]Hoàng hôn", 20)!;
        Assert.Equal(3, l.Lines.Count);
        Assert.Equal(-1, l.IndexAt(9.9)); Assert.Equal(0, l.IndexAt(10)); Assert.Equal(2, l.IndexAt(99));
        var line = l.Lines[0];
        Assert.Equal(5, line.Words.Count);
        Assert.Equal(0, line.Sung(10)); Assert.Equal(line.Text.Length, line.Sung(14.5));
        for (double t = 10, was = 0; t < 14.5; t += 0.1) { Assert.True(line.Sung(t) >= was); was = line.Sung(t); }
        Assert.Equal(20, l.Lines[2].End);
    }
    [Fact] public void Reads_word_stamps_repeats_and_offset()
    {
        var l = Lyrics.Parse("[offset:+500]\n[00:01.50]<00:01.50>Một <00:02.50>hai\n[00:05.00][00:09.00]Lặp")!;
        Assert.Equal("Một hai", l.Lines[0].Text);
        Assert.Equal(1.0, l.Lines[0].Start, 3);
        Assert.Equal(4, l.Lines[0].Sung(2.0), 3);
        Assert.Equal([4.5, 8.5], l.Lines.Skip(1).Select(x => x.Start));
        Assert.Null(Lyrics.Parse("không có mốc giờ"));
    }
    [Theory]
    [InlineData("Sơn Tùng M-TP - Chúng Ta Của Hiện Tại (Official Music Video)", "Sơn Tùng M-TP Official", "Chúng Ta Của Hiện Tại")]
    [InlineData("Waiting For You | MONO | Official MV", "MONO", "Waiting For You")]
    [InlineData("SƠN TÙNG M-TP | MUỘN RỒI MÀ SAO CÒN | OFFICIAL MUSIC VIDEO", "Sơn Tùng M-TP Official", "MUỘN RỒI MÀ SAO CÒN")]
    [InlineData("HOÀ MINZY ft XUÂN HINH | BẮC BLING (BẮC NINH) | OFFICIAL MV", "Hòa Minzy", "BẮC BLING (BẮC NINH)")]
    [InlineData("Nghe như tình yêu - MCK remixx prod. By K", "MCK // Nger", "Nghe như tình yêu")]
    [InlineData("See Tình", "Hoàng Thùy Linh", "See Tình")]
    [InlineData("Ngày Mai Người Ta Lấy Chồng - Thành Đạt", "Thành Đạt", "Ngày Mai Người Ta Lấy Chồng")]
    [InlineData("Live Forever", "Oasis", "Live Forever")]
    public void Cleans_titles(string title, string artist, string want) => Assert.Equal(want, LyricsSource.CleanTitle(title, artist));
}

public class QueueTests
{
    static Track T(string id) => new(id, id, "x");
    static PlayQueue Q(params string[] ids) { var q = new PlayQueue(new Random(1)); q.Play(ids.Select(T)); return q; }

    [Fact] public void Plays_picks_then_suggestions()
    {
        var q = Q("a", "b"); q.Suggest([T("s")]);
        Assert.Equal("b", q.Advance()!.Id); Assert.Equal("s", q.Advance()!.Id); Assert.Null(q.Advance());
        Assert.Equal("b", q.Back()!.Id); Assert.Equal("s", q.Peek()!.Id);
    }
    [Fact] public void Repeats()
    {
        var q = Q("a", "b"); q.Repeat = Repeat.One;
        Assert.Equal("a", q.Advance()!.Id); Assert.Equal("b", q.Advance(true)!.Id);
        q.Repeat = Repeat.All;
        Assert.Equal(["a", "b", "a", "b", "a"], Enumerable.Range(0, 5).Select(_ => q.Advance()!.Id));
        var one = Q("a"); one.Repeat = Repeat.All;
        Assert.Equal(["a", "a", "a"], Enumerable.Range(0, 3).Select(_ => one.Advance()!.Id));
    }
    [Fact] public void Shuffle_can_be_undone()
    {
        var q = Q("0", "1", "2", "3", "4", "5", "6", "7"); q.SetShuffle(true);
        Assert.NotEqual(["1", "2", "3", "4", "5", "6", "7"], q.Next.Select(t => t.Id));
        var gone = q.Advance()!.Id; q.SetShuffle(false);
        Assert.Equal(new[] { "1", "2", "3", "4", "5", "6", "7" }.Where(x => x != gone), q.Next.Select(t => t.Id));
    }
}

public class LibraryTests
{
    static string Dir() => Directory.CreateTempSubdirectory("nhot").FullName;

    [Fact] public void Survives_a_restart_and_a_broken_file()
    {
        var dir = Dir(); var l = new Library(dir); var t = new Track("a", "Sóng", "Khơi Xa");
        l.ToggleLike(t); l.CountPlay(t); l.CountPlay(t); l.Settings.Crossfade = 3; l.Save();
        var again = new Library(dir);
        Assert.True(again.IsLiked("a")); Assert.Equal(2, again.Data.Plays["a"].Count); Assert.Equal(3, again.Settings.Crossfade);
        File.WriteAllText(Path.Combine(dir, "library.json"), "{ hỏng");
        Assert.True(new Library(dir).IsLiked("a"));
    }
    [Fact] public async Task Suggests_nothing_dismissed_or_just_heard()
    {
        var l = new Library(Dir()); for (var i = 0; i < 8; i++) l.CountPlay(new("h" + i, "h" + i, "Ca sĩ " + i));
        var radio = Enumerable.Range(0, 20).Select(i => new Track("r" + i, "r" + i, "A" + i / 4, Duration: 200)).Append(new("h1", "h1", "Ca sĩ 1", Duration: 200)).ToList();
        var r = new Recommender(l, (_, _) => Task.FromResult(radio), new Random(1));
        var first = await r.Pick(new("h0", "h0", "x"), []);
        Assert.Equal(6, first.Count); Assert.DoesNotContain(first, t => t.Id.StartsWith('h')); Assert.All(first, t => Assert.NotEmpty(t.Reason));
        Assert.True(first.GroupBy(t => t.Artist).All(g => g.Count() <= 2));
        r.Dismiss(first);
        Assert.Empty((await r.Pick(null, [])).Select(t => t.Id).Intersect(first.Select(t => t.Id)));
    }
}

public class SourceTests
{
    static JsonElement Fixture(string n) => JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", n))).RootElement;

    static void Sound(List<Track> t, int least) { Assert.True(t.Count >= least, t.Count + " videos"); Assert.All(t, x => { Assert.NotEmpty(x.Title); Assert.NotEmpty(x.Artist); Assert.DoesNotContain("lượt xem", x.Artist); Assert.True(x.Duration > 0); Assert.Equal($"https://i.ytimg.com/vi/{x.Id}/mqdefault.jpg", x.Cover); }); }

    [Fact] public void Reads_what_stands_below_a_video()
    {
        var a = InnerTube.ParseAbout(Fixture("watch.json"));
        Assert.Contains("lượt xem", a.Views); Assert.Contains("trước", a.Date); Assert.Contains("đăng ký", a.Fans); Assert.StartsWith("https://", a.Face); Assert.Contains("RichChoi", a.Text); Assert.NotEmpty(a.Talk);
        var c = InnerTube.ParseComments(Fixture("comments.json"));
        Assert.Equal("1.001", c.Count); Assert.Equal(4, c.Comments.Count); Assert.NotEmpty(c.Next); Assert.NotEqual(c.Next, c.Comments[0].More);
        Assert.Equal(("@nguoi1", "290", "4"), (c.Comments[0].Name, c.Comments[0].Likes, c.Comments[0].Answers)); Assert.NotEmpty(c.Comments[0].More);
    }

    [Theory, InlineData("videos.json"), InlineData("mix.json"), InlineData("top.json"), InlineData("playlist.json")]
    public void Reads_videos(string file) => Sound(InnerTube.ParseTracks(Fixture(file)), 10);
    [Theory, InlineData("videos.json"), InlineData("top.json")]
    public void Knows_what_a_card_shows(string file) { var t = InnerTube.ParseTracks(Fixture(file)); Assert.All(t, x => Assert.Contains("lượt xem", x.Info)); Assert.All(t, x => Assert.StartsWith("https://", x.Face)); }
    [Fact] public void Reads_a_channel()
    {
        var p = InnerTube.ParsePage(Fixture("channel.json"));
        Sound(p.Tracks, 10); Assert.Equal("Sơn Tùng M-TP Official", p.Title); Assert.Contains("đăng ký", p.Subtitle); Assert.All(p.Tracks, t => Assert.StartsWith("Sơn Tùng M-TP", t.Artist)); Assert.DoesNotContain(p.Tracks, t => t.Artist.Contains("Official")); Assert.NotEmpty(p.Cover);
    }
    [Fact] public void Reads_a_playlist() { var p = InnerTube.ParsePage(Fixture("playlist.json")); Assert.NotEmpty(p.Title); Assert.Equal("YouTube Music Global Charts", p.Subtitle); Assert.NotEmpty(p.Cover); }
    [Fact] public void Reads_channels_and_playlists()
    {
        var c = InnerTube.ParseCollections(Fixture("channels.json"));
        Assert.Equal("Sơn Tùng M-TP Official", c[0].Title); Assert.Equal(Kind.Artist, c[0].Kind); Assert.Contains("đăng ký", c[0].Subtitle); Assert.StartsWith("https://", c[0].Cover);
        var l = InnerTube.ParseCollections(Fixture("music.json")); Assert.True(l.Count > 10); Assert.All(l, x => { Assert.Equal(Kind.Playlist, x.Kind); Assert.StartsWith("VL", x.Id); Assert.NotEmpty(x.Cover); });
    }
    [Theory, InlineData("Vũ. - Topic", "Vũ."), InlineData("HoangThuyLinhVEVO", "HoangThuyLinh"), InlineData("Sơn Tùng M-TP Official", "Sơn Tùng M-TP"), InlineData("Official", "Official"), InlineData("Đen Vâu Official Channel", "Đen Vâu")]
    public void Names_of_channels(string channel, string name) => Assert.Equal(name, InnerTube.Name(channel));

    [Fact] public void Reads_imports()
    {
        var (n, e) = Importer.ParseSpotify("""<script id="__NEXT_DATA__" type="application/json">{"props":{"entity":{"name":"Chill","trackList":[{"title":"Sóng","subtitle":"Khơi Xa","duration":185000}]}}}</script>""");
        Assert.Equal("Chill", n); Assert.Equal(new("Sóng", "Khơi Xa", 185), e.Single());
        (n, e) = Importer.ParseDeezer("""{"title":"D","tracks":{"data":[{"title":"Mây","duration":200,"artist":{"name":"B"}}]}}""");
        Assert.Equal(new("Mây", "B", 200), e.Single());
        Assert.Equal([new("Lạc Trôi", "Sơn Tùng M-TP", 0), new("See Tình", "", 0)], Importer.ParseText("Sơn Tùng M-TP - Lạc Trôi\n\n See Tình "));
    }
    [Theory, InlineData("[0,0,0.4,1,1]", true), InlineData("[0.5,1,1,1,1]", false), InlineData("[0,0,0,0,0]", false)]
    public void Rain(string mm, bool soon) => Assert.Equal(soon, Weather.RainSoon("{\"minutely_15\":{\"precipitation\":" + mm + "}}"));

    /// <summary>Asks the real YouTube. Runs only with NHOT_LIVE=1.</summary>
    [Fact] public async Task Live()
    {
        if (Environment.GetEnvironmentVariable("NHOT_LIVE") != "1") return;
        var tube = new InnerTube(new HttpClient());
        foreach (var q in new[] { "sơn tùng m-tp", "đen vâu", "mỹ tâm", "vũ", "chillies" })
        {
            var hits = await tube.Songs(q); Assert.NotEmpty(hits);
            Assert.All(hits, t => { Assert.NotEmpty(t.Artist); Assert.DoesNotContain("•", t.Artist); Assert.NotEmpty(t.Cover); });
        }
        var songs = await tube.Songs("sơn tùng m-tp");
        Assert.True((await tube.Radio(songs[0].Id)).Count > 10);
        foreach (var k in new[] { Kind.Artist, Kind.Playlist })
        {
            List<Collection> c = [];
            foreach (var q in new[] { "sơn tùng m-tp", "hoàng thùy linh", "đen vâu" }) if (c.Count == 0) c = await tube.Collections(q, k);
            Assert.NotEmpty(c);
            var p = await tube.Open(c[0].Id);
            Console.WriteLine($"{k}: {c.Count}, {c[0].Title} -> '{p.Title}' by '{p.Subtitle}' {p.Tracks.Count} tracks, {p.More.Count} more; first {p.Tracks.FirstOrDefault()}");
            Assert.NotEmpty(p.Tracks);
        }
        var got = await new Importer(new HttpClient(), tube).Import("Sơn Tùng M-TP - Lạc Trôi\nHoàng Thùy Linh - See Tình");
        Assert.Equal(2, got.Tracks.Count); Console.WriteLine(string.Join("; ", got.Tracks));
    }
}

public class SmallThingsTests
{
    [Fact] public void Colours()
    {
        byte[] Fill(byte r, byte g, byte b) => Enumerable.Range(0, 64).SelectMany(_ => new[] { b, g, r, (byte)255 }).ToArray();
        var (a, b) = CoverColors.From(Fill(220, 40, 30));
        int R(string h) => Convert.ToInt32(h[1..3], 16); int G(string h) => Convert.ToInt32(h[3..5], 16);
        Assert.True(R(a) > 2 * G(a)); Assert.True(R(b) < R(a));
        var grey = CoverColors.From(Fill(120, 120, 120)).Item1; Assert.Equal(grey[1..3], grey[3..5]); Assert.Equal(grey[1..3], grey[5..7]);
    }
    [Fact] public void Meetings()
    {
        var ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:1\r\nDTSTART:20260504T020000Z\r\nDTEND:20260504T030000Z\r\nRRULE:FREQ=DAILY;COUNT=5\r\nSUMMARY:Họp nhóm\r\nDESCRIPTION:Vào https://meet.google.com/abc-defg-hij nhé\r\nEND:VEVENT\r\nBEGIN:VEVENT\r\nUID:2\r\nDTSTART;VALUE=DATE:20260505\r\nSUMMARY:Nghỉ lễ\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var at = new DateTime(2026, 5, 6, 2, 0, 0, DateTimeKind.Utc).ToLocalTime();
        var m = Assert.Single(CalendarFeed.Between(ics, at.AddMinutes(-30), at.AddMinutes(30)));
        Assert.Equal(("Họp nhóm", at, "https://meet.google.com/abc-defg-hij"), (m.Title, m.Start, m.Link));
    }
}
