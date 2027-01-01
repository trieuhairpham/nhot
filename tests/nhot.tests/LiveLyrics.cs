using Nhot.Core;
using Xunit;
using Xunit.Abstractions;

/// <summary>Against the real lyrics service, with NHOT_LIVE=1 only.</summary>
public class LiveLyrics(ITestOutputHelper log)
{
    public static (string Title, string Artist, double Length)[] Songs = [
        ("SUPERCAR", "Sơn Tùng M-TP", 0), ("Muộn Rồi Mà Sao Còn", "Sơn Tùng M-TP", 276), ("Nấu Ăn Cho Em (feat. PiaLinh)", "Đen", 0), ("Bắc Bling (Bắc Ninh)", "Hòa Minzy, Xuân Hinh, MASEW & TUAN CRY", 0),
        ("Vạn Sự Như Ý", "Trúc Nhân", 0), ("Từng Quen", "Wren Evans và itsnk", 0), ("Nàng Thơ", "Hoàng Dũng", 0), ("Mất Kết Nối", "Dương Domic", 0), ("Die With A Smile", "Lady Gaga và Bruno Mars", 252),
        // as a browser names them
        ("SƠN TÙNG M-TP | MUỘN RỒI MÀ SAO CÒN | OFFICIAL MUSIC VIDEO", "Sơn Tùng M-TP Official", 0), ("VẠN SỰ NHƯ Ý | TRÚC NHÂN | OFFICIAL MUSIC VIDEO", "Trúc Nhân Official", 0),
        ("Hoàng Thùy Linh - See Tình | Official Music Video", "Hoàng Thùy Linh Official", 0), ("Đen - Nấu ăn cho em ft. PiaLinh (M/V)", "Đen Vâu Official", 0), ("HOÀ MINZY ft NS XUÂN HINH x MASEW x TUẤN CRY | BẮC BLING (BẮC NINH) | OFFICIAL MV", "Hoà Minzy", 0),
        ("MONO - 'Waiting For You' (Album 22 - Track No.10)", "MONO Official", 0), ("Phép Màu (Đàn Cá Gỗ OST) - Mounter x MAYDAYs, Minh Tốc | Official MV", "MAYDAYs Official", 0), ("Hoàng Dũng - Nàng Thơ (Official MV)", "Hoàng Dũng", 0), ("Em Xinh", "MONO", 0), ("Ngày Này Người Con Gái Này", "Vũ Cát Tường", 0), ("Shape of You", "Ed Sheeran", 234)];

    [Fact] public async Task Finds_real_songs()
    {
        if (Environment.GetEnvironmentVariable("NHOT_LIVE") != "1") return;
        using var http = new HttpClient(); http.DefaultRequestHeaders.UserAgent.ParseAdd("nhot/1.0");
        var src = new LyricsSource(http); var missed = 0;
        foreach (var (t, a, d) in Songs)
        {
            var l = await src.Find(t, a, d); if (l == null) missed++;
            log.WriteLine($"{(l == null ? "---" : l.Lines.Count.ToString())}  {t} [{LyricsSource.CleanTitle(t, a)}]  {l?.Lines.FirstOrDefault(x => x.Text.Length > 8)?.Text} / {l?.Lines.ElementAtOrDefault(l.Lines.Count / 2)?.Text}");
        }
        Assert.Equal(0, missed);
    }
}
