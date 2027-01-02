using System.Text.Encodings.Web;
using System.Text.Json;

namespace Nhot.Core;

public class Playlist
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public List<Track> Tracks { get; set; } = [];
}

public class Played { public Track Track { get; set; } = new("", "", ""); public int Count { get; set; } public DateTime Last { get; set; } }

public class Alarm { public string At { get; set; } = "07:00"; public bool On { get; set; } = true; public string Label { get; set; } = ""; }

public class Settings
{
    public bool Dark { get; set; } = true;
    public double Crossfade { get; set; } = 8;
    public double Volume { get; set; } = 0.8;
    public double LyricOffset { get; set; }
    public int Monitor { get; set; }
    /// <summary>At the left end of the taskbar instead of next to the tray.</summary>
    public bool BarLeft { get; set; }
    /// <summary>How long the bar is, in the units of the screen at 100%.</summary>
    /// <summary>How far from that end.</summary>
    public double BarShift { get; set; }
    public double BarWidth { get; set; } = 372;
    /// <summary>The size the large window was dragged to, 0 for what suits the monitor.</summary>
    public double AppWidth { get; set; }
    public double AppHeight { get; set; }
    /// <summary>The words being sung on the bar. Off: the title and the artist.</summary>
    public bool BarLyrics { get; set; } = true;
    /// <summary>Nothing but the turning cover.</summary>
    public bool BarDisc { get; set; }
    /// <summary>The bar itself. Off: only the icon next to the clock is left.</summary>
    public bool BarOn { get; set; } = true;
    /// <summary>Dragging the bar moves it, instead of winding the song.</summary>
    public bool BarDrag { get; set; }
    /// <summary>Goes away together with a taskbar that hides itself.</summary>
    public bool BarHide { get; set; } = true;
    /// <summary>auto, noel, tet or none.</summary>
    public string Theme { get; set; } = "auto";
    /// <summary>cat, dog, goat, dragon or none.</summary>
    public string Pet { get; set; } = "none";
    public bool CoverColors { get; set; } = true;
    public bool Notifications { get; set; } = true;
    public bool NoticeApp { get; set; } = true;
    public bool NoticeText { get; set; } = true;
    /// <summary>Battery, network, a busy computer, a microphone in use.</summary>
    public bool NoticeSystem { get; set; } = true;
    public bool NoticeCopy { get; set; } = true;
    public bool NoticeBuds { get; set; } = true;
    /// <summary>The picture of the app a message comes from.</summary>
    public bool NoticePicture { get; set; } = true;
    public bool NoticeReply { get; set; } = true;
    /// <summary>Windows' own pop-ups are turned off for the apps shown here. It changes a setting of Windows, so only when asked.</summary>
    public bool HideBanners { get; set; }
    /// <summary>Volume and brightness.</summary>
    public bool NoticeVolume { get; set; } = true;
    public bool Quiet { get; set; }
    public bool Downloads { get; set; } = true;
    public bool Clipboard { get; set; } = true;
    public string City { get; set; } = "";
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public string CalendarUrl { get; set; } = "";
    public List<Alarm> Alarms { get; set; } = [];
}

/// <summary>What was on when nhot closed, so it can pick up there.</summary>
public class Session { public Track? Track { get; set; } public List<Track> Next { get; set; } = []; public double Position { get; set; } }

public class LibraryData
{
    public Session Session { get; set; } = new();
    public Settings Settings { get; set; } = new();
    public List<Track> Liked { get; set; } = [];
    /// <summary>By how much the words were moved by hand, song by song.</summary>
    public Dictionary<string, double> LyricOffsets { get; set; } = [];
    public List<Playlist> Playlists { get; set; } = [];
    public Dictionary<string, Played> Plays { get; set; } = [];
    public Dictionary<string, DateTime> Dismissed { get; set; } = [];
}

/// <summary>Everything nhot remembers, in one JSON file on this machine.</summary>
public class Library
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    readonly string file;
    readonly Lock gate = new();
    public LibraryData Data { get; }
    public Settings Settings => Data.Settings;
    public event Action? Changed;

    public Library(string folder)
    {
        Directory.CreateDirectory(folder);
        file = Path.Combine(folder, "library.json");
        Data = Load(file) ?? Load(file + ".bak") ?? new();
    }

    static LibraryData? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<LibraryData>(File.ReadAllText(path), Json) : null; }
        catch (JsonException) { File.Copy(path, path + ".broken", true); return null; }
    }

    public void Save()
    {
        lock (gate)
        {
            File.WriteAllText(file + ".new", JsonSerializer.Serialize(Data, Json));
            if (File.Exists(file)) File.Replace(file + ".new", file, file + ".bak"); else File.Move(file + ".new", file);
        }
        Changed?.Invoke();
    }

    public bool IsLiked(string id) => Data.Liked.Any(t => t.Id == id);

    public void ToggleLike(Track t)
    {
        if (Data.Liked.RemoveAll(x => x.Id == t.Id) == 0) Data.Liked.Insert(0, t with { Reason = "" });
        Save();
    }

    public void CountPlay(Track t)
    {
        if (!Data.Plays.TryGetValue(t.Id, out var p)) Data.Plays[t.Id] = p = new();
        p.Track = t with { Reason = "" }; p.Count++; p.Last = DateTime.Now;
        if (Data.Plays.Count > 3000)
            foreach (var k in Data.Plays.OrderBy(x => x.Value.Last).Take(500).Select(x => x.Key).ToList()) Data.Plays.Remove(k);
        Save();
    }

    public IEnumerable<Track> Recent(int n) => Data.Plays.Values.OrderByDescending(p => p.Last).Take(n).Select(p => p.Track);
    public IEnumerable<Track> Most(int n) => Data.Plays.Values.OrderByDescending(p => p.Count).ThenByDescending(p => p.Last).Take(n).Select(p => p.Track);

    public void ClearHistory() { Data.Plays.Clear(); Data.Dismissed.Clear(); Save(); }
}
