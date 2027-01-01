using System.Globalization;

namespace Nhot.Core;

public static class Seasons
{
    /// <summary>"auto" means Christmas in December, and Tết from two weeks before until ten days after.</summary>
    public static string Of(string theme, DateTime day)
    {
        if (theme is "noel" or "tet") return theme;
        if (theme != "auto") return "";
        if (day.Month == 12) return "noel";
        var days = (day.Date - Tet(day.Year)).TotalDays;
        return days is >= -14 and <= 10 ? "tet" : "";
    }

    /// <summary>The first day of the lunar year.</summary>
    public static DateTime Tet(int year) => new ChineseLunisolarCalendar().ToDateTime(year, 1, 1, 0, 0, 0, 0);
}
