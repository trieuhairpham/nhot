using System.Text.RegularExpressions;

namespace Nhot.Core;

/// <summary>A website that plays something without saying what: only the title of its page is known. It gets the logo of the site, and the title without what the site adds to it.</summary>
public static partial class Sites
{
    // The longer name stands before the shorter one that it begins with.
    static readonly (string Name, string File)[] All =
    [
        ("YouTube Music", "youtubemusic"), ("YouTube", "youtube"), ("Instagram", "instagram"), ("Facebook Watch", "facebook"), ("Facebook", "facebook"), ("Messenger", "messenger"), ("Threads", "threads"), ("TikTok", "tiktok"),
        ("Twitter", "x"), ("X", "x"), ("Netflix", "netflix"), ("Twitch", "twitch"), ("Reddit", "reddit"), ("Telegram", "telegram"), ("Discord", "discord"), ("Zalo", "zalo"), ("Vimeo", "vimeo"), ("Dailymotion", "dailymotion"), ("bilibili", "bilibili"), ("Pinterest", "pinterest"), ("SoundCloud", "soundcloud"),
    ];
    static readonly HashSet<string> Browsers = ["Edge", "Chrome", "Firefox", "Cốc Cốc", "Brave", "Opera", "Vivaldi"];
    static readonly Dictionary<string, string> covers = [];

    /// <summary>"(3) Facebook": how many messages wait there.</summary>
    [GeneratedRegex(@"^\(\d{1,4}\+?\)\s*")] private static partial Regex Count();
    /// <summary>Name on Instagram: "words"</summary>
    [GeneratedRegex("^(?<who>.+?) (?:on|trên) (?<site>[^:\"“]+?): [\"“](?<what>.+?)[\"”]?$", RegexOptions.Singleline)] private static partial Regex Says();

    public static Outside Dress(Outside o)
    {
        if (o.Cover.Length > 0 || !Browsers.Contains(o.App)) return o;
        var title = Count().Replace(o.Title.Trim(), ""); var artist = o.Artist.Trim();
        // Some browsers give the address of the page where the singer would stand.
        var host = Regex.IsMatch(artist, @"^(https?://)?([\w-]+\.)+[a-z]{2,}/?$", RegexOptions.IgnoreCase) ? artist : "";
        foreach (var (name, file) in All)
        {
            var (found, who, what) = Cut(title, name);
            if (!found && !(host.Length > 0 && Regex.IsMatch(host, $@"(^|[./]){Regex.Escape(file)}\.(com|tv|net|me|vn|org)", RegexOptions.IgnoreCase))) continue;
            return o with { Title = what.Length > 0 ? what : name, Artist = host.Length > 0 || artist.Length == 0 ? who.Length > 0 ? who : what.Length > 0 && what != name ? name : "" : artist, Cover = Logo(file) };
        }
        return o;
    }

    static (bool, string Who, string What) Cut(string title, string site)
    {
        if (title.Equals(site, StringComparison.OrdinalIgnoreCase)) return (true, "", "");
        // Before the site's own tail: "… • Instagram reel", "… | Facebook", "… / X". One letter proves little, so X needs its stroke.
        var tail = site == "X" ? @"\s/\sX$" : $@"\s*(?:[•|·/]|\s[-–—])\s*{Regex.Escape(site)}(?:\s[\w\s]{{1,30}})?$";
        var rest = Regex.Replace(title, tail, "", RegexOptions.IgnoreCase); var cut = rest.Length < title.Length;
        if (Says().Match(rest) is { Success: true } m && m.Groups["site"].Value.Equals(site, StringComparison.OrdinalIgnoreCase)) return (true, m.Groups["who"].Value.Trim(), m.Groups["what"].Value.Trim());
        if (!cut && Regex.Match(title, $@"^{Regex.Escape(site)}\s+[-–—|•]\s") is { Success: true } && site != "X") return (true, "", ""); // "TikTok - Make Your Day"
        return (cut, "", cut ? rest.Trim() : title);
    }

    static string Logo(string file)
    {
        lock (covers)
        {
            if (covers.TryGetValue(file, out var had)) return had;
            using var s = typeof(Sites).Assembly.GetManifestResourceStream("sites." + file + ".png"); if (s == null) return "";
            using var m = new MemoryStream(); s.CopyTo(m);
            return covers[file] = "data:image/png;base64," + Convert.ToBase64String(m.ToArray());
        }
    }
}
