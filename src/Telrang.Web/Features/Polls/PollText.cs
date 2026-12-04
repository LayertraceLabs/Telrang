using System.Globalization;
using Telrang.Core.Polls;

namespace Telrang.Web.Features.Polls;

/// <summary>Plain-language labels shared by the poll pages.</summary>
public static class PollText
{
    public static string TypeName(PollType type) => type switch
    {
        PollType.Ranked => "Ranked",
        PollType.Points => "Points",
        PollType.Dates => "Dates",
        PollType.Choice => "Choice",
        PollType.Text => "Text",
        PollType.Number => "Number",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static string ScoringName(ScoringScheme s) => s switch
    {
        ScoringScheme.Borda => "Borda count",
        ScoringScheme.Dowdall => "Dowdall (1, 1/2, 1/3, ...)",
        _ => s.ToString(),
    };

    public static string ResultsName(ResultsVisibility r) => r switch
    {
        ResultsVisibility.Creator => "owner only",
        ResultsVisibility.AfterVote => "voters",
        ResultsVisibility.Open => "anyone with the link",
        _ => r.ToString(),
    };

    /// <summary>The results settings in words (DESIGN.md §25), e.g. "Results: voters, after closing, with ballots."</summary>
    public static string ResultsLine(PollDefinition d)
    {
        if (d.Results == ResultsVisibility.Creator) return "Results: owner only.";
        var line = "Results: " + ResultsName(d.Results) + (d.ResultsTiming == ResultsTiming.AfterClose ? ", after closing" : ", while voting");
        if (d.ShowBallots && d.Names != NamesMode.None) line += ", with ballots";
        return line + ".";
    }

    /// <summary>Why a visitor sees no results yet (results page), from the settings and their state.</summary>
    public static string ResultsHidden(PollDefinition d, bool hasBallot, bool isClosed)
    {
        var afterClose = d.ResultsTiming == ResultsTiming.AfterClose;
        return d.Results switch
        {
            ResultsVisibility.Open => afterClose ? "Results open when the poll closes." : "Results are visible to the poll's owner only.",
            ResultsVisibility.AfterVote when hasBallot => "Results open when the poll closes.",
            ResultsVisibility.AfterVote when isClosed => "Results are visible to voters only.",
            ResultsVisibility.AfterVote => afterClose ? "Results open to voters when the poll closes." : "Results open after you vote.",
            _ => "Results are visible to the poll's owner only.",
        };
    }

    /// <summary>
    /// One change log entry in words (DESIGN.md §26, §31, §34.5), e.g. "“Pizza” removed (on 7 ballots)"; a removal without a
    /// count (<paramref name="ballotCount"/> null) is "“Pizza” removed". Option entries of a structured poll name their
    /// question first (<paramref name="question"/>: "Diet: “Pizza” removed"). Pages render it through <c>ChangeLine</c>, which
    /// isolates the labels.
    /// </summary>
    /// <param name="itemKey">A rule entry (DESIGN.md §35.3): the page, group or question key (<c>p2</c>, <c>g1</c>, <c>q3</c>) it is about.</param>
    public static string ChangeText(OptionChangeKind kind, string label, string? oldLabel, int? ballotCount, string? question = null,
        string? itemKey = null)
    {
        var prefix = IsOptionChange(kind) && !string.IsNullOrEmpty(question) ? question + ": " : "";
        return prefix + (kind switch
        {
            OptionChangeKind.Added => $"“{label}” added",
            OptionChangeKind.Removed => ballotCount is int n ? $"“{label}” removed (on {BallotsText(n)})" : $"“{label}” removed",
            OptionChangeKind.Renamed => $"“{oldLabel}” renamed to “{label}”",
            OptionChangeKind.DetailsChanged => $"Details of “{label}” changed",
            OptionChangeKind.TitleChanged => $"Title changed: “{oldLabel}” → “{label}”",
            OptionChangeKind.DescriptionChanged => "Description changed",
            OptionChangeKind.Earlier => EarlierChanges(ballotCount ?? 0),
            OptionChangeKind.QuestionAdded => $"Question {Quoted(label)} added",
            OptionChangeKind.QuestionRemoved => ballotCount is int n ? $"Question {Quoted(label)} removed (answered on {BallotsText(n)})" : $"Question {Quoted(label)} removed",
            OptionChangeKind.QuestionRenamed => string.IsNullOrEmpty(oldLabel) ? $"Question renamed to {Quoted(label)}"
                : string.IsNullOrEmpty(label) ? $"Question {Quoted(oldLabel)} renamed to the poll title" : $"Question {Quoted(oldLabel)} renamed to {Quoted(label)}",
            OptionChangeKind.FinalPicked => $"Final date picked: {label}",
            OptionChangeKind.FinalChanged => $"Final date changed to {label}",
            OptionChangeKind.FinalCleared => "Final date cleared",
            OptionChangeKind.RuleSet => $"{ItemWord(itemKey)} {Quoted(question)} now {RuleTail(label)}",
            OptionChangeKind.RuleRemoved => $"{ItemWord(itemKey)} {Quoted(question)} no longer conditional",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        });
    }

    /// <summary>What a rule entry is about, from its item key (DESIGN.md §34.2: pages <c>p1</c>…, groups <c>g1</c>…, questions <c>q1</c>…).</summary>
    public static string ItemWord(string? itemKey) => itemKey is { Length: > 0 } k ? k[0] switch
    {
        'p' => "Page",
        'g' => "Group",
        _ => "Question",
    } : "Question";

    /// <summary>"only if …" for "Page “Diet” now only if …": the rule line (<c>Conditions.Describe</c>) without its capital.</summary>
    public static string RuleTail(string line) =>
        line.StartsWith("Only if", StringComparison.Ordinal) ? "only if" + line["Only if".Length..] : line;

    /// <summary>A question's text in quotes; a question without one (the poll title was the question) is "untitled".</summary>
    private static string Quoted(string? label) => string.IsNullOrEmpty(label) ? "untitled" : $"“{label}”";

    /// <summary>
    /// <paramref name="text"/> in at most <paramref name="max"/> UTF-16 units: whole when it fits, else cut between text elements
    /// (never inside a surrogate pair or a combined character, which a database's UTF-8 encoder may refuse) and ended with
    /// "…", so a shortened label (a long rule line in the change log) reads as shortened.
    /// </summary>
    public static string Clip(string text, int max)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        if (text.Length <= max) return text;
        var budget = max - 1; // the ellipsis
        var end = 0;
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            var next = e.ElementIndex + e.GetTextElement().Length;
            if (next > budget) break;
            end = next;
        }
        return text[..end].TrimEnd() + "…";
    }

    /// <summary>An entry about an option of a question (the ones a structured poll names the question on).</summary>
    public static bool IsOptionChange(OptionChangeKind kind) => kind switch
    {
        OptionChangeKind.Added or OptionChangeKind.Removed or OptionChangeKind.Renamed or OptionChangeKind.DetailsChanged
            or OptionChangeKind.FinalPicked or OptionChangeKind.FinalChanged or OptionChangeKind.FinalCleared => true,
        OptionChangeKind.TitleChanged or OptionChangeKind.DescriptionChanged or OptionChangeKind.Earlier
            or OptionChangeKind.QuestionAdded or OptionChangeKind.QuestionRemoved or OptionChangeKind.QuestionRenamed
            or OptionChangeKind.RuleSet or OptionChangeKind.RuleRemoved => false,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>An entry that carries a ballot count: an option or a question removed.</summary>
    public static bool IsRemoval(OptionChangeKind kind) => kind is OptionChangeKind.Removed or OptionChangeKind.QuestionRemoved;

    /// <summary>
    /// The size of a poll in lists, mails and on the share page (DESIGN.md §34.1): a simple poll's type ("Ranked", a choice
    /// with several picks "Checkboxes" is not told apart here), a structured one's "4 pages · 9 questions" ("9 questions" on one page).
    /// </summary>
    public static string KindLine(PollType type, int questions, int pages) =>
        questions <= 1 && pages <= 1 ? TypeName(type) : SizeLine(pages, questions);

    /// <summary>"4 pages · 9 questions", or "9 questions" for one page.</summary>
    public static string SizeLine(int pages, int questions)
    {
        var q = questions.ToString(CultureInfo.InvariantCulture) + (questions == 1 ? " question" : " questions");
        return pages <= 1 ? q : pages.ToString(CultureInfo.InvariantCulture) + " pages · " + q;
    }

    /// <summary>The entry older entries beyond the cap are merged into (DESIGN.md §31).</summary>
    public static string EarlierChanges(int n) => n == 1 ? "1 earlier change" : n.ToString(CultureInfo.InvariantCulture) + " earlier changes";

    public static string BallotsText(int n) => n switch
    {
        0 => "no ballots",
        1 => "1 ballot",
        _ => n.ToString(CultureInfo.InvariantCulture) + " ballots",
    };

    /// <summary>Share page: who can respond, in one line.</summary>
    public static string ModeLine(VoterMode voters, ResponsePolicy responses)
    {
        var many = responses == ResponsePolicy.Many;
        return voters switch
        {
            VoterMode.Accounts => many ? "Signed-in users · several responses each" : "Signed-in users · one response each",
            VoterMode.Invite => many ? "Invite links · several responses per link" : "Invite links · one response per link",
            _ => many ? "Anyone with the link · several responses each" : "Anyone with the link · one response each",
        };
    }

    /// <summary>The rules as one line under the poll title (details go behind "How scoring works").</summary>
    public static string RulesLine(PollQuestion d)
    {
        switch (d.Type)
        {
            case PollType.Ranked or PollType.Points or PollType.Dates:
                break;
            case PollType.Choice:
                return d.MaxSelect <= 1 ? "Pick one." : d.MinSelect == d.MaxSelect ? $"Pick {d.MaxSelect}." : $"Pick {d.MinSelect} to {d.MaxSelect}.";
            case PollType.Text:
                return "";
            case PollType.Number:
            {
                var unit = d.Unit.Length == 0 ? "" : " " + d.Unit;
                static string N(decimal v) => new Telrang.Core.Ballots.NumberBallot(v).ToInvariantString();
                return (d.Min, d.Max) switch
                {
                    ({ } lo, { } hi) => $"From {N(lo)} to {N(hi)}{unit}.",
                    ({ } lo, null) => $"{N(lo)}{unit} or more.",
                    (null, { } hi) => $"{N(hi)}{unit} or less.",
                    _ => "",
                };
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(d), d.Type, null);
        }
        if (d.Type == PollType.Dates) return d.Maybe ? "Answer yes, maybe or no per date." : "Answer yes or no per date.";
        if (d.Type == PollType.Points)
        {
            var budget = d.Budget ?? 0;
            var text = $"Spread {budget} {(budget == 1 ? "point" : "points")}.";
            if (d.MaxPerOption is int max && max < budget) text += $" At most {max} per option.";
            if (d.SpendAll) text += " Spend all.";
            return text;
        }
        var line = d.RankAll ? "Rank every option." : "Unranked options score 0.";
        if (d.MaxBans > 0) line += $" Up to {d.MaxBans} {(d.MaxBans == 1 ? "ban" : "bans")}.";
        return line;
    }

    /// <summary>The long form of the rules, for the "How scoring works" disclosure.</summary>
    public static IReadOnlyList<string> ScoringDetails(PollQuestion d)
    {
        var lines = new List<string>();
        if (d.Type is PollType.Choice or PollType.Text or PollType.Number) return lines; // nothing is scored
        if (d.Type == PollType.Dates)
        {
            lines.Add(d.Maybe ? "Each date takes yes, maybe (if need be) or no. Unanswered dates count as no."
                : "Each date takes yes or no. Unanswered dates count as no.");
            lines.Add(d.Maybe ? "The best date has the most yes answers, then the most maybe answers." : "The best date has the most yes answers.");
            return lines;
        }
        if (d.Type == PollType.Points)
        {
            var budget = d.Budget ?? 0;
            lines.Add($"Each voter has {budget} {(budget == 1 ? "point" : "points")} to spread over the options in whole numbers.");
            if (d.MaxPerOption is int max && max < budget) lines.Add($"One option can get at most {max}.");
            lines.Add(d.SpendAll ? "A ballot must use every point." : "Unspent points are fine.");
            lines.Add("Results add up the points per option.");
            return lines;
        }
        var n = d.Options.Count;
        lines.Add(d.Scoring switch
        {
            ScoringScheme.Dowdall => "Dowdall scoring: first choice 1 point, second 1/2, third 1/3, and so on.",
            _ => n >= 3
                ? $"Borda count: first choice {n} points, second {n - 1}, third {n - 2}, and so on down to 1."
                : $"Borda count: first choice {n} points, second {n - 1}.",
        });
        lines.Add(d.RankAll ? $"Every option{(d.MaxBans > 0 ? " that is not banned" : "")} must be ranked." : "Unranked options get 0 points.");
        if (d.MaxBans > 0)
            lines.Add($"Up to {d.MaxBans} {(d.MaxBans == 1 ? "option" : "options")} can be banned. Bans do not subtract points; results count them separately. A banned option cannot be ranked.");
        lines.Add("Results add up the points per option.");
        return lines;
    }

    /// <summary>1st, 2nd, 3rd, 4th, …, 11th, 12th, 13th, 21st.</summary>
    public static string Ordinal(int n) => n.ToString(CultureInfo.InvariantCulture) + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch
    {
        1 => "st",
        2 => "nd",
        3 => "rd",
        _ => "th",
    });

    /// <summary>"3 voters (43%)" for a hover text; the share is left out when nobody voted.</summary>
    public static string VotersShare(int count, int voters) => count.ToString(CultureInfo.InvariantCulture) + (count == 1 ? " voter" : " voters")
        + (voters > 0 ? " (" + (count * 100.0 / voters).ToString("0", CultureInfo.InvariantCulture) + "%)" : "");

    public static string Date(DateTimeOffset d) => d.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string DateTime(DateTimeOffset d) => d.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

    /// <summary>"1 answer", "5 answers": how many responses answered a question (DESIGN.md §34.3).</summary>
    public static string AnswersText(int n) => n.ToString(CultureInfo.InvariantCulture) + (n == 1 ? " answer" : " answers");

    /// <summary>
    /// A number answer or statistic, invariant, without trailing zeros; a computed value (mean, median) rounded to
    /// <paramref name="decimals"/> places (answers themselves are never rounded, DESIGN.md §34.3).
    /// </summary>
    public static string Decimal(decimal value, int decimals = 28) =>
        new Telrang.Core.Ballots.NumberBallot(Math.Round(value, Math.Clamp(decimals, 0, 28), MidpointRounding.AwayFromZero)).ToInvariantString();

    public static string Score(double score, ScoringScheme scheme) =>
        scheme == ScoringScheme.Borda
            ? Math.Round(score).ToString(CultureInfo.InvariantCulture)
            : score.ToString("0.00", CultureInfo.InvariantCulture);
}
