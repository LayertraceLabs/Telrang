using System.Text;
using Telrang.Core.Calendar;
using Telrang.Core.Polls;

namespace Telrang.Core.Tests;

/// <summary>The final date of a dates question (DESIGN.md §35.1): stored picks and the calendar file.</summary>
public class FinalDatesTests
{
    private static PollQuestion DatesQuestion(string key, params PollOption[] options) => new(key, PollType.Dates, options);

    private static PollOption Slot(string key, int day, TimeOnly? start = null, TimeOnly? end = null) =>
        new(key, key, "") { Date = new DateOnly(2026, 11, day), Start = start, End = end };

    private static PollDefinition Poll(params PollQuestion[] questions) => new("Dinner", "", questions);

    [Fact]
    public void Parse_reads_question_and_option_keys_and_skips_anything_else()
    {
        var picks = FinalDates.Parse("""{"q1": "2026-11-05-19-00", "q2": 3, "q3": "", "q4": null, "": "x", "q5": "b"}""");
        Assert.Equal(new Dictionary<string, string> { ["q1"] = "2026-11-05-19-00", ["q5"] = "b" }, picks);
        Assert.Empty(FinalDates.Parse(null));
        Assert.Empty(FinalDates.Parse(""));
        Assert.Empty(FinalDates.Parse("not json"));
        Assert.Empty(FinalDates.Parse("[\"q1\"]"));
        Assert.Empty(FinalDates.Parse("{\"q1\": \"" + new string('a', 600) + "\"}"));
    }

    [Fact]
    public void Serialize_round_trips_in_key_order_and_is_null_without_picks()
    {
        Assert.Null(FinalDates.Serialize(FinalDates.None));
        var json = FinalDates.Serialize(new Dictionary<string, string> { ["q3"] = "b", ["q1"] = "a" });
        Assert.Equal("""{"q1":"a","q3":"b"}""", json);
        Assert.Equal(new Dictionary<string, string> { ["q1"] = "a", ["q3"] = "b" }, FinalDates.Parse(json));
    }

    [Fact]
    public void Valid_keeps_only_picks_of_an_existing_option_of_a_dates_question()
    {
        var d = Poll(
            DatesQuestion("q1", Slot("a", 5), Slot("b", 6)),
            new PollQuestion("q2", PollType.Choice, [new PollOption("x", "X", "")]),
            DatesQuestion("q3", Slot("c", 7)));
        var picks = new Dictionary<string, string> { ["q1"] = "b", ["q2"] = "x", ["q3"] = "gone", ["q9"] = "a" };
        Assert.Equal(new Dictionary<string, string> { ["q1"] = "b" }, FinalDates.Valid(d, picks));
        Assert.Equal("b", FinalDates.Option(d.Questions[0], picks)!.Key);
        Assert.Null(FinalDates.Option(d.Questions[1], picks)); // not a dates question
        Assert.Null(FinalDates.Option(d.Questions[2], picks)); // the option is gone
    }

    private static readonly TimeZoneInfo Amsterdam = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");

    [Fact]
    public void A_whole_day_is_an_all_day_event_of_that_day()
    {
        var t = EventTimes.For(Slot("a", 5), Amsterdam)!;
        Assert.True(t.AllDay);
        Assert.Equal(new DateOnly(2026, 11, 5), t.StartDate);
        Assert.Equal(new DateOnly(2026, 11, 6), t.EndDate); // exclusive
    }

    [Fact]
    public void A_slot_is_written_in_utc_from_the_polls_zone()
    {
        // 19:00–21:00 in Amsterdam in November (UTC+1) is 18:00–20:00 UTC.
        var t = EventTimes.For(Slot("a", 5, new TimeOnly(19, 0), new TimeOnly(21, 0)), Amsterdam)!;
        Assert.False(t.AllDay);
        Assert.Equal(new DateTime(2026, 11, 5, 18, 0, 0, DateTimeKind.Utc), t.StartUtc);
        Assert.Equal(new DateTime(2026, 11, 5, 20, 0, 0, DateTimeKind.Utc), t.EndUtc);
    }

    [Fact]
    public void A_time_without_an_end_lasts_one_hour()
    {
        var t = EventTimes.For(Slot("a", 5, new TimeOnly(19, 30)), TimeZoneInfo.Utc)!;
        Assert.Equal(new DateTime(2026, 11, 5, 19, 30, 0, DateTimeKind.Utc), t.StartUtc);
        Assert.Equal(new DateTime(2026, 11, 5, 20, 30, 0, DateTimeKind.Utc), t.EndUtc);
    }

    [Fact]
    public void A_time_the_zone_skips_moves_forward_and_a_repeated_one_is_the_first()
    {
        // 2026-03-29 02:30 does not exist in Amsterdam (02:00 → 03:00): 03:00 CEST = 01:00 UTC.
        var skipped = CalendarTimesOf(new DateTime(2026, 3, 29, 2, 30, 0));
        Assert.Equal(new DateTime(2026, 3, 29, 1, 0, 0, DateTimeKind.Utc), skipped);
        // 2026-10-25 02:30 happens twice: the first (CEST, UTC+2) is 00:30 UTC.
        var repeated = CalendarTimesOf(new DateTime(2026, 10, 25, 2, 30, 0));
        Assert.Equal(new DateTime(2026, 10, 25, 0, 30, 0, DateTimeKind.Utc), repeated);

        static DateTime CalendarTimesOf(DateTime local) => EventTimes.ToUtc(local, Amsterdam);
    }

