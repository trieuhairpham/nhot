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

    /// <summary>The video and the list that a link to YouTube names, in any of the ways it is written; null when it is no such link.</summary>
    public static (string Video, string List)? Link(string text)
    {
        text = text.Trim(); if (text.Length == 0 || text.Any(char.IsWhiteSpace)) return null;
        if (!Uri.TryCreate(text.Contains("://") ? text : "https://" + text, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
        var host = Regex.Replace(u.Host.ToLowerInvariant(), @"^(www|m|music)\.", ""); if (host is not ("youtube.com" or "youtu.be" or "youtube-nocookie.com")) return null;
        string Asked(string k) => Regex.Match(u.Query, $@"[?&]{k}=([\w-]+)") is { Success: true } q ? q.Groups[1].Value : "";
        var path = Regex.Match(u.AbsolutePath, host == "youtu.be" ? @"^/([\w-]{11})(?:/|$)" : @"^/(?:shorts|live|embed|v)/([\w-]{11})(?:/|$)");
        var video = path.Success ? path.Groups[1].Value : Asked("v"); if (video.Length != 11) video = "";
        var list = Asked("list"); return video.Length + list.Length > 0 ? (video, list) : null;
    }

    /// <summary>What a link to YouTube plays: its list and where in it to begin, or only the one video.</summary>
    public async Task<(string Name, List<Track> Tracks, int At)> Follow(string video, string list, CancellationToken ct = default)
    {
        if (list is "WL" or "LL" or "LM") throw new FormatException("Danh sách này chỉ mình bạn xem được nên nhot không đọc được. Hãy dùng playlist công khai hoặc không công khai.");
        if (list.Length == 0) // the video stands first in the mix that YouTube makes of it
            return await Mix(video, "RD" + video, 1, ct) is var (_, one) && one.Find(t => t.Id == video) is { } it ? (it.Title, [it], 0) : ("", [], 0);
        string name; List<Track> tracks;
        if (list.StartsWith("RD") && !list.StartsWith("RDCLAK")) (name, tracks) = await Mix(video, list, 3, ct);
        else { var page = await Open("VL" + list, ct); (name, tracks) = (page.Title, page.Tracks); }
        return (name.Length > 0 ? name : "YouTube", tracks, Math.Max(0, tracks.FindIndex(t => t.Id == video)));
    }

    public async Task<About> About(string video, CancellationToken ct = default) => ParseAbout(await Post("next", new() { ["videoId"] = video }, ct));
    public async Task<Talk> Comments(string token, CancellationToken ct = default) => ParseComments(await Post("next", new() { ["continuation"] = token }, ct));

    public static About ParseAbout(JsonElement root)
    {
        JsonElement first = default, second = default; var talk = "";
        foreach (var (name, r) in Walk(Path(root, "contents", "twoColumnWatchNextResults", "results"), all: true))
            if (name == "videoPrimaryInfoRenderer") first = r;
            else if (name == "videoSecondaryInfoRenderer") second = r;
            else if (name == "itemSectionRenderer" && Str(r, "sectionIdentifier") == "comment-item-section") talk = Token(r);
        var owner = Path(second, "owner", "videoOwnerRenderer");
        return new(Text(Path(first, "viewCount", "videoViewCountRenderer", "viewCount")), Text(Path(first, "relativeDateText")) is { Length: > 0 } ago ? ago : Text(Path(first, "dateText")),
            Text(Path(owner, "subscriberCountText")), Picture(Path(owner, "thumbnail")), Str(Path(second, "attributedDescription"), "content")?.Trim() ?? "", talk);
    }

    /// <summary>The comments in the order of the page; what they say stands in another part of the answer.</summary>
    public static Talk ParseComments(JsonElement root)
    {
        var said = new Dictionary<string, JsonElement>(); var order = new List<(string Id, string More)>(); var count = ""; var next = "";
        foreach (var (name, v) in Walk(root, all: true))
            if (name == "commentEntityPayload" && Str(Path(v, "properties"), "commentId") is { } id) said[id] = v;
            else if (name == "commentsHeaderRenderer") count = Text(Path(v, "countText")).Replace("bình luận", "").Trim();
            else if (name == "continuationItems" && v.ValueKind == JsonValueKind.Array)
                foreach (var item in v.EnumerateArray())
                    if (Path(item, "continuationItemRenderer") is { ValueKind: JsonValueKind.Object } more) next = Token(more);
                    else if (Walk(item, all: true).Where(x => x.Item1 == "commentId").Select(x => x.Item2.GetString()).FirstOrDefault() is { } one) order.Add((one, Token(Path(item, "commentThreadRenderer", "replies"))));
        var list = new List<Comment>();
        foreach (var (id, more) in order.DistinctBy(x => x.Id))
            if (said.TryGetValue(id, out var c) && Str(Path(c, "properties", "content"), "content") is { Length: > 0 } text)
                list.Add(new(Str(Path(c, "author"), "displayName") ?? "", Str(Path(c, "author"), "avatarThumbnailUrl") ?? "", Str(Path(c, "properties"), "publishedTime") ?? "", text,
                    (Str(Path(c, "toolbar"), "likeCountNotliked") ?? "").Trim(), (Str(Path(c, "toolbar"), "replyCount") ?? "").Trim(), more));
        return new(count, list, next);
    }

    static string Token(JsonElement e) => Walk(e, all: true).Where(x => x.Item1 == "continuationCommand").Select(x => Str(x.Item2, "token")).FirstOrDefault(x => x != null) ?? "";

    /// <summary>A mix has no end and no page of its own: it comes some 25 videos at a time, beside the one that plays.</summary>
    async Task<(string Name, List<Track> Tracks)> Mix(string video, string list, int times, CancellationToken ct)
    {
        var name = ""; var tracks = new List<Track>();
        for (var i = 0; i < times; i++)
        {
            var ask = new Dictionary<string, object> { ["playlistId"] = list }; if (video.Length > 0) ask["videoId"] = video;
            JsonElement beside;
            try { var root = await Post("next", ask, ct); beside = Walk(root, all: true).Where(x => x.Item1 == "playlist" && Str(x.Item2, "title") != null).Select(x => x.Item2).FirstOrDefault(); }
            catch (HttpRequestException) when (tracks.Count > 0) { break; } // what there is will do
            if (beside.ValueKind != JsonValueKind.Object) break;
            if (name.Length == 0) name = Regex.Replace(Str(beside, "title") ?? "", @"^Danh sách kết hợp\s*[–-]\s*", "");
            var got = ParseTracks(beside).Where(t => tracks.All(x => x.Id != t.Id)).ToList(); if (got.Count == 0) break;
            tracks.AddRange(got); video = got[^1].Id;
        }
        return (name, tracks);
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
        return new(id, Title(r), Name(by), "", Still(id), Badges(r).Select(Fmt.Parse).FirstOrDefault(x => x > 0))
        {
            Info = string.Join(" · ", Lines(r).Where(x => x.Contains("lượt xem") || x.EndsWith("trước") || x.Contains(" view") || x.EndsWith(" ago"))),
            Face = Picture(Path(r, "metadata", "lockupMetadataViewModel", "image")),
        };
    }

    static Track? Video(JsonElement r)
    {
        if (Str(r, "videoId") is not { } id) return null;
        var by = Text(Path(r, "ownerText")); if (by.Length == 0) by = Text(Path(r, "shortBylineText")); if (by.Length == 0) by = Text(Path(r, "longBylineText"));
        return new(id, Text(Path(r, "title")), Name(by), "", Still(id), Fmt.Parse(Text(Path(r, "lengthText"))))
        {
            Info = string.Join(" · ", new[] { Text(Path(r, "shortViewCountText")), Text(Path(r, "publishedTimeText")) }.Where(x => x.Length > 0)),
            Face = Picture(Path(r, "channelThumbnailSupportedRenderers")),
        };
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
