namespace Nhot.Core;

/// <summary>Picks what could come next. The listening history is weighed here, on this machine;
/// YouTube Music is only asked what resembles a song.</summary>
public class Recommender(Library lib, Func<string, CancellationToken, Task<List<Track>>> radio, Random? random = null)
{
    readonly Random rng = random ?? Random.Shared;

    public async Task<List<Track>> Pick(Track? current, IEnumerable<Track> taken, int n = 6, CancellationToken ct = default)
    {
        var seeds = new List<(Track Track, string Why)>();
        if (current != null) seeds.Add((current, "Cùng chất với " + current.Title));
        var often = lib.Most(12).OrderBy(_ => rng.Next()).FirstOrDefault(t => t.Id != current?.Id);
        if (often != null) seeds.Add((often, "Vì bạn hay nghe " + often.Artist));
        var liked = lib.Data.Liked.OrderBy(_ => rng.Next()).FirstOrDefault(t => seeds.All(s => s.Track.Id != t.Id));
        if (liked != null) seeds.Add((liked, "Vì bạn thích " + liked.Artist));

        var lists = await Task.WhenAll(seeds.Select(async s =>
        {
            try { return (await radio(s.Track.Id, ct)).Select(t => t with { Reason = s.Why }).ToList(); }
            catch (HttpRequestException) { return []; }
        }));

        var skip = taken.Select(t => t.Id).ToHashSet();
        if (current != null) skip.Add(current.Id);
        foreach (var t in lib.Recent(25)) skip.Add(t.Id);
        foreach (var (id, when) in lib.Data.Dismissed) if (when > DateTime.Now.AddDays(-30)) skip.Add(id);

        var known = lib.Data.Plays.Values.GroupBy(p => p.Track.Artist).ToDictionary(g => g.Key, g => g.Sum(p => p.Count));
        var pool = lists.SelectMany(l => l.Take(30).Select((t, i) => (Track: t, Rank: i)))
            .Where(x => !skip.Contains(x.Track.Id) && x.Track.Duration is 0 or (> 60 and < 900))
            .Where(x => !skip.Contains(x.Track.Id))
            .GroupBy(x => x.Track.Id)
            .Select(g => (g.First().Track, Score: g.Count() * 1.5 - g.Min(x => x.Rank) * 0.04
                + Math.Log2(1 + known.GetValueOrDefault(g.First().Track.Artist)) * 0.35 + rng.NextDouble() * 0.9))
            .OrderByDescending(x => x.Score).Select(x => x.Track);

        var picks = new List<Track>();
        foreach (var t in pool) // no artist more than twice
            if (picks.Count < n && picks.Count(p => p.Artist == t.Artist) < 2) picks.Add(t);
        // One of them is somebody new.
        var i = picks.FindLastIndex(t => !known.ContainsKey(t.Artist));
        if (i >= 0 && known.Count > 5) picks[i] = picks[i] with { Reason = "Khám phá mới" };
        return picks;
    }

    /// <summary>"Pick again": what was offered stays away for a month.</summary>
    public void Dismiss(IEnumerable<Track> offered)
    {
        foreach (var t in offered) lib.Data.Dismissed[t.Id] = DateTime.Now;
        foreach (var old in lib.Data.Dismissed.Where(d => d.Value < DateTime.Now.AddDays(-30)).Select(d => d.Key).ToList()) lib.Data.Dismissed.Remove(old);
        lib.Save();
    }
}