    [Fact]
    public void An_option_without_a_date_has_no_times()
    {
        Assert.Null(EventTimes.For(new PollOption("a", "A", ""), TimeZoneInfo.Utc));
    }

    [Fact]
    public void An_option_at_the_edge_of_the_calendar_has_no_times()
    {
        Assert.Null(EventTimes.For(new PollOption("a", "A", "") { Date = DateOnly.MaxValue }, Amsterdam));
        Assert.Null(EventTimes.For(new PollOption("a", "A", "") { Date = DateOnly.MaxValue, Start = new TimeOnly(23, 30) }, TimeZoneInfo.Utc));
    }

    private static CalendarEvent Event(EventTimes times, string summary = "Team dinner", string description = "https://vote.example.com/p/abc") =>
        new("abc-q1@telrang", 2, new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc), summary, description, description, times);

    [Fact]
    public void The_file_is_one_event_with_crlf_line_ends()
    {
        var ics = CalendarFile.Write(Event(EventTimes.For(Slot("a", 5, new TimeOnly(19, 0), new TimeOnly(21, 0)), Amsterdam)!));
        Assert.Equal(
            "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Telrang//Final date//EN\r\nCALSCALE:GREGORIAN\r\nMETHOD:PUBLISH\r\n" +
            "BEGIN:VEVENT\r\nUID:abc-q1@telrang\r\nSEQUENCE:2\r\nDTSTAMP:20261101T120000Z\r\n" +
            "DTSTART:20261105T180000Z\r\nDTEND:20261105T200000Z\r\nSUMMARY:Team dinner\r\n" +
            "DESCRIPTION:https://vote.example.com/p/abc\r\nURL:https://vote.example.com/p/abc\r\nTRANSP:OPAQUE\r\n" +
            "END:VEVENT\r\nEND:VCALENDAR\r\n", ics);
        Assert.DoesNotContain("\n", ics.Replace("\r\n", ""));
    }

    [Fact]
    public void An_all_day_event_uses_dates()
    {
        var ics = CalendarFile.Write(Event(EventTimes.For(Slot("a", 30), Amsterdam)!));
        Assert.Contains("\r\nDTSTART;VALUE=DATE:20261130\r\nDTEND;VALUE=DATE:20261201\r\n", ics);
        Assert.DoesNotContain("T000000", ics);
    }

    [Theory]
    [InlineData("a,b;c\\d", @"a\,b\;c\\d")]
    [InlineData("line 1\r\nline 2\nline 3\rend", @"line 1\nline 2\nline 3\nend")]
    [InlineData("tab\there\u0007bell", "tab\there" + "bell")]
    [InlineData("Ünïcødé ✓", "Ünïcødé ✓")]
    public void Text_is_escaped(string text, string expected) => Assert.Equal(expected, CalendarFile.Escape(text));

    [Fact]
    public void A_summary_with_special_characters_is_escaped_in_the_file()
    {
        var ics = CalendarFile.Write(Event(EventTimes.For(Slot("a", 5), Amsterdam)!, summary: "Dinner, drinks; more\nfun"));
        Assert.Contains("\r\nSUMMARY:Dinner\\, drinks\\; more\\nfun\r\n", ics);
    }

    [Fact]
    public void Long_lines_fold_at_75_octets_without_splitting_a_character()
    {
        var summary = string.Concat(Enumerable.Repeat("Zoë 🎉 dîner ", 20));
        var ics = CalendarFile.Write(Event(EventTimes.For(Slot("a", 5), Amsterdam)!, summary: summary));
        var lines = ics.Split("\r\n");
        Assert.All(lines, l => Assert.True(Encoding.UTF8.GetByteCount(l) <= CalendarFile.MaxLineOctets, $"{Encoding.UTF8.GetByteCount(l)}: {l}"));
        // Unfolding (drop every CRLF + space) gives the line back; no replacement character from a split sequence.
        var unfolded = ics.Replace("\r\n ", "");
        Assert.Contains("SUMMARY:" + CalendarFile.Escape(summary) + "\r\n", unfolded);
        Assert.DoesNotContain('�', ics);
        var folded = lines.SkipWhile(l => !l.StartsWith("SUMMARY:", StringComparison.Ordinal)).Skip(1).First();
        Assert.StartsWith(" ", folded);
    }

    [Fact]
    public void Fold_counts_the_leading_space_and_keeps_short_lines_whole()
    {
        Assert.Equal(["SUMMARY:x"], CalendarFile.Fold("SUMMARY:x"));
        var parts = CalendarFile.Fold(new string('a', 75 + 74 + 10));
        Assert.Equal([75, 75, 11], parts.Select(p => p.Length));
        Assert.All(parts.Skip(1), p => Assert.StartsWith(" ", p));
        // A 4-octet character at the boundary goes to the next line whole.
        var emoji = CalendarFile.Fold(new string('a', 73) + "🎉");
        Assert.Equal(new string('a', 73), emoji[0]);
        Assert.Equal(" 🎉", emoji[1]);
    }

    [Fact]
    public void A_url_that_is_not_http_is_left_out()
    {
        var ics = CalendarFile.Write(Event(EventTimes.For(Slot("a", 5), Amsterdam)!, description: "javascript:alert(1)"));
        Assert.DoesNotContain("\r\nURL:", ics);
    }
}
