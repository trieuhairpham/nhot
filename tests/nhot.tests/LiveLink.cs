using Nhot.Core;
using Xunit;
using Xunit.Abstractions;

/// <summary>Against YouTube itself, with NHOT_LIVE=1 only.</summary>
public class LiveLink(ITestOutputHelper log)
{
    [Fact] public async Task Reads_a_mix_from_a_short_link()
    {
        if (Environment.GetEnvironmentVariable("NHOT_LIVE") != "1") return;
        var (v, l) = InnerTube.Link("https://youtu.be/XYzWM2MFGwg?list=RDgBACwYxyheg")!.Value;
        var (name, tracks, at) = await new InnerTube(new HttpClient()).Follow(v, l);
        log.WriteLine($"{name}: {tracks.Count}, bắt đầu {at} {tracks.ElementAtOrDefault(at)?.Title}");
        Assert.True(tracks.Count > 20); Assert.NotEqual("YouTube", name); Assert.Equal(v, tracks[at].Id);
    }
}
