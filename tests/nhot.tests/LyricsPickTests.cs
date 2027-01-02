using System.Net;
using System.Text;
using System.Text.Json;
using Nhot.Core;
using Xunit;

/// <summary>Which of the songs the service offers is taken. Another song's words are worse than none.</summary>
public class LyricsPickTests
{
    sealed class Shelf((string Track, string Artist, double Length)[] songs, int[]? begins = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(JsonSerializer.Serialize(songs.Select((s, i) => new { trackName = s.Track, artistName = s.Artist, duration = s.Length, syncedLyrics = $"[00:{(begins != null ? begins[i] : 10):00}.00] {i}" })), Encoding.UTF8, "application/json") });
    }
    static async Task<string> Take(string title, string artist, double length, params (string, string, double)[] songs) =>
        (await new LyricsSource(new HttpClient(new Shelf(songs))).Find(title, artist, length))?.Lines[0].Text ?? "";

    static readonly (string, string, double)[] Original = [("Nghe Như Tình Yêu", "HIEUTHUHAI", 193)];

    [Theory]
    [InlineData("RPT MCK", 0)] [InlineData("RPT MCK", 193)] [InlineData("HIEUTHUHAI", 193)]
    public async Task A_remix_does_not_get_the_words_of_the_original(string channel, double length) =>
        Assert.Equal("", await Take("Nghe như tình yêu - MCK remixx prod. By Kewtiie", channel, length, Original));
    [Fact] public async Task The_original_keeps_its_words() => Assert.Equal("0", await Take("Nghe Như Tình Yêu", "HIEUTHUHAI", 193, Original));
    [Fact] public async Task The_original_does_not_get_a_remix() => Assert.Equal("1", await Take("Nghe Như Tình Yêu", "HIEUTHUHAI", 193, ("Nghe Như Tình Yêu (Remix)", "HIEUTHUHAI", 193), Original[0]));
    [Fact] public async Task A_remix_gets_its_own() => Assert.Equal("1", await Take("Nghe như tình yêu (MCK Remix)", "RPT MCK", 200, Original[0], ("Nghe Như Tình Yêu (Remix)", "RPT MCK", 200)));
    [Fact] public async Task Another_singer_is_another_song() => Assert.Equal("", await Take("Em Xinh", "MONO", 180, ("Em Xinh", "Ai Đó", 180)));
    [Fact] public async Task Of_several_timings_it_takes_the_one_most_agree_on()
    {
        var song = ("Em Của Ngày Hôm Qua", "Sơn Tùng M-TP", 226.0);
        var l = await new LyricsSource(new HttpClient(new Shelf([song, song, song, ("Em Của Ngày Hôm Qua", "Sơn Tùng M-TP", 264)], [17, 4, 4, 6]))).Find(song.Item1, song.Item2, 226);
        Assert.Equal(4, l!.Lines[0].Start);
    }
    [Fact] public async Task A_video_with_a_long_opening_gets_none() => Assert.Equal("", await Take("See Tình", "Hoàng Thùy Linh", 191, ("See Tình", "Hoàng Thùy Linh", 185)));
    [Fact] public async Task Another_length_is_another_recording() => Assert.Equal("", await Take("See Tình", "Hoàng Thùy Linh", 185, ("See Tình", "Hoàng Thùy Linh", 210)));
    [Fact] public async Task A_longer_title_is_another_song() => Assert.Equal("", await Take("Yêu", "Khắc Việt", 0, ("Yêu Lại Từ Đầu", "Khắc Việt", 250)));
}
