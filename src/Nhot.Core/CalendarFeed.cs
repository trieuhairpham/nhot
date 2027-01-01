using System.Text.RegularExpressions;

namespace Nhot.Core;

public record Meeting(string Title, DateTime Start, string Link);

/// <summary>Reads an ICS calendar for what starts soon.</summary>
public static partial class CalendarFeed
{
    [GeneratedRegex(@"https://(?:meet\.google\.com/|[\w.-]*zoom\.us/|teams\.microsoft\.com/|teams\.live\.com/|[\w.-]*webex\.com/)[^\s<>""\\]+")]
    private static partial Regex MeetingLink();

    public static List<Meeting> Between(string ics, DateTime from, DateTime to)
    {
        var all = Ical.Net.CalendarCollection.Load(ics);
        return all.SelectMany(c => c.GetOccurrences<Ical.Net.CalendarComponents.CalendarEvent>(from.AddDays(-1), to.AddDays(1)))
            .Select(o => (At: o.Period.StartTime, Event: (Ical.Net.CalendarComponents.CalendarEvent)o.Source))
            .Where(x => x.At.HasTime && x.Event.Status != "CANCELLED")
            .Select(x => new Meeting(x.Event.Summary ?? "Cuộc họp", x.At.AsSystemLocal,
                MeetingLink().Match(string.Join("\n", x.Event.Location, x.Event.Url?.ToString(), x.Event.Description)).Value))
            .Where(m => m.Start >= from && m.Start < to).OrderBy(m => m.Start).ToList();
    }
}
