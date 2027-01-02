using System.Globalization;
using System.Text;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Nhot.Core;

/// <summary>A piece of a line, sung from Start to End. At is where it begins in the line's text.</summary>
public record Word(int At, int Length, double Start, double End);

public record LyricLine(double Start, double End, string Text, List<Word> Words)
{
    /// <summary>How many characters have been sung at a moment; the fraction is inside a character.</summary>
    public double Sung(double t)
    {
        if (t <= Start) return 0;
        double done = 0;
        foreach (var w in Words)
        {
            if (t >= w.End) { done = w.At + w.Length; continue; }
            if (t > w.Start) done = w.At + w.Length * (t - w.Start) / Math.Max(0.01, w.End - w.Start);
            break;
        }
        return Math.Min(done, Text.Length);
    }
}

public partial class Lyrics(List<LyricLine> lines)
{
    public List<LyricLine> Lines => lines;

    /// <summary>The line being sung, or -1 before the first one.</summary>
    public int IndexAt(double t)
    {
        int lo = 0, hi = lines.Count - 1, at = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (lines[mid].Start <= t) { at = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return at;
    }

    [GeneratedRegex(@"\[(\d+):(\d{1,2}(?:[.:]\d{1,3})?)\]")] private static partial Regex Stamp();
    [GeneratedRegex(@"<(\d+):(\d{1,2}(?:[.:]\d{1,3})?)>")] private static partial Regex WordStamp();
    [GeneratedRegex(@"\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase)] private static partial Regex OffsetTag();

    static double Secs(Match m) => int.Parse(m.Groups[1].Value) * 60 + double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);

    /// <summary>Reads LRC, with word stamps when it has them. Otherwise the words share out the line by length.</summary>
    public static Lyrics? Parse(string lrc, double duration = 0)
    {
        var shift = OffsetTag().Match(lrc) is { Success: true } o ? int.Parse(o.Groups[1].Value) / 1000.0 : 0;
        var raw = new List<(double Start, string Text)>();
        foreach (var l in lrc.Split('\n'))
        {
            var stamps = Stamp().Matches(l);
            if (stamps.Count == 0) continue;
            var text = Stamp().Replace(l, "").Trim();
            foreach (Match m in stamps) raw.Add((Math.Max(0, Secs(m) - shift), text));
        }
        if (raw.Count == 0) return null;
        raw = raw.OrderBy(r => r.Start).ToList();
        var lines = new List<LyricLine>();
        for (var i = 0; i < raw.Count; i++)
        {
            var (start, text) = raw[i];
            var next = i + 1 < raw.Count ? raw[i + 1].Start : duration > start ? duration : start + 6;
            lines.Add(text.Contains('<') && WordStamp().IsMatch(text) ? Stamped(start, next, text, shift) : Shared(start, next, text));
        }
        return lines.Any(l => l.Text.Length > 0) ? new(lines) : null;
    }

    static LyricLine Stamped(double start, double next, string text, double shift)
    {
        var words = new List<Word>();
        var clean = "";
        var ms = WordStamp().Matches(text);
        for (var i = 0; i < ms.Count; i++)
        {
            var from = ms[i].Index + ms[i].Length;
            var piece = text[from..(i + 1 < ms.Count ? ms[i + 1].Index : text.Length)];
            var s = Secs(ms[i]) - shift;
            var e = i + 1 < ms.Count ? Secs(ms[i + 1]) - shift : next;
            if (clean.Length == 0) piece = piece.TrimStart();
            if (piece.Trim().Length > 0) words.Add(new(clean.Length, piece.Length, s, Math.Max(s, e)));
            clean += piece;
        }
        return new(start, next, clean.TrimEnd(), words);
    }

    static LyricLine Shared(double start, double next, string text)
    {
        var words = new List<Word>();
        // Singers rarely hold a line until the next one starts: allow about 0.11 s a letter, 0.9 s at least.
        var sung = Math.Min(Math.Max(0.1, (next - start) * 0.94), Math.Max(0.9, text.Length * 0.11 + 0.6));
        // A short word still takes a beat, so every word weighs its letters and a little more.
        var parts = Regex.Matches(text, @"\S+");
        double total = parts.Sum(p => p.Length + 2.0), t = start;
        foreach (Match p in parts)
        {
            var d = sung * (p.Length + 2.0) / total;
            words.Add(new(p.Index, p.Length, t, t + d));
            t += d;
        }
        return new(start, next, text, words);
    }
}

public partial class LyricsSource(HttpClient http)
{
    record Hit([property: JsonPropertyName("syncedLyrics")] string? Synced, [property: JsonPropertyName("duration")] double? Duration,
               [property: JsonPropertyName("trackName")] string? Track, [property: JsonPropertyName("artistName")] string? Artist);

    readonly Dictionary<string, List<Hit>> cache = [];

    /// <summary>Throws when the service cannot be reached, so that the caller can try again; null means it has no such song.</summary>
    public async Task<Lyrics?> Find(string title, string artist, double duration, CancellationToken ct = default)
    {
        var key = title + "\n" + artist;
        var names = Titles(title, artist); var singers = Singers(artist); var whole = Fold(title);
        if (names.Count == 0) return null;
        // Somebody else's words are worse than none: the title, the singer and the length all have to agree.
        var made = Kinds(title);
        double Off(Hit h) => duration > 0 && h.Duration > 0 ? Math.Abs(h.Duration.Value - duration) : 0;
        bool Exact(Hit h) { var t = Fold(BracketsOut(h.Track ?? "")); return t.Length > 0 && names.Any(n => t == Fold(n) || t == Fold(BracketsOut(n))); }
        // "Nấu ăn cho em đi" is another song than "Nấu ăn cho em": what one title has more may only be little beside the rest, or the singer's name.
        bool Near(Hit h)
        {
            var t = Fold(BracketsOut(h.Track ?? "")); foreach (var a in Singers(h.Artist ?? "").Concat(singers)) if (t != a) t = Regex.Replace((" " + t + " ").Replace(" " + a + " ", " ").Trim(), " +", " ");
            return t.Length > 3 && names.Select(n => Fold(BracketsOut(n))).Any(f => t == f || (Within(t, f) || Within(f, t)) && Math.Min(t.Length, f.Length) >= 0.7 * Math.Max(t.Length, f.Length));
        }
        static double Begins(Hit h) => Lyrics.Parse(h.Synced!)?.Lines.FirstOrDefault(l => l.Text.Length > 0)?.Start ?? 0;
        static bool One(string a, string b) => a == b || b.Length > 2 && Within(a, b) || a.Length > 2 && Within(b, a);
        bool Theirs(Hit h) => Singers(h.Artist ?? "").Any(a => singers.Any(b => One(a, b)) || a.Length > 2 && Within(whole, a));
        Hit? Pick(List<Hit> from)
        {
            var good = from.Where(h => h.Synced?.Length > 0 && Kinds(h.Track ?? "").SetEquals(made)).ToList();
            return Agreed(good.Where(h => Theirs(h) && Exact(h) && Off(h) < 3)) ?? Agreed(good.Where(h => Theirs(h) && Near(h) && Off(h) < 3))
                // Nobody is named, or only the channel that put it up: then it takes a title that few songs share, to the second.
                ?? good.Where(h => duration > 0 && h.Duration > 0 && Exact(h) && Off(h) < 1.5 && Fold(BracketsOut(h.Track!)).Split(' ').Length >= 3).MinBy(Off);
            // Several people timed the same recording, and some of them badly: the one in the middle is right more often than the first.
            Hit? Agreed(IEnumerable<Hit> those)
            {
                var all = those.ToList(); if (duration <= 0 || all.Count < 3) return all.MinBy(Off);
                var least = all.Min(Off); var close = all.Where(h => Off(h) <= least + 1).OrderBy(Begins).ToList();
                return close.Count < 3 ? close.MinBy(Off) : close[close.Count / 2];
            }
        }
        if (!cache.TryGetValue(key, out var hits))
        {
            hits = [];
            var by = singers.Count > 0 ? CleanArtist(artist) : "";
            var asks = names.SelectMany(n => new[] { by.Length > 0 ? "q=" + Uri.EscapeDataString(n + " " + by) : "", "track_name=" + Uri.EscapeDataString(n) }).Where(a => a.Length > 0);
            foreach (var ask in asks)
            {
                hits.AddRange(await http.GetFromJsonAsync<List<Hit>>("https://lrclib.net/api/search?" + ask, ct) ?? []);
                if (Pick(hits) != null) break;
            }
            cache[key] = hits;
        }
        return Pick(hits) is { } best ? Lyrics.Parse(best.Synced!, duration > 0 ? duration : best.Duration ?? 0) : null;
    }

    [GeneratedRegex(@"[\(\[【][^\)\]】]*\b(official|mv|m/v|video|audio|lyrics?|visualizer|live|remaster(ed)?|4k|hd|prod|feat|ft)\b[^\)\]】]*[\)\]】]", RegexOptions.IgnoreCase)]
    private static partial Regex Noise();
    [GeneratedRegex(@"\b(official\s*(music\s*)?(video|mv|audio|lyrics?\s*video)?|m/v|lyrics?\s*video)(?!\w).*$|\s(ft\.?|feat\.?)\s.*$", RegexOptions.IgnoreCase)]
    private static partial Regex Tail();
    [GeneratedRegex(@"[\(\[【][^\)\]】]*[\)\]】]")] private static partial Regex Brackets();

    static string BracketsOut(string t) => Brackets().Replace(t, " ").Trim() is { Length: > 0 } o ? o : t;

    /// <summary>Lower case, no accents, single spaces: "Hoà" and "HÒA" are one name.</summary>
    static string Fold(string s)
    {
        var b = new StringBuilder();
        foreach (var c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var l = char.ToLowerInvariant(c);
            b.Append(l == 'đ' ? 'd' : char.IsLetterOrDigit(l) ? l : ' ');
        }
        return Regex.Replace(b.ToString(), " +", " ").Trim();
    }
    /// <summary>What was made of the song. A remix has other words at other times than the original.</summary>
    static HashSet<string> Kinds(string title)
    {
        var f = Fold(title).Replace("sped up", "spedup").Replace("speed up", "spedup").Replace("remixx", "remix").Replace("lo fi", "lofi").Split(' ');
        return f.Where(w => w is "remix" or "spedup" or "slowed" or "nightcore" or "lofi" or "acoustic" or "karaoke" or "mashup" or "cover" or "live").ToHashSet();
    }
    static bool Within(string whole, string part) => part.Length > 0 && (" " + whole + " ").Contains(" " + part + " ");
    static List<string> Singers(string artist) => Between().Split(artist).Select(a => Fold(Bare(a))).Where(a => a.Length > 0).Distinct().ToList();

    /// <summary>What the song may be called, likeliest first. A browser tab's title names far more than the song.</summary>
    static List<string> Titles(string title, string artist)
    {
        var singers = Singers(artist);
        var parts = Regex.Split(Noise().Replace(title, " "), @"\s*[|｜]\s*|\s[-–—]\s(?![^(\[]*[)\]])").Select(p => Tail().Replace(" " + p, "").Trim(Edge)).Where(p => Fold(p).Length > 0 && !Regex.IsMatch(Fold(p), "^(official|mv|music video|audio|lyrics?)( |$)")).ToList();
        bool Singer(string p) { var f = Fold(p); return singers.Any(s => Within(f, s) || f.Length > 2 && Within(s, f)); }
        var rest = parts.Where(p => !Singer(p)).ToList();
        if (rest.Count == 0) rest = parts.Take(1).ToList();
        return rest.Take(2).SelectMany(p => new[] { p, BracketsOut(p).Trim(Edge) }).Concat(rest.Count == 0 ? [title.Trim()] : []).Where(p => p.Length > 0).Distinct().ToList();
    }
    static readonly char[] Edge = [' ', '-', '–', '—', '|', '"', '“', '”', '\'', '‘', '’'];

    public static string CleanTitle(string title, string artist = "") => Titles(title, artist).FirstOrDefault() ?? "";

    [GeneratedRegex(@"\s*(?:,|&|;|\s/+\s|\sx\s|\svà\s|\sft\.?\s|\sfeat\.?\s)\s*", RegexOptions.IgnoreCase)] private static partial Regex Between();
    static string Bare(string a) => Regex.Replace(a, @"\s*(-\s*Topic|Official|VEVO)$", "", RegexOptions.IgnoreCase).Trim();
    public static string CleanArtist(string artist) => Bare(Between().Split(artist)[0]);
}
