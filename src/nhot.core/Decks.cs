using System.Globalization;

namespace Nhot.Core;

/// <summary>A browser page that plays one song and is then destroyed. Nobody sees it unless its video is being watched.</summary>
public interface IPage
{
    void Go(string video);
    void Run(string script);
    bool Muted { set; }
    bool Seen { set; }
    /// <summary>Destroys the page and everything that sounds in it, at once. It is not asked to leave: a page may refuse that.</summary>
    void Kill();
    event Action<PageReport>? Said;
    event Action<string>? Failed;
}

public record PageReport(double Position, double Duration, bool Playing, bool Ad, bool Ended, bool Own, bool? SignedIn = null, double Rate = 1);

/// <summary>Two places for a song, so that one can fade into the next. Outside of a fade only one of them can be heard.</summary>
public sealed class Decks : IPlayer
{
    readonly Deck a, b;
    Deck on, off;
    double volume = 0.8, fade, faded;
    public bool Fading { get; private set; }
    public event Action<PlayerStatus>? Report;

    public Decks(Func<IPage> page, Func<DateTime>? clock = null)
    {
        on = a = new(page, clock ?? (() => DateTime.UtcNow)); off = b = new(page, clock ?? (() => DateTime.UtcNow));
        a.Report += s => { if (on == a) Report?.Invoke(s); };
        b.Report += s => { if (on == b) Report?.Invoke(s); };
    }

    public void Play(Track t, double at, double over)
    {
        EndFade();
        (on, off) = (off, on); // the other deck may have it ready
        if (over > 0 && off.Playing) { fade = over; faded = 0; Fading = true; } else off.Unload(); // the old song is gone before the new one starts
        on.Volume(Fading ? 0 : volume);
        if (!on.Start(t.Id, at)) on.Load(t.Id, at, play: true);
        Watch(watched);
    }

    bool watched;
    /// <summary>Is the video being watched? Of two songs that overlap it is the new one's. Call it again whenever its place has changed.</summary>
    public void Watch(bool yes) { watched = yes; off.Seen(false); on.Seen(yes); }

    public void Cue(Track t) { if (!Fading) { off.Volume(0); off.Load(t.Id, 0, play: false); } }
    public void Pause() { EndFade(); on.Play(false); }
    public void Resume() => on.Play(true);
    public void Seek(double to) => on.Seek(to);
    public void Volume(double v) { volume = v; if (!Fading) on.Volume(v); }
    public void Stop() { Fading = false; a.Unload(); b.Unload(); }

    /// <summary>Call ten times a second.</summary>
    public void Tick()
    {
        a.Watch(); b.Watch();
        if (!Fading) return;
        // The new song only comes up once it can be heard, or there would be a hole.
        if (!on.Playing && faded == 0) { if (!off.Playing) EndFade(); return; }
        faded += 0.1;
        var x = Math.Min(1, faded / Math.Max(1, fade));
        on.Volume(volume * Math.Sin(x * Math.PI / 2)); // equal power: no dip in the middle
        off.Volume(volume * Math.Cos(x * Math.PI / 2));
        if (x >= 1) EndFade();
    }

    void EndFade() { if (!Fading) return; Fading = false; off.Unload(); on.Volume(volume); }

    sealed class Deck(Func<IPage> make, Func<DateTime> now)
    {
        IPage? page;
        string id = "";
        double level, from; bool wanted, heard;
        DateTime since;
        public bool Playing { get; private set; }
        public event Action<PlayerStatus>? Report;

        public void Load(string track, double at, bool play)
        {
            Unload();
            (id, from, wanted, since) = (track, at, play, now());
            var p = page = make();
            p.Muted = !play; if (seen) p.Seen = true;
            p.Said += r => { if (p == page) Hear(r); };
            p.Failed += e => { if (p == page) Report?.Invoke(new(id, 0, 0, false, Error: e)); };
            p.Go(track);
        }

        /// <summary>Starts what was cued here. False when this deck holds something else.</summary>
        public bool Start(string track, double at)
        {
            if (id != track || page == null) return false;
            from = at;
            if (at > 0) Seek(at);
            Play(true);
            return true;
        }

        public void Unload()
        {
            var old = page;
            page = null; id = ""; wanted = heard = Playing = asked = false;
            old?.Kill();
        }

        public void Play(bool yes) { wanted = yes; since = now(); if (page != null) page.Muted = !yes; Tell(play: true); }
        bool seen;
        public void Seen(bool yes) { if (!yes && !seen) return; seen = yes; if (page != null) page.Seen = yes; }
        public void Volume(double v) { level = v; Tell(volume: true); }
        public void Seek(double to) { from = to; Tell(seek: true); }

        /// <summary>A page that stays silent for too long has failed.</summary>
        public void Watch()
        {
            if (!wanted || page == null || Playing || heard || now() - since < TimeSpan.FromSeconds(25)) return;
            since = now(); Report?.Invoke(new(id, 0, 0, false, Error: "timeout"));
        }

        bool asked;
        void Hear(PageReport r)
        {
            // Its first word: the page listens now, and hears everything it should know.
            if (!asked) { asked = true; Tell(volume: true, play: true, seek: true); }
            Playing = r.Playing;
            if (!r.Own && !r.Ad) return;
            if (Playing) heard = true;
            Report?.Invoke(new(id, r.Position, r.Duration, r.Playing, r.Ad, r.Ended, SignedIn: r.SignedIn, Rate: r.Rate));
        }

        void Tell(bool volume = false, bool play = false, bool seek = false)
        {
            if (!asked) return;
            page?.Run("if (window.__nhot) {" + (volume ? $"__nhot.volume = {(int)Math.Round(level * 100)};" : "") + (play ? $"__nhot.play = {(wanted ? "true" : "false")};" : "")
                + (seek && from > 0 || seek && !play ? $"__nhot.seek = {Math.Max(0.01, from).ToString(CultureInfo.InvariantCulture)};" : "") + "}");
        }
    }
}
