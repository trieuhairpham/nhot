using System.Net;
using System.Security.Cryptography;
using Nhot.Core;
using Xunit;

public class UpdateTests
{
    sealed class Web(Func<string, (HttpStatusCode, byte[])> f) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) { var (s, b) = f(r.RequestUri!.ToString()); return Task.FromResult(new HttpResponseMessage(s) { Content = new ByteArrayContent(b) }); }
    }
    static readonly byte[] Setup = [1, 2, 3];
    static string Sum => Convert.ToHexString(SHA256.HashData(Setup)).ToLowerInvariant();
    static Updates New(string version, string sum) => new(new(new Web(u => u == "https://raw.githubusercontent.com/a/nhot/main/tai-ve/ban-moi.json"
        ? (HttpStatusCode.OK, System.Text.Encoding.UTF8.GetBytes($$"""{"version":"{{version}}","sha256":"{{sum}}"}"""))
        : u == "https://raw.githubusercontent.com/a/nhot/main/tai-ve/NhotSetup.exe" ? (HttpStatusCode.OK, Setup) : (HttpStatusCode.NotFound, []))), "a/nhot", new(1, 2, 0));

    [Theory, InlineData("1.3.0", true), InlineData("1.2.1", true), InlineData("1.10.0", true), InlineData("1.2.0", false), InlineData("1.1.9", false), InlineData("beta", false)]
    public async Task Only_a_newer_version_counts(string tag, bool found) => Assert.Equal(found, await New(tag, Sum).Check() != null);

    [Fact] public async Task Without_a_checksum_nothing_is_offered() => Assert.Null(await New("9.0.0", "").Check());

    [Fact]
    public async Task Refuses_a_damaged_download()
    {
        var dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var good = New("1.3.0", Sum); Assert.Equal(Setup, File.ReadAllBytes(await good.Fetch((await good.Check())!, dir)));
        var bad = New("1.3.0", new string('0', 64)); var r = (await bad.Check())!;
        await Assert.ThrowsAsync<InvalidDataException>(() => bad.Fetch(r, dir + "b"));
        Directory.Delete(dir, true); Assert.Empty(Directory.GetFiles(dir + "b")); Directory.Delete(dir + "b");
    }

    [Fact] public async Task No_release_yet_is_no_error() => Assert.Null(await new Updates(new(new Web(_ => (HttpStatusCode.NotFound, []))), "a/nhot", new(1, 0)).Check());

    [Theory, InlineData("auto", "2026-12-20", "noel"), InlineData("auto", "2027-01-01", ""), InlineData("auto", "2027-02-01", "tet"), InlineData("auto", "2027-02-06", "tet"), InlineData("auto", "2027-03-01", ""), InlineData("none", "2026-12-20", ""), InlineData("tet", "2026-07-01", "tet")]
    public void Dresses_up_for_the_season(string theme, string day, string want) => Assert.Equal(want, Seasons.Of(theme, DateTime.Parse(day)));
}
