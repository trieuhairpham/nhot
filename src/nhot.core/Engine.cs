using System.Text.Json;

namespace Nhot.Core;

public record PlayerStatus(string Id, double Position, double Duration, bool Playing, bool Ad = false, bool Ended = false, string Error = "", bool? SignedIn = null, double Rate = 1);

/// <summary>Whatever makes the sound. Fading between two tracks is its business; when to do it is the Engine's.</summary>
public interface IPlayer
{
    /// <summary>Plays a track, over the one that is on for as long as the fade lasts.</summary>
    void Play(Track t, double at = 0, double fade = 0);
    /// <summary>Gets a track ready, silently.</summary>
    void Cue(Track t);
    void Pause();
    void Resume();
    void Seek(double to);
    void Volume(double v);
    void Stop();
}

/// <summary>A song playing in another app on this computer.</summary>
public record Outside(string App, string Title, string Artist, string Album, double Position, double Duration, bool Playing, string Cover = "", bool Known = true, double Rate = 1);

public interface IMediaApps { void Toggle(); void Pause(); void Next(); void Previous(); void Seek(double to); }

/// <summary>Something to show on the bar. Key groups messages from one sender.</summary>
public record Notice(string Icon, string Color, string Title, string Text, string Button = "", Action? Do = null, bool Message = false)
{
    public int Count { get; init; } = 1;
    /// <summary>The app it comes from, and a picture to show in place of the icon.</summary>
    public string App { get; init; } = "";
    public string Picture { get; init; } = "";
    /// <summary>0 to 100: a bar is drawn in place of the text (volume, brightness). Below 0: none.</summary>
    public int Level { get; init; } = -1;
}

