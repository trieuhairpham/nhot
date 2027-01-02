using System.Text.Json.Serialization;

namespace Nhot.Core;

public record Track(string Id, string Title, string Artist, string Album = "", string Cover = "", double Duration = 0)
{
    /// <summary>Why the track was suggested. Empty for anything the listener picked.</summary>
    public string Reason { get; init; } = "";
    /// <summary>How often it was seen and how old it is, in YouTube's words.</summary>
    public string Info { get; init; } = "";
    /// <summary>The picture of the channel.</summary>
    public string Face { get; init; } = "";
    [JsonIgnore] public string Subtitle => Reason.Length > 0 ? $"{Artist} · {Reason}" : Artist;
    [JsonIgnore] public string Length => Duration > 0 ? Fmt.Time(Duration) : "";
}

public enum Kind { Song, Album, Artist, Playlist }

/// <summary>An album, an artist or a playlist: something that opens onto a list of tracks.</summary>
public record Collection(string Id, Kind Kind, string Title, string Subtitle, string Cover);

public record Page(string Title, string Subtitle, string Cover, List<Track> Tracks, List<Collection> More)
{
    /// <summary>Why the home page has no videos of one's own: "out" (nobody is signed in), "empty" (YouTube suggests nothing) or "failed".</summary>
    public string How { get; init; } = "";
}

/// <summary>What stands below a video. Talk asks for its comments; empty when they are switched off.</summary>
public record About(string Views, string Date, string Fans, string Face, string Text, string Talk);
/// <summary>More asks for the answers to it.</summary>
public record Comment(string Name, string Face, string When, string Text, string Likes, string Answers, string More);
public record Talk(string Count, List<Comment> Comments, string Next);

public static class Fmt
{
    public static string Time(double s)
    {
        if (double.IsNaN(s) || s < 0) s = 0;
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    public static double Parse(string s)
    {
        double total = 0;
        var parts = s.Trim().Split(':');
        if (parts.Length is < 2 or > 3) return 0;
        foreach (var p in parts)
        {
            if (!int.TryParse(p, out var n) || n < 0) return 0;
            total = total * 60 + n;
        }
        return total;
    }
}
