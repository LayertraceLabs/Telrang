using System.Globalization;
using System.Text;
using Telrang.Core.Polls;

namespace Telrang.Core.Calendar;

/// <summary>
/// When a calendar event takes place: a whole day (<see cref="AllDay"/>, <see cref="StartDate"/> inclusive to
/// <see cref="EndDate"/> exclusive, no zone) or two UTC instants.
/// </summary>
public sealed record EventTimes(bool AllDay, DateOnly StartDate, DateOnly EndDate, DateTime StartUtc, DateTime EndUtc)
{
    /// <summary>A time without an end lasts this long (DESIGN.md §35.1).</summary>
    public static readonly TimeSpan DefaultLength = TimeSpan.FromHours(1);

    /// <summary>
    /// The times of a dates option (DESIGN.md §35.1): a whole-day option is an all-day event; a slot is its wall-clock start
    /// and end in <paramref name="zone"/> (the poll's), converted to UTC; a start without an end lasts one hour. A wall-clock
    /// time the zone skips (the spring-forward gap) moves forward to the first one that exists; one it repeats is the first.
    /// Null for an option without a date, and for one at the edge of the calendar that has no UTC time or next day.
    /// </summary>
    public static EventTimes? For(PollOption option, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(option);
        ArgumentNullException.ThrowIfNull(zone);
        if (option.Date is not { } date) return null;
        try
        {
            if (option.Start is not { } start) return new EventTimes(true, date, date.AddDays(1), default, default);
            var startUtc = ToUtc(date.ToDateTime(start, DateTimeKind.Unspecified), zone);
            var endUtc = option.End is { } end && end > start
                ? ToUtc(date.ToDateTime(end, DateTimeKind.Unspecified), zone)
                : startUtc + DefaultLength;
            if (endUtc <= startUtc) endUtc = startUtc + DefaultLength;
            return new EventTimes(false, date, date, startUtc, endUtc);
        }
        catch (ArgumentException)
        {
            return null; // at the edge of the calendar (year 1 or 9999): no event can be written
        }
    }

    /// <summary>A wall-clock time in <paramref name="zone"/> as UTC; a skipped time moves forward to the first valid one.</summary>
    public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        for (var i = 0; i < 16 && zone.IsInvalidTime(local); i++) local = local.AddMinutes(15);
        if (zone.IsAmbiguousTime(local))
        {
            // The first of the two (daylight time, the larger offset).
            var offset = zone.GetAmbiguousTimeOffsets(local).Max();
            return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
        }
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}

/// <summary>One event of a calendar file.</summary>
/// <param name="Uid">Stable per thing described, so a changed event replaces the earlier one in a calendar.</param>
/// <param name="Sequence">How often the event changed (never lower than an earlier file of the same <paramref name="Uid"/>).</param>
/// <param name="StampUtc">When the file was made.</param>
/// <param name="Url">A link written as the event's URL; null for none.</param>
public sealed record CalendarEvent(string Uid, int Sequence, DateTime StampUtc, string Summary, string Description, string? Url, EventTimes Times);

/// <summary>
/// A hand-written iCalendar file (RFC 5545) of one <c>VEVENT</c> (DESIGN.md §35.1, no package): text values escaped,
/// lines folded at 75 octets of UTF-8 (never inside a character), CRLF line ends.
/// </summary>
public static class CalendarFile
{
    public const string ContentType = "text/calendar; charset=utf-8";
    public const string ProductId = "-//Telrang//Final date//EN";

    /// <summary>Most octets of one line before the line break (RFC 5545 §3.1).</summary>
    public const int MaxLineOctets = 75;

    public static string Write(CalendarEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var lines = new List<string>
        {
            "BEGIN:VCALENDAR",
            "VERSION:2.0",
            "PRODID:" + ProductId,
            "CALSCALE:GREGORIAN",
            "METHOD:PUBLISH",
            "BEGIN:VEVENT",
            "UID:" + Escape(e.Uid),
            "SEQUENCE:" + Math.Max(0, e.Sequence).ToString(CultureInfo.InvariantCulture),
            "DTSTAMP:" + Utc(e.StampUtc),
        };
        if (e.Times.AllDay)
        {
            lines.Add("DTSTART;VALUE=DATE:" + Date(e.Times.StartDate));
            lines.Add("DTEND;VALUE=DATE:" + Date(e.Times.EndDate));
        }
        else
        {
            lines.Add("DTSTART:" + Utc(e.Times.StartUtc));
            lines.Add("DTEND:" + Utc(e.Times.EndUtc));
        }
        lines.Add("SUMMARY:" + Escape(e.Summary));
        if (e.Description.Length > 0) lines.Add("DESCRIPTION:" + Escape(e.Description));
        if (e.Url is { Length: > 0 } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            lines.Add("URL:" + uri.AbsoluteUri);
        lines.Add("TRANSP:OPAQUE");
        lines.Add("END:VEVENT");
        lines.Add("END:VCALENDAR");

        var sb = new StringBuilder();
        foreach (var line in lines)
            foreach (var part in Fold(line)) sb.Append(part).Append("\r\n");
        return sb.ToString();
    }

    /// <summary>
    /// A TEXT value (RFC 5545 §3.3.11): backslash, semicolon and comma escaped, every line break as <c>\n</c>, other control
    /// characters dropped (they are not allowed in a value).
    /// </summary>
    public static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var sb = new StringBuilder(text.Length + 8);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '\\': sb.Append(@"\\"); break;
                case ';': sb.Append(@"\;"); break;
                case ',': sb.Append(@"\,"); break;
                case '\r':
                    if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                    sb.Append(@"\n");
                    break;
                case '\n': sb.Append(@"\n"); break;
                case '\t': sb.Append(c); break;
                default:
                    if (!char.IsControl(c)) sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// One content line folded (RFC 5545 §3.1): parts of at most <see cref="MaxLineOctets"/> octets of UTF-8, every part after
    /// the first starting with a space (which counts); a character (a surrogate pair included) is never split.
    /// </summary>
    public static IReadOnlyList<string> Fold(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var parts = new List<string>();
        var current = new StringBuilder();
        var octets = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            var size = rune.Utf8SequenceLength;
            if (octets + size > MaxLineOctets)
            {
                parts.Add(current.ToString());
                current.Clear().Append(' ');
                octets = 1;
            }
            current.Append(rune.ToString());
            octets += size;
        }
        parts.Add(current.ToString());
        return parts;
    }

    private static string Utc(DateTime t) =>
        DateTime.SpecifyKind(t, DateTimeKind.Utc).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string Date(DateOnly d) => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
}
