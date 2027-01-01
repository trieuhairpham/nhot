using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nhot.Core;

/// <summary>Reads YouTube's public pages, signed out. Only text and the addresses of pictures:
/// the sound itself is played by YouTube's own page (see Player).</summary>
public partial class InnerTube(HttpClient http)
{
    const string Api = "https://youtubei.googleapis.com/youtubei/v1/";
    const string OnlyChannels = "EgIQAg==", OnlyPlaylists = "EgIQAw==", OnlyVideos = "EgIQAQ==", VideosTab = "EgZ2aWRlb3PyBgQKAjoA";

    async Task<JsonElement> Post(string method, Dictionary<string, object> body, CancellationToken ct)
    {
        body["context"] = new { client = new { clientName = "WEB", clientVersion = "2." + DateTime.UtcNow.AddDays(-7).ToString("yyyyMMdd") + ".01.00", hl = "vi", gl = "VN" } };
        using var r = await http.PostAsJsonAsync(Api + method + "?prettyPrint=false", body, ct);
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    Task<JsonElement> Ask(string query, string only, CancellationToken ct) => Post("search", new() { ["query"] = query, ["params"] = only }, ct);

    public async Task<List<Track>> Songs(string query, CancellationToken ct = default) =>
        query.Trim().Length == 0 ? [] : ParseTracks(await Ask(query, OnlyVideos, ct));

    public async Task<List<Collection>> Collections(string query, Kind kind, CancellationToken ct = default) =>
        query.Trim().Length == 0 ? [] : ParseCollections(await Ask(query, kind == Kind.Artist ? OnlyChannels : OnlyPlaylists, ct)).Where(c => c.Kind == kind).ToList();

    /// <summary>What YouTube would play after a video: the mix it makes of it.</summary>
    public async Task<List<Track>> Radio(string videoId, CancellationToken ct = default) =>
        ParseTracks(await Post("next", new() { ["videoId"] = videoId, ["playlistId"] = "RD" + videoId }, ct)).Where(t => t.Id != videoId).ToList();

    /// <summary>YouTube's own weekly chart: the 100 music videos most watched in Vietnam.</summary>
    public const string TopVideos = "VLPL4fGSI1pDJn4FPCRZtojwqQro5GPY6cuV";
    public async Task<List<Track>> Top(CancellationToken ct = default) =>
        // Video titles shout; the song's name is enough.
        ParseTracks(await Post("browse", new() { ["browseId"] = TopVideos }, ct)).Take(40)
            .Select(t => LyricsSource.CleanTitle(t.Title, t.Artist) is { Length: > 0 } n ? t with { Title = n } : t).ToList();

    /// <summary>YouTube's page about music, with its own playlists.</summary>
    public const string Music = "UC-9-kyTW8ZkZNDHQJ6FgpwQ";

    public async Task<Page> Open(string id, CancellationToken ct = default)
    {
        if (id.StartsWith("VLRD") && !id.StartsWith("VLRDCLAK")) // a mix has no page: it is the list beside a video
        {
            var mix = await Post("next", new() { ["playlistId"] = id[2..] }, ct);
            var songs = ParseTracks(mix);
            return new(Walk(mix, all: true).Where(x => x.Item1 == "playlist").Select(x => Str(x.Item2, "title")).FirstOrDefault(x => x != null) ?? "Danh sách kết hợp", "YouTube", songs.FirstOrDefault()?.Cover ?? "", songs, []);
        }
        var body = new Dictionary<string, object> { ["browseId"] = id };
        if (id.StartsWith("UC") && id != Music) body["params"] = VideosTab;
        var root = await Post("browse", body, ct);
        var page = ParsePage(root);
        // Long playlists arrive a hundred videos at a time.
        var token = Continuation(root);
        for (var i = 0; token != null && i < 20 && id.StartsWith("VL"); i++)
        {
            var more = await Post("browse", new() { ["continuation"] = token }, ct);
            var got = ParseTracks(more).Where(t => page.Tracks.All(x => x.Id != t.Id)).ToList();
            if (got.Count == 0) break;
            page.Tracks.AddRange(got);
            token = Continuation(more);
        }
        return page;
    }

    // ---------------------------------------------------------------- reading the answers

    /// <summary>Every video on a page that has a length. Live ones have none, and cannot be sought or mixed.</summary>
    public static List<Track> ParseTracks(JsonElement root)
    {
        var list = new List<Track>();
        var seen = new HashSet<string>();
        foreach (var (name, r) in Walk(root))
        {
            var t = name switch
            {
                "lockupViewModel" => Lockup(r),
                "videoRenderer" or "compactVideoRenderer" or "playlistVideoRenderer" or "playlistPanelVideoRenderer" or "gridVideoRenderer" => Video(r),
                _ => null,
            };
            if (t is { Duration: > 0, Title.Length: > 0 } && seen.Add(t.Id)) list.Add(t);
        }
        return list;
    }

    public static List<Collection> ParseCollections(JsonElement root)
    {
        var list = new List<Collection>();
        var seen = new HashSet<string>();
        foreach (var (name, r) in Walk(root))
        {
            Collection? c = null;
            if (name == "channelRenderer" && Str(r, "channelId") is { } ch)
                c = new(ch, Kind.Artist, Text(Path(r, "title")), Text(Path(r, "videoCountText")) is { Length: > 0 } fans ? fans : Text(Path(r, "subscriberCountText")), Picture(Path(r, "thumbnail")));
            else if (name == "playlistRenderer" && Str(r, "playlistId") is { } pl)
                c = new("VL" + pl, Kind.Playlist, Text(Path(r, "title")), Text(Path(r, "shortBylineText")), Picture(r));
            else if (name == "lockupViewModel" && Str(r, "contentId") is { } id && Str(r, "contentType") is "LOCKUP_CONTENT_TYPE_PLAYLIST" or "LOCKUP_CONTENT_TYPE_ALBUM" or "LOCKUP_CONTENT_TYPE_STATION")
                c = new("VL" + Str(r, "contentId"), Kind.Playlist, Title(r), string.Join(" · ", Lines(r).Where(x => !x.StartsWith("Xem ")).Take(1).Concat(Badges(r).Where(b => b.Any(char.IsDigit)).Take(1))), Picture(Path(r, "contentImage")));
            if (c is { Title.Length: > 0 } && seen.Add(c.Id)) list.Add(c);
        }
        return list;
    }

    public static Page ParsePage(JsonElement root)
    {
        var head = Path(root, "header", "pageHeaderRenderer");
        var info = Path(root, "metadata", "channelMetadataRenderer");
        var channel = info.ValueKind == JsonValueKind.Object;
        if (!channel) info = Path(root, "metadata", "playlistMetadataRenderer");
        var title = Str(info, "title") ?? Str(head, "pageTitle") ?? "";
        var tracks = ParseTracks(root).Select(t => t.Artist.Length > 0 ? t : t with { Artist = Name(title) }).ToList();
        var lines = Walk(head, all: true).Where(x => x.Item1 == "metadataParts" && x.Item2.ValueKind == JsonValueKind.Array)
            .SelectMany(x => x.Item2.EnumerateArray()).Select(Part).Where(x => x.Length > 0).ToList();
        var sub = channel ? lines.FirstOrDefault(x => x.Contains("đăng ký")) ?? "" : lines.FirstOrDefault()?.Replace("của ", "") ?? "";
        var cover = channel ? Picture(info) : tracks.FirstOrDefault()?.Cover ?? "";
        return new(title, sub, cover, tracks, ParseCollections(root));
    }

    static Track? Lockup(JsonElement r)
    {
        if (Str(r, "contentType") != "LOCKUP_CONTENT_TYPE_VIDEO" || Str(r, "contentId") is not { } id) return null;
        // On the page of a channel nobody is named, and the first line is how often it was seen.
        var by = Parts(r).Where(p => Walk(p, all: true).Any(x => x.Item1 == "browseId")).Select(Part).FirstOrDefault()
            ?? Lines(r).FirstOrDefault(x => !x.Contains("lượt xem") && !x.Contains("trước") && !x.Contains("người xem"))
            ?? Str(Path(r, "metadata", "lockupMetadataViewModel", "image", "decoratedAvatarViewModel"), "a11yLabel")?.Replace("Chuyển đến kênh ", "") ?? "";
        return new(id, Title(r), Name(by), "", Still(id), Badges(r).Select(Fmt.Parse).FirstOrDefault(x => x > 0));
    }

    static Track? Video(JsonElement r)
    {
        if (Str(r, "videoId") is not { } id) return null;
        var by = Text(Path(r, "ownerText")); if (by.Length == 0) by = Text(Path(r, "shortBylineText")); if (by.Length == 0) by = Text(Path(r, "longBylineText"));
        return new(id, Text(Path(r, "title")), Name(by), "", Still(id), Fmt.Parse(Text(Path(r, "lengthText"))));
    }

    /// <summary>The channel's name without what only channels have.</summary>
    public static string Name(string channel)
    {
        var n = Dress().Replace(channel, "").Trim();
        return n.Length > 0 ? n : channel.Trim();
    }
    [GeneratedRegex(@"\s+-\s+Topic(?=$|\s+và\s|,)|\s*(?<=\S)VEVO(?=$|\s+và\s|,)|\s+(?:Official(?:\s+(?:Channel|Music))?|Chính Thức)(?=$|\s+và\s|,)", RegexOptions.IgnoreCase)] private static partial Regex Dress();

    /// <summary>A picture every video has, without black bars.</summary>
    static string Still(string id) => $"https://i.ytimg.com/vi/{id}/mqdefault.jpg";

    static string Title(JsonElement lockup) => Str(Path(lockup, "metadata", "lockupMetadataViewModel", "title"), "content") ?? "";
    static IEnumerable<JsonElement> Parts(JsonElement lockup) =>
        Path(lockup, "metadata", "lockupMetadataViewModel", "metadata", "contentMetadataViewModel", "metadataRows") is { ValueKind: JsonValueKind.Array } rows
            ? rows.EnumerateArray().SelectMany(row => Path(row, "metadataParts") is { ValueKind: JsonValueKind.Array } p ? p.EnumerateArray().ToList() : []) : [];
    static IEnumerable<string> Lines(JsonElement lockup) => Parts(lockup).Select(Part).Where(x => x.Length > 0);
    static string Part(JsonElement p) => (Str(Path(p, "text"), "content") ?? Str(Path(p, "avatarStack", "avatarStackViewModel", "text"), "content") ?? "").Trim();
    static IEnumerable<string> Badges(JsonElement lockup) =>
        Walk(Path(lockup, "contentImage"), all: true).Where(x => x.Item1 == "thumbnailBadgeViewModel").Select(x => Str(x.Item2, "text") ?? "");

    /// <summary>Two ways of writing a text: in pieces, or as one.</summary>
    static string Text(JsonElement t) => Str(t, "simpleText") ?? (Path(t, "runs") is { ValueKind: JsonValueKind.Array } runs ? string.Concat(runs.EnumerateArray().Select(r => Str(r, "text"))) : "");

    static string Picture(JsonElement r)
    {
        foreach (var (name, v) in Walk(r, all: true))
            if (name is "thumbnails" or "sources" && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 && Str(v[v.GetArrayLength() - 1], "url") is { } url)
                return url.StartsWith("//") ? "https:" + url : url;
        return "";
    }

    static string? Continuation(JsonElement root)
    {
        foreach (var (name, v) in Walk(root, all: true))
            if (name == "continuationItemRenderer")
                foreach (var (n, c) in Walk(v, all: true)) if (n == "continuationCommand") return Str(c, "token");
        return null;
    }

    static JsonElement Path(JsonElement e, params string[] keys)
    {
        foreach (var k in keys)
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(k, out e)) return default;
        return e;
    }

    static string? Str(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static IEnumerable<(string, JsonElement)> Walk(JsonElement e, bool all = false)
    {
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject())
            {
                if (all || p.Name.EndsWith("Renderer") || p.Name == "lockupViewModel") yield return (p.Name, p.Value);
                foreach (var x in Walk(p.Value, all)) yield return x;
            }
        else if (e.ValueKind == JsonValueKind.Array)
            foreach (var i in e.EnumerateArray())
            foreach (var x in Walk(i, all)) yield return x;
    }
}
