namespace Nhot.Core;

public enum Repeat { Off, All, One }

/// <summary>What is playing and what comes after it. The listener's picks go first, suggestions when those run out.</summary>
public class PlayQueue(Random? random = null)
{
    readonly Random rng = random ?? Random.Shared;
    readonly List<Track> past = [];
    List<Track>? unshuffled;
    public Track? Current { get; private set; }
    public List<Track> Next { get; private set; } = [];
    public List<Track> Suggested { get; private set; } = [];
    public Repeat Repeat { get; set; }
    public bool Shuffled => unshuffled != null;
    public event Action? Changed;

    public void Play(IEnumerable<Track> tracks, int at = 0)
    {
        var all = tracks.ToList();
        if (all.Count == 0) return;
        at = Math.Clamp(at, 0, all.Count - 1);
        Remember();
        Current = all[at];
        var shuffle = Shuffled;
        unshuffled = null;
        Next = all.Skip(at + 1).ToList();
        if (shuffle) { Next.AddRange(all.Take(at)); SetShuffle(true); }
        Suggested = [];
        Changed?.Invoke();
    }

    /// <summary>Plays one track at once and leaves what was lined up as it is.</summary>
    public void PlayNow(Track t)
    {
        Remember();
        Current = t with { Reason = "" };
        Suggested.RemoveAll(x => x.Id == t.Id);
        Changed?.Invoke();
    }

    /// <summary>Jumps to a place in the line; what stood before it is skipped.</summary>
    public void Jump(int i)
    {
        if (i < 0 || i >= Next.Count) return;
        Remember();
        Current = Next[i];
        foreach (var t in Next.Take(i + 1)) unshuffled?.Remove(t);
        Next.RemoveRange(0, i + 1);
        Changed?.Invoke();
    }

    public void Restore(Track t, IEnumerable<Track> next) { Current = t; Next = [.. next]; Changed?.Invoke(); }

    public void Add(Track t) { Next.Add(t); unshuffled?.Add(t); Changed?.Invoke(); }
    public void AddNext(Track t) { Next.Insert(0, t); unshuffled?.Insert(0, t); Changed?.Invoke(); }
    public void Remove(Track t) { Next.Remove(t); unshuffled?.Remove(t); Changed?.Invoke(); }
    public void Clear() { Next.Clear(); unshuffled?.Clear(); Changed?.Invoke(); }
    public void Suggest(IEnumerable<Track> tracks) { Suggested = tracks.ToList(); Changed?.Invoke(); }

    public void Move(Track t, int to)
    {
        if (!Next.Remove(t)) return;
        Next.Insert(Math.Clamp(to, 0, Next.Count), t);
        Changed?.Invoke();
    }

    /// <summary>The track that would follow, without moving to it. Byhand: the listener pressed next, so repeat-one lets go.</summary>
    public Track? Peek(bool byHand = false)
    {
        if (Repeat == Repeat.One && !byHand) return Current;
        if (Next.Count > 0) return Next[0];
        if (Repeat == Repeat.All) return past.FirstOrDefault() ?? Current;
        return Suggested.FirstOrDefault();
    }

    public Track? Advance(bool byHand = false)
    {
        var t = Peek(byHand);
        if (t == null || (Repeat == Repeat.One && !byHand)) return t;
        if (Next.Count > 0) { Remember(); Take(t); }
        else if (Repeat == Repeat.All)
        {
            // Round again: everything heard, in the order it was heard.
            Remember();
            Next = past.Skip(1).ToList();
            past.Clear();
        }
        else { Remember(); Suggested.Remove(t); }
        Current = t with { Reason = "" };
        Changed?.Invoke();
        return Current;
    }

    public Track? Back()
    {
        if (past.Count == 0) return Current;
        if (Current != null) Next.Insert(0, Current);
        Current = past[^1];
        past.RemoveAt(past.Count - 1);
        Changed?.Invoke();
        return Current;
    }

    public void SetShuffle(bool on)
    {
        if (on && !Shuffled) { unshuffled = [.. Next]; Next = [.. Next.OrderBy(_ => rng.Next())]; }
        else if (!on && unshuffled != null) { Next = [.. unshuffled.Where(Next.Contains)]; unshuffled = null; }
        Changed?.Invoke();
    }

    void Take(Track t) { Next.RemoveAt(0); unshuffled?.Remove(t); }
    void Remember() { if (Current != null) { past.Add(Current); if (past.Count > 200) past.RemoveAt(0); } }
}
