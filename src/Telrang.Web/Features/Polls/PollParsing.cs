using Telrang.Core.Polls;
using Telrang.Web.Features.Settings;

namespace Telrang.Web.Features.Polls;

/// <summary>
/// The validator as the web app uses it: Core's <see cref="PollDraftValidator"/> with the admin's limits (§14.4), plus
/// the checks Core cannot do (the time zone against this host's zone database, the owner's max poll duration). Used by
/// the editor's live preview and re-run by <see cref="PollService"/> on save, so both report the same field errors.
/// </summary>
public static class PollParsing
{
    public static PollLimits LimitsFrom(LimitSettings s) => new(
        TitleMax: s.TitleLength,
        OptionLabelMax: s.OptionLabelLength,
        OptionDescriptionMax: s.OptionDescriptionLength,
        DescriptionMax: s.PollDescriptionLength,
        OptionsMax: s.OptionsPerPoll,
        QuestionsMax: s.QuestionsPerPoll,
        PagesMax: s.PagesPerPoll,
        GroupsMax: s.GroupsPerPoll,
        PromptMax: s.PromptLength,
        HelpMax: s.HelpLength,
        TextAnswerMax: s.TextAnswerLength,
        ResponseTextBytesMax: s.ResponseTextBytes);

    /// <summary>The latest allowed close date for a poll created at <paramref name="createdAt"/> (null = no limit).</summary>
    public static DateOnly? LatestClose(int maxDurationDays, DateTimeOffset createdAt) =>
        maxDurationDays > 0 ? DateOnly.FromDateTime(createdAt.UtcDateTime).AddDays(maxDurationDays) : null;

    /// <summary>A dates option at a wall time the poll's zone skips (the spring clock change).</summary>
    public const string SkippedTime = "That time does not exist on this day (clock change). Pick another time.";

    /// <param name="maxDurationDays">Max poll duration (0 = none): the close date may be at most this many days after
    /// <paramref name="createdAt"/> (now for a new poll).</param>
    /// <param name="existing">On edit: the stored definition (edit rules; its close date is exempt from the duration limit,
    /// so a transferred poll keeps the date it was created with).</param>
    /// <param name="defaultZone">The zone a new poll without one gets (the owner's account zone), for the dates check.</param>
    public static DraftResult Validate(PollDraft draft, PollLimits limits, int maxDurationDays = 0, DateTimeOffset? createdAt = null,
        PollDefinition? existing = null, string? defaultZone = null)
    {
        // The 100-year limit on dates counts from the creation day (today for a new poll).
        var today = DateOnly.FromDateTime((createdAt ?? DateTimeOffset.UtcNow).UtcDateTime);
        var result = PollDraftValidator.Validate(draft, limits, existing, today);
        var extra = new List<DraftError>();
        var closesOn = draft.ClosesOn;
        if (closesOn is { } day && day != existing?.ClosesOn && createdAt is { } created && LatestClose(maxDurationDays, created) is { } latest
            && day > latest)
            extra.Add(new DraftError("closesOn", $"Pick a date on or before {latest:yyyy-MM-dd} (at most {maxDurationDays} days after creation)."));
        var zone = draft.TimeZone?.Trim();
        if (!string.IsNullOrEmpty(zone) && PollRules.TimeZoneOk(zone) && !PollTime.IsKnown(zone))
            extra.Add(new DraftError("timezone", PollRules.InvalidTimeZone(zone)));
        else
        {
            // An empty zone: the stored one on edit, the owner's on create (as PollService fills it in).
            var pollZone = PollTime.Find(string.IsNullOrEmpty(zone) ? existing?.TimeZone ?? defaultZone : zone);
            if (pollZone is not null) SkippedTimes(draft, existing, pollZone, extra);
        }
        if (extra.Count == 0) return result;
        return new DraftResult(null, [.. result.Errors, .. extra]);
    }

    /// <summary>
    /// DESIGN.md §18.1: a dates option's start or end must exist as a wall time in the poll's zone; a time the spring
    /// clock change skips (02:30 in Europe/Amsterdam on its last Sunday in March) would read as one time on the pages and
    /// as another in the calendar file. The autumn hour that occurs twice stays allowed (its first occurrence counts).
    /// On edit an option the stored question already holds with the same day and times is left alone, so a poll stored
    /// before this check can still be edited in everything else.
    /// </summary>
    private static void SkippedTimes(PollDraft draft, PollDefinition? existing, TimeZoneInfo zone, List<DraftError> errors)
    {
        var questions = draft.Questions ?? [];
        for (var qi = 0; qi < questions.Count; qi++)
        {
            if (questions[qi] is not { Type: PollType.Dates, Options: { } options } q) continue;
            var stored = existing?.Questions.FirstOrDefault(s => s.Key == q.Key)
                         ?? (existing is { Questions.Count: 1 } && questions.Count == 1 && string.IsNullOrEmpty(q.Key) ? existing.Questions[0] : null);
            for (var oi = 0; oi < options.Count; oi++)
            {
                if (options[oi] is not { Date: { } date } o) continue;
                var start = o.Start is { } s && Skipped(zone, date, s);
                var end = o.End is { } e && Skipped(zone, date, e);
                if (!start && !end) continue;
                if (stored is not null && stored.Options.Any(x => x.Date == date && x.Start == o.Start && x.End == o.End)) continue;
                if (start) errors.Add(new DraftError($"questions[{qi}].options[{oi}].start", SkippedTime));
                if (end) errors.Add(new DraftError($"questions[{qi}].options[{oi}].end", SkippedTime));
            }
        }
    }

    private static bool Skipped(TimeZoneInfo zone, DateOnly date, TimeOnly time) =>
        zone.IsInvalidTime(date.ToDateTime(time, DateTimeKind.Unspecified));
}
