using Telrang.Core.Polls;
using Telrang.Web.Features.Mail;
using Telrang.Web.Features.Voting;

namespace Telrang.Web.Features.Polls;

/// <summary>One final date (DESIGN.md §35.1): the dates question and its picked option.</summary>
public sealed record FinalPick(PollQuestion Question, PollOption Option);

/// <summary>
/// What the pages show of a poll's final dates (DESIGN.md §35.1), cascaded by the vote and results pages to the dates views
/// (the "Final" badge) and, on the owner's results page, the pick buttons of the list view (<see cref="CanPick"/>). The pick
/// buttons submit the results page's one form <see cref="FormId"/> (named form <c>final</c>) with the question and option
/// in their value.
/// </summary>
public sealed class FinalDateView(IReadOnlyDictionary<string, string> picks, bool canPick)
{
    public static readonly FinalDateView None = new(FinalDates.None, false);

    /// <summary>The id of the results page's pick form (the buttons in the rows name it in <c>form</c>).</summary>
    public const string FormId = "final-form";

    /// <summary>The button fields: pick (asks first on an open poll), pick and close (confirmed), clear.</summary>
    public const string PickField = "pick", CloseField = "close", ClearField = "clear";

    /// <summary>Question key and option key of the picks; see <see cref="FinalDates"/>.</summary>
    public IReadOnlyDictionary<string, string> Picks { get; } = picks;

    /// <summary>The viewer is the owner on the results page and may pick, change or clear.</summary>
    public bool CanPick { get; } = canPick;

    /// <summary>The picked option key of <paramref name="questionKey"/>, or null.</summary>
    public string? KeyOf(string questionKey) => Picks.GetValueOrDefault(questionKey);

    /// <summary>A pick button's value: question key and option key.</summary>
    public static string Value(string questionKey, string optionKey) => questionKey + ":" + optionKey;

    /// <summary>Reads <see cref="Value"/>; option keys never hold a colon, question keys neither.</summary>
    public static bool TryRead(string? value, out string questionKey, out string optionKey)
    {
        questionKey = optionKey = "";
        if (value is null) return false;
        var i = value.IndexOf(':', StringComparison.Ordinal);
        if (i <= 0 || i == value.Length - 1) return false;
        questionKey = value[..i];
        optionKey = value[(i + 1)..];
        return true;
    }

    /// <summary>The poll's final dates in question order (stale picks dropped).</summary>
    public static IReadOnlyList<FinalPick> Of(PollDefinition d, string? finalJson)
    {
        var picks = FinalDates.Valid(d, FinalDates.Parse(finalJson));
        if (picks.Count == 0) return [];
        return d.Questions.Select(q => FinalDates.Option(q, picks) is { } o ? new FinalPick(q, o) : null).OfType<FinalPick>().ToList();
    }

    /// <summary>
    /// "Thu 2026-11-05 19:00–21:00 · Europe/Amsterdam": the option in the poll's zone; a whole day has no zone.
    /// </summary>
    public static string Text(PollOption o, string? pollZone) =>
        o.Start is null ? DatesFormat.LongLabel(o) : DatesFormat.LongLabel(o) + " · " + (PollTime.IsKnown(pollZone) ? pollZone : PollTime.Utc);

    /// <summary>The calendar file of a final date (DESIGN.md §35.1), relative to the base (<c>p/{id}/final.ics?q=q3</c>).</summary>
    public static string IcsHref(string encodedId, string questionKey) => $"p/{encodedId}/final.ics?q={Uri.EscapeDataString(questionKey)}";

    /// <summary>
    /// The final dates as mail lines (DESIGN.md §35.1): "Final date: …" (with the question in a poll of several) and the
    /// calendar file's link, one pair per pick; empty without picks.
    /// </summary>
    public static string MailLines(PollDefinition d, IReadOnlyList<FinalPick> picks, string encodedId, string linkBase)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var p in picks)
        {
            sb.Append("Final date");
            if (d.Questions.Count > 1) sb.Append(" (").Append(MailText.Line(BallotService.QuestionLabel(d, p.Question))).Append(')');
            sb.Append(": ").Append(Text(p.Option, d.TimeZone)).Append('\n')
                .Append("Calendar file: ").Append(linkBase).Append(IcsHref(encodedId, p.Question.Key)).Append("\n\n");
        }
        return sb.ToString();
    }
}
