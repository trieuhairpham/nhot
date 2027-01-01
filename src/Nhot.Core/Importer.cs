using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nhot.Core;

/// <summary>Brings a playlist over from a public link, or from a pasted list with one "Artist - Title" a line.</summary>
public class Importer(HttpClient http, InnerTube tube)
{
    public record Entry(string Title, string Artist, double Duration);

    public async Task<Playlist> Import(string input, IProgress<(int Done, int Of)>? progress = null, CancellationToken ct = default)
    {
        input = input.Trim();
        if (Regex.Match(input, @"(?:music\.)?youtube\.com/.*[?&]list=([\w-]+)") is { Success: true } yt)
        {
            var id = yt.Groups[1].Value;
            var page = await tube.Open(id.StartsWith("VL") ? id : "VL" + id, ct);
            return new() { Name = page.Title.Length > 0 ? page.Title : "YouTube Music", Tracks = page.Tracks };
        }
        string name; List<Entry> entries;
        if (Regex.Match(input, @"open\.spotify\.com/(?:intl-\w+/)?(playlist|album)/(\w+)") is { Success: true } sp)
            (name, entries) = ParseSpotify(await http.GetStringAsync($"https://open.spotify.com/embed/{sp.Groups[1].Value}/{sp.Groups[2].Value}", ct));
        else if (Regex.Match(input, @"deezer\.com/(?:\w+/)?(playlist|album)/(\d+)") is { Success: true } dz)
            (name, entries) = ParseDeezer(await http.GetStringAsync($"https://api.deezer.com/{dz.Groups[1].Value}/{dz.Groups[2].Value}", ct));
        else if (input.Contains("music.apple.com/"))
            (name, entries) = ParseApple(await http.GetStringAsync(input, ct));
        else if (input.Contains("nhaccuatui.com/"))
            (name, entries) = ParseJsonLd(await http.GetStringAsync(input, ct));
        else if (input.StartsWith("http")) throw new FormatException("Nhot chưa đọc được link này. Hãy dán danh sách dạng “Ca sĩ - Tên bài”, mỗi dòng một bài.");
        else (name, entries) = ("Playlist mới", ParseText(input));
        if (entries.Count == 0) throw new FormatException("Không thấy bài nào. Playlist có đang để công khai không?");

        // Find each song in YouTube Music, four at a time, keeping their order.
        var found = new Track?[entries.Count];
        var done = 0;
        await Parallel.ForAsync(0, entries.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (i, c) =>
        {
            try { found[i] = Best(entries[i], await tube.Songs($"{entries[i].Title} {entries[i].Artist}", c)); }
            catch (HttpRequestException) { }
            progress?.Report((Interlocked.Increment(ref done), entries.Count));
        });
        return new() { Name = name, Tracks = found.OfType<Track>().ToList() };
    }

    public static Track? Best(Entry e, List<Track> hits) => hits.Take(6)
        .OrderBy(t => e.Duration > 0 && t.Duration > 0 && Math.Abs(t.Duration - e.Duration) > 5 ? 1 : 0).FirstOrDefault();

    public static List<Entry> ParseText(string text) => text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l =>
    {
        var p = Regex.Split(l, @"\s[-–—]\s", RegexOptions.None, TimeSpan.FromSeconds(1));
        return p.Length > 1 ? new Entry(p[1].Trim(), p[0].Trim(), 0) : new Entry(l, "", 0);
    }).ToList();

    public static (string, List<Entry>) ParseSpotify(string html)
    {
        var m = Regex.Match(html, @"<script id=""__NEXT_DATA__""[^>]*>(.*?)</script>", RegexOptions.Singleline);
        if (!m.Success) return ("", []);
        using var doc = JsonDocument.Parse(m.Groups[1].Value);
        foreach (var o in Objects(doc.RootElement))
            if (o.TryGetProperty("trackList", out var list) && list.ValueKind == JsonValueKind.Array)
                return (Get(o, "name") is { Length: > 0 } n ? n : Get(o, "title"), list.EnumerateArray().Select(t =>
                    new Entry(Get(t, "title"), Get(t, "subtitle").Replace('\u00a0', ' '), t.TryGetProperty("duration", out var d) && d.TryGetDouble(out var ms) ? ms / 1000 : 0))
                    .Where(t => t.Title.Length > 0).ToList());
        return ("", []);
    }

    public static (string, List<Entry>) ParseDeezer(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (!r.TryGetProperty("tracks", out var t) || !t.TryGetProperty("data", out var data)) return ("", []);
        return (Get(r, "title"), data.EnumerateArray().Select(x => new Entry(Get(x, "title"),
            x.TryGetProperty("artist", out var a) ? Get(a, "name") : "", x.TryGetProperty("duration", out var d) && d.TryGetDouble(out var s) ? s : 0)).ToList());
    }

    public static (string, List<Entry>) ParseApple(string html)
    {
        var m = Regex.Match(html, @"<script[^>]*id=""?serialized-server-data""?[^>]*>(.*?)</script>", RegexOptions.Singleline);
        if (!m.Success) return ParseJsonLd(html);
        using var doc = JsonDocument.Parse(m.Groups[1].Value);
        var entries = new List<Entry>();
        foreach (var o in Objects(doc.RootElement))
            if (o.TryGetProperty("artistName", out var a) && a.ValueKind == JsonValueKind.String && Get(o, "title").Length > 0 && o.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number)
                entries.Add(new(Get(o, "title"), a.GetString()!, d.GetDouble() / 1000));
        return entries.Count > 0 ? (PageTitle(html), entries) : ParseJsonLd(html);
    }

    /// <summary>The schema.org description many music pages carry for search engines.</summary>
    public static (string, List<Entry>) ParseJsonLd(string html)
    {
        foreach (Match m in Regex.Matches(html, @"<script[^>]*application/ld\+json[^>]*>(.*?)</script>", RegexOptions.Singleline))
        {
            try
            {
                using var doc = JsonDocument.Parse(m.Groups[1].Value);
                var list = Objects(doc.RootElement).Where(o => Get(o, "@type") == "MusicRecording" && Get(o, "name").Length > 0)
                    .Select(o => new Entry(Get(o, "name"), o.TryGetProperty("byArtist", out var a) ? Objects(a).Select(x => Get(x, "name")).FirstOrDefault(n => n.Length > 0) ?? "" : "", 0)).ToList();
                if (list.Count > 0) return (PageTitle(html), list);
            }
            catch (JsonException) { }
        }
        return ("", []);
    }

    static string PageTitle(string html) => System.Net.WebUtility.HtmlDecode(Regex.Match(html, @"<meta[^>]*property=""og:title""[^>]*content=""([^""]*)""").Groups[1].Value) is { Length: > 0 } t ? t : "Playlist mới";

    static string Get(JsonElement o, string k) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    static IEnumerable<JsonElement> Objects(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Object) { yield return e; foreach (var p in e.EnumerateObject()) foreach (var x in Objects(p.Value)) yield return x; }
        else if (e.ValueKind == JsonValueKind.Array) foreach (var i in e.EnumerateArray()) foreach (var x in Objects(i)) yield return x;
    }
}
