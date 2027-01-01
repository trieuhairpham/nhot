using System.Net.Http.Json;
using System.Text.Json;

namespace Nhot.Core;

/// <summary>Reads YouTube Music's public catalogue, signed out. Only text and cover addresses:
/// the sound itself is played by YouTube Music's own page (see Player).</summary>
public class InnerTube(HttpClient http)
{
    const string Api = "https://youtubei.googleapis.com/youtubei/v1/";

    static readonly Dictionary<Kind, string> Filters = new()
    {
        [Kind.Song] = "EgWKAQIIAWoMEA4QChADEAQQCRAF",
        [Kind.Album] = "EgWKAQIYAWoMEA4QChADEAQQCRAF",
        [Kind.Artist] = "EgWKAQIgAWoMEA4QChADEAQQCRAF",
        [Kind.Playlist] = "EgeKAQQoAEABagwQDhAKEAMQBBAJEAU=",
    };

    async Task<JsonElement> Post(string method, Dictionary<string, object> body, CancellationToken ct)
    {
        body["context"] = new { client = new { clientName = "WEB_REMIX", clientVersion = "1." + DateTime.UtcNow.AddDays(-7).ToString("yyyyMMdd") + ".01.00", hl = "vi", gl = "VN" } };
        using var r = await http.PostAsJsonAsync(Api + method + "?prettyPrint=false", body, ct);
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    const int Few = 6;

    async Task<JsonElement> Ask(string query, Kind? kind, CancellationToken ct)
    {
        var body = new Dictionary<string, object> { ["query"] = query };
        if (kind is { } k) body["params"] = Filters[k];
        return await Post("search", body, ct);
    }

    /// <summary>A search filtered by kind sometimes comes back empty, or nearly, for things that do exist;
    /// the unfiltered one does not. So when there is little, what the other finds is added.</summary>
    public async Task<List<Track>> Songs(string query, CancellationToken ct = default)
    {
        if (query.Trim().Length == 0) return [];
        var got = ParseTracks(await Ask(query, Kind.Song, ct));
        if (got.Count < Few) got = got.Concat(ParseMixed(await Ask(query, null, ct))).DistinctBy(t => t.Id).ToList();
        return got;
    }

    public async Task<List<Collection>> Collections(string query, Kind kind, CancellationToken ct = default)
    {
        if (query.Trim().Length == 0) return [];
        var got = ParseCollections(await Ask(query, kind, ct)).Where(c => c.Kind == kind).ToList();
        if (got.Count >= Few) return got;
        var mixed = ParseCollections(await Ask(query, null, ct));
        got.AddRange(mixed.Where(c => c.Kind == kind));
        // Still little: the page of the artist searched for lists their albums and playlists.
        if (kind != Kind.Artist && got.DistinctBy(c => c.Id).Count() < Few && mixed.FirstOrDefault(c => c.Kind == Kind.Artist) is { } artist)
            got.AddRange((await Open(artist.Id, ct)).More.Where(c => c.Kind == kind));
        // The filtered search answers "nothing" at random: asked a few times more, it often does know.
        if (got.Count == 0)
            foreach (var again in await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Ask(query, kind, ct)))) got.AddRange(ParseCollections(again).Where(c => c.Kind == kind));
        return got.DistinctBy(c => c.Id).ToList();
    }

    /// <summary>What YouTube Music would play after a track.</summary>
    public async Task<List<Track>> Radio(string videoId, CancellationToken ct = default) =>
        ParseTracks(await Post("next", new() { ["videoId"] = videoId, ["playlistId"] = "RDAMVM" + videoId, ["isAudioOnly"] = true }, ct))
            .Where(t => t.Id != videoId).ToList();

    /// <summary>YouTube's own weekly chart: the 100 music videos most watched in Vietnam.</summary>
    public const string TopVideos = "VLPL4fGSI1pDJn4FPCRZtojwqQro5GPY6cuV";
    public async Task<List<Track>> Top(CancellationToken ct = default)
    {
        var got = ParseTracks(await Post("browse", new() { ["browseId"] = TopVideos }, ct));
        // Should that list ever move, the charts page says where to.
        if (got.Count == 0 && ParseCollections(await Post("browse", new() { ["browseId"] = "FEmusic_charts", ["formData"] = new { selectedValues = new[] { "VN" } } }, ct)).LastOrDefault(c => c.Kind == Kind.Playlist && c.Title.Contains("video") && c.Title.Contains("Việt Nam")) is { } list)
            got = ParseTracks(await Post("browse", new() { ["browseId"] = list.Id }, ct));
        // Video titles shout; the song's name is enough.
        return got.Take(40).Select(t => LyricsSource.CleanTitle(t.Title, t.Artist) is { Length: > 0 } n ? t with { Title = n } : t).ToList();
    }

    public async Task<Page> Open(string browseId, CancellationToken ct = default)
    {
        var root = await Post("browse", new() { ["browseId"] = browseId }, ct);
        var page = ParsePage(root);
        // Long playlists arrive a hundred tracks at a time.
        var token = Continuation(root);
        for (var i = 0; token != null && i < 20 && browseId.StartsWith("VL"); i++)
        {
            var more = await Post("browse", new() { ["continuation"] = token }, ct);
            var got = ParseTracks(more);
            if (got.Count == 0) break;
            page.Tracks.AddRange(got);
            token = Continuation(more);
        }
        return page;
    }

    // ---------------------------------------------------------------- reading the answers

    public static List<Track> ParseTracks(JsonElement root)
    {
        var list = new List<Track>();
        var seen = new HashSet<string>();
        foreach (var (name, r) in Walk(root))
        {
            var t = name switch
            {
                "musicResponsiveListItemRenderer" => RowTrack(r),
                "playlistPanelVideoRenderer" => PanelTrack(r),
                _ => null,
            };
            if (t != null && seen.Add(t.Id)) list.Add(t);
        }
        return list;
    }

    /// <summary>The songs, then the videos, of an unfiltered search. Rows say what they are in their second column, and those
    /// under the big card of an artist leave the name out.</summary>
    public static List<Track> ParseMixed(JsonElement root)
    {
        var got = new List<(Track Track, bool Song)>();
        var owner = Walk(root).Where(x => x.Item1 == "musicCardShelfRenderer")
            .Where(x => Runs(Path(x.Item2, "title")).Any(run => PageType(Path(run, "navigationEndpoint", "browseEndpoint")) == "MUSIC_PAGE_TYPE_ARTIST"))
            .Select(x => Text(Path(x.Item2, "title"))).FirstOrDefault() ?? "";
        foreach (var (name, r) in Walk(root))
        {
            if (name != "musicResponsiveListItemRenderer" || Columns(r) is not { Count: > 1 } cols) continue;
            var what = Runs(cols[1]).Select(x => Str(x, "text")).FirstOrDefault();
            if (what is not ("Bài hát" or "Video") || RowTrack(r) is not { } t || got.Any(g => g.Track.Id == t.Id)) continue;
            if (t.Artist.Length == 0) t = t with { Artist = owner };
            if (t.Artist.Length > 0) got.Add((t, what == "Bài hát"));
        }
        return got.OrderByDescending(g => g.Song).Select(g => g.Track).ToList();
    }

    public static List<Collection> ParseCollections(JsonElement root)
    {
        var list = new List<Collection>();
        var seen = new HashSet<string>();
        foreach (var (name, r) in Walk(root))
        {
            if (name == "musicCardShelfRenderer") // the best match of an unfiltered search
            {
                var to = Path(Runs(Path(r, "title")).FirstOrDefault(), "navigationEndpoint", "browseEndpoint");
                if (Str(to, "browseId") is { } top && KindOf(to, top) is { } k && seen.Add(top)) list.Add(new(top, k, Text(Path(r, "title")), Text(Path(r, "subtitle")), Thumb(r)));
                continue;
            }
            if (name is not ("musicResponsiveListItemRenderer" or "musicTwoRowItemRenderer")) continue;
            var browse = Path(r, "navigationEndpoint", "browseEndpoint");
            if (Str(browse, "browseId") is not { } id || KindOf(browse, id) is not { } kind) continue;
            string title, sub;
            if (name == "musicTwoRowItemRenderer") (title, sub) = (Text(Path(r, "title")), Text(Path(r, "subtitle")));
            else { var c = Columns(r); (title, sub) = (c.Count > 0 ? Text(c[0]) : "", c.Count > 1 ? Text(c[1]) : ""); }
            if (title.Length > 0 && seen.Add(id)) list.Add(new(id, kind, title, sub, Thumb(r)));
        }
        return list;
    }

    public static Page ParsePage(JsonElement root)
    {
        string title = "", sub = "", cover = "", by = "";
        foreach (var (name, r) in Walk(root))
        {
            if (name is not ("musicResponsiveHeaderRenderer" or "musicDetailHeaderRenderer" or "musicImmersiveHeaderRenderer" or "musicVisualHeaderRenderer")) continue;
            title = Text(Path(r, "title"));
            by = Text(Path(r, "straplineTextOne"));
            sub = by.Length > 0 ? by : Text(Path(r, "subtitle"));
            cover = Thumb(r);
            break;
        }
        var album = by.Length > 0;
        var tracks = ParseTracks(root).Select(t => t with
        {
            Artist = t.Artist.Length > 0 ? t.Artist : by,
            Cover = t.Cover.Length > 0 ? t.Cover : cover,
            Album = t.Album.Length > 0 || !album ? t.Album : title,
        }).ToList();
        return new(title, sub, cover, tracks, ParseCollections(root));
    }

    static Track? RowTrack(JsonElement r)
    {
        var id = Str(Path(r, "playlistItemData"), "videoId");
        if (id == null) return null;
        var cols = Columns(r);
        if (cols.Count == 0) return null;
        string artist = "", album = ""; double len = 0;
        foreach (var c in cols.Skip(1))
        foreach (var run in Runs(c))
        {
            var text = Str(run, "text") ?? "";
            var page = PageType(Path(run, "navigationEndpoint", "browseEndpoint"));
            if (page is "MUSIC_PAGE_TYPE_ARTIST" or "MUSIC_PAGE_TYPE_USER_CHANNEL") artist += (artist.Length > 0 ? ", " : "") + text;
            else if (page == "MUSIC_PAGE_TYPE_ALBUM") album = text;
            else if (Fmt.Parse(text) is > 0 and var s) len = s;
        }
        // An artist without a page of their own is plain text: the first thing in the second column.
        if (artist.Length == 0 && cols.Count > 1)
            artist = Runs(cols[1]).Select(x => Str(x, "text") ?? "").FirstOrDefault(x => x.Trim(' ', '•').Length > 0 && Fmt.Parse(x) == 0 && x is not ("Bài hát" or "Video")) ?? "";
        if (len == 0 && r.TryGetProperty("fixedColumns", out var fixedCols))
            foreach (var c in fixedCols.EnumerateArray())
                len = Math.Max(len, Fmt.Parse(Text(Path(c, "musicResponsiveListItemFixedColumnRenderer", "text"))));
        return new(id, Text(cols[0]), artist, album, Thumb(r), len);
    }

    static Track? PanelTrack(JsonElement r)
    {
        if (Str(r, "videoId") is not { } id) return null;
        var by = Text(Path(r, "shortBylineText"));
        return new(id, Text(Path(r, "title")), by, "", Thumb(r), Fmt.Parse(Text(Path(r, "lengthText"))));
    }

    static Kind? KindOf(JsonElement browse, string id) => PageType(browse) switch
    {
        "MUSIC_PAGE_TYPE_ALBUM" => Kind.Album,
        "MUSIC_PAGE_TYPE_ARTIST" => Kind.Artist,
        "MUSIC_PAGE_TYPE_PLAYLIST" => Kind.Playlist,
        _ => id.StartsWith("VL") ? Kind.Playlist : null,
    };

    static string? PageType(JsonElement browse) =>
        Str(Path(browse, "browseEndpointContextSupportedConfigs", "browseEndpointContextMusicConfig"), "pageType");

    static List<JsonElement> Columns(JsonElement r) => r.TryGetProperty("flexColumns", out var f)
        ? f.EnumerateArray().Select(c => Path(c, "musicResponsiveListItemFlexColumnRenderer", "text")).ToList() : [];

    static IEnumerable<JsonElement> Runs(JsonElement text) =>
        text.ValueKind == JsonValueKind.Object && text.TryGetProperty("runs", out var r) ? r.EnumerateArray() : [];

    static string Text(JsonElement text) => string.Concat(Runs(text).Select(r => Str(r, "text")));

    static string Thumb(JsonElement r)
    {
        foreach (var (name, v) in Walk(r, all: true))
            if (name == "thumbnails" && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0)
                return Sized(Str(v[v.GetArrayLength() - 1], "url") ?? "", 544);
        return "";
    }

    /// <summary>Google's image addresses carry the size asked for.</summary>
    public static string Sized(string url, int px)
    {
        var i = url.LastIndexOf("=w", StringComparison.Ordinal);
        return i > 0 && url.Contains("googleusercontent.com") ? $"{url[..i]}=w{px}-h{px}-l90-rj" : url;
    }

    static string? Continuation(JsonElement root)
    {
        foreach (var (name, v) in Walk(root, all: true))
        {
            if (name == "continuationItemRenderer")
                foreach (var (n, c) in Walk(v, all: true)) if (n == "continuationCommand") return Str(c, "token");
            if (name == "nextContinuationData") return Str(v, "continuation");
        }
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
                if (all || p.Name.EndsWith("Renderer")) yield return (p.Name, p.Value);
                foreach (var x in Walk(p.Value, all)) yield return x;
            }
        else if (e.ValueKind == JsonValueKind.Array)
            foreach (var i in e.EnumerateArray())
            foreach (var x in Walk(i, all)) yield return x;
    }
}