/// <summary>The app without its windows: one state, changed by the commands the UI sends. Call it from one thread.</summary>
public class Engine
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    readonly IPlayer player;
    readonly InnerTube tube;
    readonly LyricsSource lyricsSource;
    readonly Recommender recommender;
    readonly Importer importer;
    readonly Weather weather;
    readonly Func<DateTime> now;
    CancellationTokenSource? importing;

    public Library Lib { get; }
    public PlayQueue Queue { get; } = new();
    public Settings Settings => Lib.Settings;
    public IMediaApps? Apps { get; set; }
    /// <summary>Finds two colours in a cover. Without it the bar keeps its own.</summary>
    public Func<string, Task<(string, string)>>? ColorsOf { get; set; }

    public Engine(Library lib, IPlayer player, InnerTube tube, HttpClient http, Func<DateTime>? now = null)
    {
        Lib = lib; this.player = player; this.tube = tube; this.now = now ?? (() => DateTime.Now);
        lyricsSource = new(http); importer = new(http, tube); weather = new(http);
        recommender = new(lib, tube.Radio);
        if (lib.Data.Session.Track is { } t) { Queue.Restore(t, lib.Data.Session.Next); Position = lib.Data.Session.Position; Duration = t.Duration; }
        Queue.Changed += Touch;
        lib.Changed += () => { libraryDirty = true; Touch(); };
        player.Volume(Settings.Volume);
    }

    // ---------------------------------------------------------------- what is on

    public double Position { get; private set; }
    public double Duration { get; private set; }
    public bool Playing { get; private set; }
    public bool Loading { get; private set; }
    public bool Ad { get; private set; }
    bool loaded, counted, closing;
    string cued = "";
    int failures;
    DateTime mixUntil;
    public Outside? Out { get; private set; }

    /// <summary>Another app has the floor when it plays and nhot does not.</summary>
    /// <summary>The other app was the last to play. Paused or not, its song stays on show until something else plays.</summary>
    bool elsewhere;
    /// <summary>Who played, the latest first; "" is nhot itself.</summary>
    readonly List<string> order = [];
    void Plays(string who) { if (order.Count > 0 && order[0] == who) return; order.Remove(who); order.Insert(0, who); }
    public bool External => Out != null && (elsewhere || Queue.Current == null);
    public Track? Track => External ? new("", Out!.Title, Out.Artist, Out.Album, Out.Cover, Out.Duration) : Queue.Current;
    /// <summary>Nothing has been played, or all of it is closed. A song left over from last time does not count until it is started.</summary>
    public bool Resting => !External && (!loaded || Queue.Current == null);
    public bool On => External ? Out!.Playing : Playing || Loading;
    /// <summary>1.5 when the video plays at one and a half times its speed. The lyrics have to hurry as well.</summary>
    public double Rate => External ? Out!.Rate : rate;
    double rate = 1;
    public double At => External ? Out!.Position : Position;
    public double Length => External ? Out!.Duration : Duration;
    public bool Mixing => !External && now() < mixUntil;
    public Lyrics? Lyrics { get; private set; }
    public (string, string) Colors { get; private set; } = Plain;
    static readonly (string, string) Plain = ("#3C4D54", "#1D2A2F");
    string dressedFor = "";

    /// <summary>State changed: redraw.</summary>
    public event Action? Changed;
    /// <summary>A message for the web UI, as JSON.</summary>
    public event Action<string>? Send;
    /// <summary>A command that only the windows can carry out.</summary>
    public event Action<string, JsonElement>? Shell;

    bool touched, libraryDirty = true;
    void Touch() => touched = true;

    /// <summary>Sends what changed since the last call.</summary>
    public void Flush(bool all = false)
    {
        if (all) libraryDirty = touched = true;
        if (!touched) return;
        touched = false;
        Dress(); Measured();
        Changed?.Invoke();
        if (Send == null) return;
        if (libraryDirty) { libraryDirty = false; Post(LibraryMessage()); }
        Post(StateMessage()); told = (At, now());
        if (all) Post(LyricsMessage());
    }

    (double At, DateTime When) told;
    /// <summary>The page runs its own clock between two messages. It hears at once when that one is no longer right, or the words would run ahead or behind.</summary>
    void Check() { if (Math.Abs(told.At + (On ? (now() - told.When).TotalSeconds * Rate : 0) - At) > 0.3) Touch(); }

    void Post(object o) => Send?.Invoke(JsonSerializer.Serialize(o, Json));
    public void Toast(string text) => Post(new { t = "toast", text });

    /// <summary>What the bar is dressed up for today: noel, tet or nothing.</summary>
    public string Season => Seasons.Of(Settings.Theme, now());

    object StateMessage() => new
    {
        t = "state", track = Track, external = External ? Out!.App : "", on = On, loading = Loading && !External, ad = Ad && !External, signedIn = SignedIn, account, adsAnyway = adsAnyway, pos = At, rate = Rate, dur = Length,
        mixing = Mixing, next = Queue.Next, suggested = Queue.Suggested, repeat = (int)Queue.Repeat, shuffle = Queue.Shuffled,
        c1 = Colors.Item1, c2 = Colors.Item2, settings = Settings, season = Season, weather = Sky,
        sleep = SleepAtEnd ? -1 : sleepAt is { } s ? Math.Max(1, (s - now()).TotalSeconds) : 0,
        timer = timerAt is { } x ? (x - now()).TotalSeconds : 0,
        focus = focus == null ? null : new { left = FocusLeft, of = focus.Of, paused = focus.PausedLeft != null },
    };

    object LibraryMessage() => new { t = "library", liked = Lib.Data.Liked, playlists = Lib.Data.Playlists, recent = Lib.Recent(60), most = Lib.Most(8) };
    object LyricsMessage() => new { t = "lyrics", lines = Lyrics?.Lines.Select(l => new { s = l.Start, e = l.End, x = l.Text, w = l.Words.Select(w => new[] { w.At, w.Length, w.Start, w.End }) }) };

    /// <summary>Fetches lyrics and colours when the song on show is a new one.</summary>
    async void Dress()
    {
        var t = Track;
        var key = t == null ? "" : t.Id + "\n" + t.Title + "\n" + t.Artist + "\n" + t.Cover;
        if (key == dressedFor) return;
        var sameSong = t != null && dressedFor.StartsWith(t.Id + "\n" + t.Title + "\n" + t.Artist + "\n");
        dressedFor = key;
        if (!sameSong) { singing++; Lyrics = null; Settings.LyricOffset = t != null && Lib.Data.LyricOffsets.TryGetValue(SongKey(t), out var off) ? off : 0; Post(LyricsMessage()); }
        if (t == null) { Colors = Plain; return; }
        if (!sameSong) Sing();
        if (ColorsOf == null || t.Cover.Length == 0 || !Settings.CoverColors) { Colors = Plain; Touch(); return; }
        for (var k = 0; ; k++)
        {
            try
            {
                var colors = await ColorsOf(t.Cover);
                if (dressedFor == key) { Colors = colors; Touch(); }
                return;
            }
            catch (Exception) { if (dressedFor != key) return; if (k == 0) { Colors = Plain; Touch(); } }
            // The picture did not come. The background should follow what plays, so it is asked for again.
            if (k >= Again.Length) return;
            await Task.Delay(TimeSpan.FromSeconds(Again[k]));
            if (dressedFor != key) return;
        }
    }

    static string SongKey(Track t) => t.Id.Length > 0 ? t.Id : t.Title + "\n" + t.Artist;

    /// <summary>How long to wait before asking again for lyrics that could not be fetched.</summary>
    public static double[] Again = [2, 6, 20, 60];
    int singing; double sungLength;
    async void Sing()
    {
        if (Track is not { } t) return;
        var turn = ++singing;
        for (var k = 0; ; k++)
        {
            sungLength = Length > 0 ? Length : t.Duration;
            try
            {
                var found = await lyricsSource.Find(t.Title, t.Artist, sungLength);
                if (turn == singing) { Lyrics = found; Touch(); Post(LyricsMessage()); }
                return;
            }
            catch (Exception) when (k < Again.Length) { }
            catch (Exception) { return; }
            await Task.Delay(TimeSpan.FromSeconds(Again[k]));
            if (turn != singing) return;
        }
    }
    /// <summary>The length on record can be missing, or a browser may still give the last video's. The right one may mean other lyrics.</summary>
    void Measured() { if (!Ad && !Loading && Length > 0 && Math.Abs(Length - sungLength) > 2.5 && Track != null && dressedFor.Length > 0) { sungLength = Length; Sing(); } }

    void Start(double fade = 0, double at = 0)
    {
        if (Queue.Current is not { } t) { Halt(); return; }
        Position = at; Duration = t.Duration; Loading = loaded = true; counted = Ad = elsewhere = false; cued = ""; Plays("");
        mixUntil = fade > 0 ? now().AddSeconds(fade) : default;
        if (Out is { Playing: true }) Apps?.Pause(); // never "toggle": pressed twice that would start it again. Two songs at once help nobody
        player.Play(t, at, fade);
        Remember();
        Refill();
        Touch();
    }

    /// <summary>Is an account signed in on YouTube's page? Null until a page has said so.</summary>
    public bool? SignedIn { get; private set; }
    /// <summary>Goes up when somebody signed in or out: the home page is another one then.</summary>
    int account;
    bool adsAnyway, offered;

    /// <summary>Somebody signed in or out: a page opened before that does not know.</summary>
    public void Account(bool signedIn)
    {
        SignedIn = signedIn; adsAnyway = false; feed = null; account++; Touch();
        if (!loaded) return;
        var at = Position;
        if (Playing || Loading) { Start(0, at); return; }
        player.Stop(); loaded = false; Position = at;
    }

    void Halt() { player.Stop(); Playing = Loading = loaded = false; Position = 0; Touch(); }

    void Forward(bool byHand, double fade = 0)
    {
        var before = Queue.Current;
        var t = Queue.Advance(byHand);
        if (t == null) { Halt(); return; }
        if (!byHand && ReferenceEquals(t, before)) { player.Seek(0); player.Resume(); Position = 0; counted = false; return; }
        Start(fade);
    }

    /// <summary>The player tells how it is doing, a few times a second.</summary>
    public void Status(PlayerStatus s)
    {
        if (!loaded || s.Id != Queue.Current?.Id) return;
        if (s.Error.Length > 0)
        {
            Toast($"Không phát được “{Queue.Current.Title}”" + (++failures < 3 ? ", chuyển bài" : ""));
            if (failures < 3) Forward(true); else { failures = 0; Halt(); }
            return;
        }
        if (s.SignedIn is { } yes && SignedIn != yes) { SignedIn = yes; Touch(); }
        if (s.Ad && SignedIn == true && !adsAnyway) { adsAnyway = true; Touch(); }
        if (s.Ad && SignedIn == false && !offered)
        {
            offered = true; // once is enough
            Show(new("user", "#33474F", "Quảng cáo YouTube", "Có Premium thì đăng nhập để bỏ", "Đăng nhập", () => Shell?.Invoke("login", default)) { App = "nhot" });
        }
        if (Loading && !s.Playing && !s.Ended) return;
        if (Loading || Playing != s.Playing || Ad != s.Ad || Math.Abs(Duration - s.Duration) > 1) Touch();
        Loading = false; Playing = s.Playing; Ad = s.Ad;
        if (s.Ad) return;
        if (rate != s.Rate) { rate = s.Rate; Touch(); }
        Position = s.Position; Check();
        if (s.Duration > 0) Duration = s.Duration;
        if (s.Position > 5) failures = 0;
        if (!counted && s.Position > Math.Min(30, Duration / 2) && Duration > 0) { counted = true; Lib.CountPlay(Queue.Current); }
        if (Duration <= 0) return;

        var left = Duration - Position;
        if (s.Ended || left < 0.35)
        {
            if (SleepAtEnd) { SleepAtEnd = false; player.Pause(); Playing = false; Toast("Hết bài, nhạc đã tắt"); Touch(); }
            else Forward(false);
            return;
        }
        if (SleepAtEnd || Queue.Repeat == Repeat.One || Queue.Peek() is not { } next) return;
        var fade = Duration > 60 ? Settings.Crossfade : 0;
        if (left < fade + 25 && cued != next.Id) { cued = next.Id; player.Cue(next); }
        if (Playing && fade > 0 && left <= fade) Forward(false, left);
    }

    /// <summary>Windows also reports what nhot itself plays, and not always under its name.</summary>
    bool Echo(Outside o) => loaded && (Playing || Loading) && Queue.Current is { } t
        && (Ad || Loading || o.Title.Contains(t.Title, StringComparison.OrdinalIgnoreCase) || t.Title.Contains(o.Title, StringComparison.OrdinalIgnoreCase) || Math.Abs(o.Duration - Duration) < 2 && Math.Abs(o.Position - Position) < 5);

    static readonly HashSet<string> Bare = new(StringComparer.OrdinalIgnoreCase) { "Facebook", "Facebook Watch", "Messenger", "Instagram", "Threads", "TikTok", "YouTube", "YouTube Music", "X", "Twitter", "Zalo", "Netflix", "Twitch", "Reddit", "Telegram", "Discord", "Google", "Google Chrome", "Microsoft Edge" };
    /// <summary>A video is over but its page lies open: the browser goes on reporting the page, with no more than the name of the site.</summary>
    static bool Leftover(Outside o)
    {
        if (o.Playing || o.Artist.Trim().Length > 0) return false;
        var title = o.Title.Trim();
        if (title.StartsWith('(') && title.IndexOf(')') is > 1 and < 6 and var end) title = title[(end + 1)..].Trim(); // "(3) Facebook"
        return Bare.Contains(title) || title.Equals(o.App, StringComparison.OrdinalIgnoreCase) || o.Duration <= 0 && o.Cover.Length == 0;
    }
    DateTime? leftSince;

    public void Outside(Outside? o)
    {
        if (o is { Known: false } && Echo(o)) o = null;
        // A few seconds of grace: it may only be paused, or between two videos.
        if (o != null && Leftover(o)) { leftSince ??= now(); if (now() - leftSince >= TimeSpan.FromSeconds(5)) o = null; }
        else leftSince = null;
        if (o != null) o = Sites.Dress(o);
        // Another app takes a moment to say that it went where it was sent: until then it still gives the old place.
        if (o != null && sought is { } g)
        {
            var due = g.To + (o.Playing ? (now() - g.When).TotalSeconds * o.Rate : 0);
            if (o.App != g.App || o.Title != g.Title || now() - g.When > TimeSpan.FromSeconds(3) || Math.Abs(o.Position - due) < 2) sought = null;
            else o = o with { Position = due };
        }
        // Somebody pressed play in a browser or another app: that is what they want to hear now.
        if (o is { Playing: true } && !(Out is { Playing: true } was && was.App == o.App) && (Playing || Loading)) { player.Pause(); Playing = Loading = false; Touch(); }
        if (o?.Title != Out?.Title || o?.Playing != Out?.Playing || o?.Cover != Out?.Cover || o?.Duration != Out?.Duration || o?.Rate != Out?.Rate) Touch();
        if (o == null) elsewhere = false;
        else if (o.Playing && !Playing && !Loading) { elsewhere = true; Plays(o.App); }
        else if (elsewhere && o.App != Out?.App) elsewhere = order.IndexOf(o.App) is >= 0 and var at && (order.IndexOf("") is var own && (own < 0 || at < own)); // the one on show is closed: back to the one before it
        Out = o; if (External) Check();
    }

    (string App, string Title, double To, DateTime When)? sought;

    int refilling;
    List<Track> top = []; DateTime topAt;
    async void Refill(bool again = false)
    {
        if (!again && Queue.Suggested.Count >= 3) return;
        var turn = ++refilling;
        try
        {
            var got = await recommender.Pick(Queue.Current, Queue.Next);
            if (turn == refilling && got.Count > 0) Queue.Suggest(got);
        }
        catch (Exception) { if (again) Toast("Chưa lấy được gợi ý, thử lại sau nhé"); }
    }

    void Remember()
    {
        Lib.Data.Session = new() { Track = Queue.Current, Next = [.. Queue.Next.Take(200)], Position = Position };
        Lib.Save();
    }

    public void Close()
    {
        if (closing) return;
        closing = true;
        Remember();
        player.Stop();
    }

    // ---------------------------------------------------------------- clocks

    sealed class Focus { public double Of; public DateTime Ends; public double? PausedLeft; }
    DateTime? sleepAt, timerAt;
    Focus? focus;
    string lastAlarm = "";
    DateTime rainChecked, rainTold;
    /// <summary>"18° · Nhiều mây", or nothing without a city.</summary>
    public string Sky { get; private set; } = "";
    public bool SleepAtEnd { get; private set; }
    public double TimerLeft => timerAt is { } x ? Math.Max(0, (x - now()).TotalSeconds) : 0;
    public double FocusLeft => focus == null ? 0 : focus.PausedLeft ?? Math.Max(0, (focus.Ends - now()).TotalSeconds);
    public double FocusOf => focus?.Of ?? 0;
    public bool FocusPaused => focus?.PausedLeft != null;

    /// <summary>Call about once a second.</summary>
    public void Tick()
    {
        var n = now();
        if (sleepAt <= n) { sleepAt = null; if (Playing) { player.Pause(); Playing = false; } else if (External) Apps?.Pause(); Toast("Đã tắt nhạc theo hẹn giờ"); Touch(); }
        if (timerAt <= n) { timerAt = null; Show(new("timer", "#2A7AB8", "Hết giờ", "Hẹn giờ của bạn đã xong"), true); Touch(); }
        if (focus is { PausedLeft: null } f && f.Ends <= n) { focus = null; Show(new("check", "#2C8F5B", "Xong một phiên", "Nghỉ 5 phút nhé"), true); Touch(); }
        var minute = n.ToString("HH:mm");
        if (lastAlarm != minute)
        {
            lastAlarm = minute;
            foreach (var a in Settings.Alarms.Where(a => a.On && a.At == minute))
                Show(new("alarm", "#B36A1C", "Báo thức " + a.At, a.Label.Length > 0 ? a.Label : "Đến giờ rồi", "Báo lại 5 phút", () => { timerAt = now().AddMinutes(5); Touch(); }), true);
        }
        if (isleUntil <= n && Isle != null) { if (under is { } back) { under = null; Isle = back; Linger(); Touch(); } else Dismiss(); }
        if (heldUntil <= n && Held.Count > 0) { Held.Clear(); Touch(); }
        if (On && n.Second % 5 == 0) Touch(); // keeps the UI's own clock honest
        if (Mixing) Touch(); else if (mixUntil != default) { mixUntil = default; Touch(); }
        if (Settings.Lat != null && n - rainChecked > TimeSpan.FromMinutes(12)) { rainChecked = n; Rain(n); }
    }

    async void Rain(DateTime n)
    {
        try
        {
            var (words, soon) = await weather.Look(Settings.Lat!.Value, Settings.Lon!.Value);
            Sky = words; Touch();
            if (!soon || n - rainTold < TimeSpan.FromHours(3)) return;
            rainTold = n;
            Show(new("rain", "#2A7AB8", "Sắp mưa ở " + Settings.City, "Trong khoảng một giờ tới"));
        }
        catch (Exception) { /* asked again in a while */ }
    }

    // ---------------------------------------------------------------- notices on the bar

    /// <summary>Seconds a notice stays when nobody touches it. An alarm stays longer.</summary>
    const double Stay = 5;
    DateTime isleUntil, heldUntil; Notice? under;
    public Notice? Isle { get; private set; }
    public List<Notice> Held { get; } = [];

    /// <summary>Must: the listener asked for it (a timer, an alarm), so quiet does not hold it back.</summary>
    public void Show(Notice n, bool must = false)
    {
        if (!must && !Settings.Notifications) return;
        // Who turns the volume wants to see it, quiet or not.
        if (!must && n.Level < 0 && (Settings.Quiet || focus != null)) { if (n.Message) Hold(n); return; }
        // A message that is still being read comes back once the volume is done.
        if (n.Level < 0) under = null; else if (Isle is { Level: < 0 } was && isleUntil > now()) under = was;
        Isle = n;
        isleUntil = now().AddSeconds(Stay);
        Touch();
    }

    void Hold(Notice n)
    {
        var i = Held.FindIndex(h => h.Title == n.Title);
        if (i >= 0) Held[i] = n with { Count = Held[i].Count + 1 };
        else { Held.Add(n); if (Held.Count > 4) Held.RemoveAt(0); }
        LingerHeld(); Touch();
    }

    public void Dismiss() { Isle = under = null; Touch(); }

    /// <summary>The pointer is on the notice: it waits.</summary>
    public void Linger() => isleUntil = now().AddSeconds(Stay);

    /// <summary>The pointer is on the bubbles: they wait.</summary>
    public void LingerHeld() => heldUntil = now().AddSeconds(Stay);

    public void Unhold(Notice n) { Held.Remove(n); Isle = n with { Count = 1 }; Linger(); Touch(); }

    // ---------------------------------------------------------------- commands

    public void Do(string a, object? args = null) => _ = Handle(a, JsonSerializer.SerializeToElement(args ?? new { }, Json));

    /// <summary>Runs a command. What it returns answers the request it came with.</summary>
    public async Task<object?> Handle(string a, JsonElement m)
    {
        string S(string k) => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        double N(string k = "v") => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        Track T() => m.GetProperty("track").Deserialize<Track>(Json)!;
        Track? Line() => (int)N() is var i && i >= 0 && i < Queue.Next.Count ? Queue.Next[i] : null;
        Playlist? List() => Lib.Data.Playlists.Find(p => p.Id == S("list"));
        object? answer = null;
        switch (a)
        {
            case "hello": Flush(true); break;
            case "toggle":
                if (External) Apps?.Toggle();
                else if (Queue.Current == null) break;
                else if (!loaded) Start(at: Position);
                else if (Playing || Loading) { player.Pause(); Playing = Loading = false; }
                else { player.Resume(); Playing = true; Plays(""); }
                break;
            case "next": if (External) Apps?.Next(); else if (Queue.Current != null) Forward(true); break;
            case "previous":
                if (External) Apps?.Previous();
                else if (Position > 4 && loaded) { player.Seek(0); Position = 0; }
                else if (Queue.Current != null) { Queue.Back(); Start(); }
                break;
            case "seek":
                if (External) { Apps?.Seek(N()); sought = (Out!.App, Out.Title, N(), now()); Out = Out with { Position = N() }; Touch(); }
                else if (loaded) { Position = N(); player.Seek(Position); }
                else Position = N();
                break;
            case "play": Queue.PlayNow(T()); Start(); break;
            case "playAll":
                var all = m.GetProperty("tracks").Deserialize<List<Track>>(Json)!;
                if (all.Count == 0) break;
                if (m.TryGetProperty("shuffle", out var sh) && sh.ValueKind == JsonValueKind.True) { Queue.Play(all, Random.Shared.Next(all.Count)); Queue.SetShuffle(true); }
                else Queue.Play(all, (int)N("at"));
                Start(); break;
            case "add": if (Queue.Current == null) { Queue.PlayNow(T()); Start(); } else { Queue.Add(T() with { Reason = "" }); Queue.Suggested.RemoveAll(x => x.Id == T().Id); Toast("Đã thêm " + T().Title); } break;
            case "addNext": Queue.AddNext(T() with { Reason = "" }); Toast("Sẽ phát ngay sau bài này"); break;
            case "jump": Queue.Jump((int)N()); Start(); break;
            case "remove": if (Line() is { } gone) Queue.Remove(gone); break;
            case "up": if (Line() is { } up) Queue.Move(up, (int)N() - 1); break;
            case "clear": Queue.Clear(); break;
            case "again": recommender.Dismiss(Queue.Suggested); Queue.Suggest([]); Refill(true); break;
            case "shuffle": Queue.SetShuffle(!Queue.Shuffled); Toast(Queue.Shuffled ? "Đã trộn bài" : "Đã tắt trộn bài"); break;
            case "repeat": Queue.Repeat = (Repeat)(((int)Queue.Repeat + 1) % 3); Toast(Queue.Repeat switch { Repeat.Off => "Đã tắt lặp", Repeat.All => "Lặp cả danh sách", _ => "Lặp một bài" }); break;
            case "like": Lib.ToggleLike(T()); break;
            case "likeCurrent": if (!External && Queue.Current is { } c) Lib.ToggleLike(c); break;

            case "newList":
                var name = S("name").Trim();
                if (name.Length == 0) break;
                var made = new Playlist { Name = name.Length > 80 ? name[..80] : name };
                if (m.TryGetProperty("track", out _)) made.Tracks.Add(T());
                Lib.Data.Playlists.Add(made); Lib.Save(); answer = made.Id; break;
            case "saveList": Lib.Data.Playlists.Add(new() { Name = S("name"), Tracks = m.GetProperty("tracks").Deserialize<List<Track>>(Json)! }); Lib.Save(); break;
            case "deleteList": Lib.Data.Playlists.RemoveAll(p => p.Id == S("list")); Lib.Save(); break;
            case "addTo": if (List() is { } to) { if (to.Tracks.All(x => x.Id != T().Id)) to.Tracks.Add(T()); Lib.Save(); Toast("Đã thêm vào " + to.Name); } break;
            case "removeFrom": if (List() is { } from) { from.Tracks.RemoveAll(x => x.Id == S("id")); Lib.Save(); } break;
            case "wipe": Lib.ClearHistory(); Toast("Đã xóa lịch sử nghe"); break;
            case "import": answer = await Import(S("text")); break;
            case "about": answer = await Ask(() => tube.About(S("id"))); break;
            case "comments": answer = await Ask(() => tube.Comments(S("token"))); break;
            case "link": answer = await Follow(S("text")); break;
            case "stopImport": importing?.Cancel(); break;

            case "search":
                answer = S("kind") is "songs" or "" ? await Ask(() => tube.Songs(S("q")))
                    : await Ask(() => tube.Collections(S("kind") == "albums" ? S("q") + " album" : S("q"), S("kind") switch { "artists" => Kind.Artist, _ => Kind.Playlist })); break;
            case "top":
                if (top.Count == 0 || now() - topAt > TimeSpan.FromHours(1))
                    try { if (await tube.Top() is { Count: > 0 } fresh) (top, topAt) = (fresh, now()); }
                    catch (Exception) { /* yesterday's chart is better than none */ }
                answer = top; break;
            case "open": answer = await Ask(() => S("id") == "home" ? Home(m.TryGetProperty("again", out var anew) && anew.ValueKind == JsonValueKind.True) : tube.Open(S("id"))); break;

            case "sleep": var mins = N(); SleepAtEnd = mins < 0; sleepAt = mins > 0 ? now().AddMinutes(mins) : null; Toast(mins > 0 ? $"Nhạc sẽ tắt sau {mins} phút" : mins < 0 ? "Nhạc sẽ tắt khi hết bài này" : "Đã bỏ hẹn giờ"); break;
            case "timer": timerAt = N() > 0 ? now().AddMinutes(N()) : null; break;
            case "focus": focus = N() > 0 ? new() { Of = N() * 60, Ends = now().AddMinutes(N()) } : null; break;
            case "focusPause":
                if (focus?.PausedLeft is { } left) { focus.Ends = now().AddSeconds(left); focus.PausedLeft = null; }
                else if (focus != null) focus.PausedLeft = FocusLeft;
                break;
            case "addAlarm": if (TimeOnly.TryParse(S("at"), out var at)) { Settings.Alarms.Add(new() { At = at.ToString("HH:mm"), Label = S("label") }); Settings.Alarms.Sort((x, y) => string.CompareOrdinal(x.At, y.At)); Lib.Save(); } break;
            case "setAlarm": // the one the panel shows first
                if (TimeOnly.TryParse(S("at"), out var first)) { if (Settings.Alarms.Count == 0) Settings.Alarms.Add(new()); Settings.Alarms[0].At = first.ToString("HH:mm"); Settings.Alarms[0].On = m.TryGetProperty("on", out var set) && set.ValueKind == JsonValueKind.True; Lib.Save(); }
                break;
            case "flipAlarm": if ((int)N() < Settings.Alarms.Count) { var al = Settings.Alarms[(int)N()]; al.On = !al.On; Lib.Save(); } break;
            case "deleteAlarm": if ((int)N() < Settings.Alarms.Count) { Settings.Alarms.RemoveAt((int)N()); Lib.Save(); } break;
            case "set": await Set(S("k"), m.GetProperty("v")); break;
            default: Shell?.Invoke(a, m); break;
        }
        Touch(); Flush();
        return answer;
    }

    /// <summary>Reads the home page of the account that is signed in on YouTube.</summary>
    public Func<Task<(bool SignedIn, JsonElement Page)?>>? Suggested { get; set; }
    List<Track>? feed; DateTime feedAt;

    /// <summary>What YouTube suggests to the account, and its playlists of today.</summary>
    async Task<Page> Home(bool again)
    {
        var lists = tube.Open(InnerTube.Music); var how = "";
        if (again) feed = null;
        if (Suggested != null && (feed == null || now() - feedAt > TimeSpan.FromMinutes(30)))
        {
            var whose = account; var read = await Suggested();
            if (whose != account) return await Home(false); // somebody signed in or out meanwhile
            if (read is var (user, page)) { feedAt = now(); if (SignedIn != user) { SignedIn = user; Touch(); } feed = user ? InnerTube.ParseTracks(page) : []; }
            else if (feed is not { Count: > 0 }) how = "failed";
        }
        if (how == "" && feed is not { Count: > 0 }) how = SignedIn == true ? "empty" : "out";
        List<Collection> more = [];
        try { more = (await lists).More; } catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { /* the videos do without */ }
        return new("", "", "", feed ?? [], more) { How = how };
    }

    static async Task<object> Ask<T>(Func<Task<T>> what)
    {
        try { return new { ok = true, data = await what() }; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return new { ok = false }; }
    }

    /// <summary>Plays what a link to YouTube leads to, without keeping it.</summary>
    async Task<object> Follow(string text)
    {
        try
        {
            if (InnerTube.Link(text) is not var (video, list)) return new { ok = false, why = "nhot chưa đọc được link này." };
            var (_, tracks, at) = await tube.Follow(video, list);
            if (tracks.Count == 0) return new { ok = false, why = "Không mở được link này. Video có thể đã bị gỡ hoặc đang để riêng tư." };
            Queue.Play(tracks, at); Start(); return new { ok = true, count = tracks.Count };
        }
        catch (FormatException e) { return new { ok = false, why = e.Message }; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return new { ok = false, why = "Không mở được link này. Kiểm tra mạng rồi thử lại." }; }
    }

    async Task<object> Import(string text)
    {
        importing?.Cancel();
        var mine = importing = new();
        try
        {
            var list = await importer.Import(text, new Progress<(int Done, int Of)>(p => { if (!mine.IsCancellationRequested) Post(new { t = "import", done = p.Done, of = p.Of }); }), mine.Token);
            if (list.Tracks.Count == 0) return new { ok = false, why = "Không tìm thấy bài nào trong danh sách này." };
            Lib.Data.Playlists.Add(list); Lib.Save();
            // A link to YouTube is pasted to be heard.
            if (InnerTube.Link(text) is var (video, _)) { Queue.Play(list.Tracks, Math.Max(0, list.Tracks.FindIndex(t => t.Id == video))); Start(); return new { ok = true, id = list.Id, count = list.Tracks.Count, plays = true }; }
            return new { ok = true, id = list.Id, count = list.Tracks.Count };
        }
        catch (OperationCanceledException) when (mine.IsCancellationRequested) { return new { ok = false, why = "" }; }
        catch (FormatException e) { return new { ok = false, why = e.Message }; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or UriFormatException or InvalidOperationException)
        { return new { ok = false, why = "Không mở được link này. Kiểm tra mạng và xem playlist có đang để công khai không." }; }
    }

    async Task Set(string k, JsonElement v)
    {
        bool B() => v.ValueKind == JsonValueKind.True;
        double N() => v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        var s = Settings;
        switch (k)
        {
            case "dark": s.Dark = B(); break;
            case "crossfade": s.Crossfade = Math.Clamp(N(), 0, 12); break;
            case "volume": s.Volume = Math.Clamp(N(), 0, 1); player.Volume(s.Volume); break;
            case "lyricOffset": // how far off the words are is another matter in every song
                s.LyricOffset = Math.Clamp(N(), -10, 10);
                if (Track is { } sung) { if (s.LyricOffset == 0) Lib.Data.LyricOffsets.Remove(SongKey(sung)); else Lib.Data.LyricOffsets[SongKey(sung)] = s.LyricOffset; }
                break;
            case "monitor": s.Monitor = (int)N(); break;
            case "barLeft": s.BarLeft = B(); break;
            case "coverColors": s.CoverColors = B(); dressedFor += "!"; break;
            case "barShift": s.BarShift = Math.Clamp(N(), 0, 1600); break;
            case "appWidth": s.AppWidth = Math.Clamp(N(), 0, 10000); break;
            case "appHeight": s.AppHeight = Math.Clamp(N(), 0, 10000); break;
            case "barWidth": s.BarWidth = Math.Clamp(N(), 200, 640); break;
            case "notifications": s.Notifications = B(); break;
            case "barOn": s.BarOn = B(); break;
            case "barDrag": s.BarDrag = B(); break;
            case "barHide": s.BarHide = B(); break;
            case "theme": if (v.GetString() is "auto" or "noel" or "tet" or "none") s.Theme = v.GetString()!; break;
            case "pet": if (v.GetString() is "cat" or "dog" or "goat" or "dragon" or "none") s.Pet = v.GetString()!; break;
            case "barLyrics": s.BarLyrics = B(); break;
            case "barDisc": s.BarDisc = B(); break;
            case "noticeApp": s.NoticeApp = B(); break;
            case "noticeText": s.NoticeText = B(); break;
            case "noticeSystem": s.NoticeSystem = B(); break;
            case "noticeCopy": s.NoticeCopy = B(); break;
            case "noticeBuds": s.NoticeBuds = B(); break;
            case "noticeVolume": s.NoticeVolume = B(); break;
            case "noticePicture": s.NoticePicture = B(); break;
            case "noticeReply": s.NoticeReply = B(); break;
            case "hideBanners": s.HideBanners = B(); Shell?.Invoke("banners", v); break;
            case "quiet": s.Quiet = B(); Toast(s.Quiet ? "Im lặng: thông báo sẽ chờ bạn" : "Đã bật lại thông báo"); break;
            case "downloads": s.Downloads = B(); break;
            case "clipboard": s.Clipboard = B(); break;
            case "calendarUrl": s.CalendarUrl = (v.GetString() ?? "").Trim().Replace("webcal://", "https://"); break;
            case "city":
                var city = (v.GetString() ?? "").Trim();
                if (city.Length == 0) { s.City = Sky = ""; s.Lat = s.Lon = null; break; }
                try
                {
                    if (await weather.Locate(city) is not { } at) { Toast("Không thấy thành phố này"); return; }
                    (s.City, s.Lat, s.Lon) = at; rainChecked = default; Toast("Sẽ báo khi sắp mưa ở " + s.City);
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { Toast("Chưa tra được thành phố, thử lại sau nhé"); return; }
                break;
        }
        Lib.Save();
    }
}
