using Nhot.Core;
using Xunit;

public class DeckTests
{
    /// <summary>A page that plays from the moment it is opened until it is killed, and ignores everything else.</summary>
    class Stubborn(List<Stubborn> all) : IPage
    {
        public string Video = ""; public bool Dead, Quiet; public List<string> Told = [];
        public bool Muted { set => Quiet = value; }
        public bool Watched; public bool Seen { set => Watched = value; }
        public event Action<PageReport>? Said; public event Action<string>? Failed;
        public void Go(string v) { Video = v; all.Add(this); }
        public void Run(string s) => Told.Add(s);
        public void Kill() => Dead = true;
        public void Say(double at = 1, bool own = true) => Said?.Invoke(new(at, 200, true, false, false, own));
        public void Fail() => Failed?.Invoke("x");
    }

    readonly List<Stubborn> all = []; readonly Decks d; readonly List<PlayerStatus> heard = [];
    static Track T(string id) => new(id, id, "", "", "", 200);
    public DeckTests() { d = new(() => new Stubborn(all)); d.Report += heard.Add; }
    IEnumerable<string> Audible => all.Where(p => !p.Dead && !p.Quiet).Select(p => p.Video);

    [Fact] public void The_song_that_plays_is_the_one_watched()
    {
        IEnumerable<string> Seen() => all.Where(p => !p.Dead && p.Watched).Select(p => p.Video);
        d.Play(T("a"), 0, 0); Assert.Empty(Seen()); d.Watch(true); Assert.Equal(["a"], Seen());
        all[^1].Say(); d.Cue(T("b")); Assert.Equal(["a"], Seen());
        d.Play(T("b"), 0, 8); Assert.True(d.Fading); Assert.Equal(["b"], Seen());
        d.Play(T("c"), 0, 0); Assert.Equal(["c"], Seen()); d.Watch(false); Assert.Empty(Seen());
    }

    [Fact] public void Next_pressed_again_and_again_leaves_one_song()
    {
        for (var i = 0; i < 30; i++)
        {
            d.Play(T("s" + i), 0, 0);
            Assert.Equal(["s" + i], Audible);
            if (i % 3 == 0) all[^1].Say();
            if (i % 5 == 0) d.Cue(T("cue" + i));
            Assert.Equal(["s" + i], Audible);
            d.Tick();
        }
        Assert.Single(all, p => !p.Dead);
    }

    [Fact] public void Next_during_a_fade_ends_both()
    {
        d.Play(T("a"), 0, 0); all[0].Say();
        d.Cue(T("b")); d.Play(T("b"), 0, 6); Assert.Equal(2, all.Count); all[1].Say();
        for (var i = 0; i < 10; i++) d.Tick();
        Assert.Equal(["a", "b"], Audible);
        d.Play(T("c"), 0, 0);
        Assert.Equal(["c"], Audible);
    }

    [Fact] public void A_fade_ends_with_one_song()
    {
        d.Play(T("a"), 0, 0); all[0].Say(); d.Play(T("b"), 0, 2); all[1].Say();
        for (var i = 0; i < 25; i++) d.Tick();
        Assert.Equal(["b"], Audible); Assert.True(all[0].Dead); Assert.Contains("volume = 80", all[1].Told[^1]);
    }

    [Fact] public void A_dead_page_is_not_listened_to()
    {
        d.Play(T("a"), 0, 0); d.Play(T("b"), 0, 0); heard.Clear();
        all[0].Say(150); all[0].Fail();
        Assert.Empty(heard);
        all[1].Say(3); Assert.Equal("b", heard[0].Id);
    }

    [Fact] public void Orders_given_before_the_page_listens_are_kept()
    {
        d.Play(T("a"), 40, 0); d.Volume(0.5); d.Pause();
        Assert.Empty(all[0].Told); all[0].Say(0, own: false);
        Assert.Contains("volume = 50", all[0].Told[0]); Assert.Contains("play = false", all[0].Told[0]); Assert.Contains("seek = 40", all[0].Told[0]);
    }

    [Fact] public void Stopping_silences_everything() { d.Play(T("a"), 0, 0); d.Cue(T("b")); d.Stop(); Assert.All(all, p => Assert.True(p.Dead)); }
}
