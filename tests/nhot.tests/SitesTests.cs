using Nhot.Core;
using Xunit;

public class SitesTests
{
    static Outside Page(string title, string artist = "", string app = "Edge", string cover = "") => Sites.Dress(new(app, title, artist, "", 1, 80, true, cover));

    [Theory]
    [InlineData("Instagram", "Instagram", "")]
    [InlineData("(3) Instagram", "Instagram", "")]
    [InlineData("Mai Anh on Instagram: \"Đà Lạt hôm nay\"", "Đà Lạt hôm nay", "Mai Anh")]
    [InlineData("Mai Anh trên Instagram: “Đà Lạt hôm nay”", "Đà Lạt hôm nay", "Mai Anh")]
    [InlineData("Mai Anh (@maianh) • Instagram reel", "Mai Anh (@maianh)", "Instagram")]
    [InlineData("Bà nội nấu ăn | Facebook", "Bà nội nấu ăn", "Facebook")]
    [InlineData("mèo con #meo | TikTok", "mèo con #meo", "TikTok")]
    [InlineData("TikTok - Make Your Day", "TikTok", "")]
    [InlineData("An on X: \"xin chào\" / X", "xin chào", "An")]
    [InlineData("game thủ - Twitch", "game thủ", "Twitch")]
    public void A_page_without_a_picture_gets_its_logo(string title, string what, string who)
    {
        var o = Page(title); Assert.Equal(what, o.Title); Assert.Equal(who, o.Artist); Assert.StartsWith("data:image/png;base64,", o.Cover);
    }

    [Fact] public void The_address_tells_the_site_too() { var o = Page("Một video hay", "www.instagram.com"); Assert.Equal(("Một video hay", "Instagram"), (o.Title, o.Artist)); Assert.NotEmpty(o.Cover); }

    [Theory]
    [InlineData("Bài hát X", "Ca sĩ", "Edge", "")]
    [InlineData("Instagram", "", "Spotify", "")]
    [InlineData("Mai Anh • Instagram reel", "", "Edge", "ảnh của trang")]
    [InlineData("Chuyện Facebook và tôi", "", "Edge", "")]
    public void Everything_else_stays_as_it_was(string title, string artist, string app, string cover) => Assert.Equal(new(app, title, artist, "", 1, 80, true, cover), Page(title, artist, app, cover));
}
