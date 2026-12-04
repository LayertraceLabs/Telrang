using System.Globalization;
using Telrang.Core.Ballots;

namespace Telrang.Core.Polls;

/// <summary>
/// What a voter answered to one question, as <see cref="Conditions"/> reads it. Made from the typed ballots (<c>From</c>);
/// a question without an entry in the answers is not answered.
/// </summary>
public sealed record Answer(bool Answered)
{
    /// <summary>Choice: the picked option keys. Ranked: the ranked keys, best first (the banned ones are not here).</summary>
    public IReadOnlyList<string> Picked { get; init; } = [];

    /// <summary>Choice: "Other" was picked.</summary>
    public bool Other { get; init; }

    /// <summary>Number: the value.</summary>
    public decimal? Number { get; init; }

    /// <summary>Answered as <see cref="BallotValidator.IsAnswered(PollQuestion, RankedBallot)"/> counts it: something ranked.</summary>
    public static Answer From(RankedBallot b) => new(b.Ranked.Count > 0) { Picked = b.Ranked };

    public static Answer From(PointsBallot b) => new(b.Points.Values.Any(v => v > 0));

    public static Answer From(DatesBallot b) => new(b.Answers.Values.Any(v => v is Availability.Yes or Availability.Maybe));

    public static Answer From(ChoiceBallot b) => new(b.Keys.Count > 0 || b.Other) { Picked = b.Keys, Other = b.Other };

    public static Answer From(NumberBallot? b) => new(b is not null) { Number = b?.Value };

    /// <summary>Text: answered unless null or white space.</summary>
    public static Answer FromText(string? text) => new(!string.IsNullOrWhiteSpace(text));
}

/// <summary>The pages, groups and questions of a definition that apply to a set of answers (<see cref="Conditions.Visible"/>).</summary>
public sealed class Visibility
{
    internal Visibility(HashSet<string> pages, HashSet<string> groups, HashSet<string> questions)
    {
        Pages = pages;
        Groups = groups;
        Questions = questions;
    }

    public IReadOnlySet<string> Pages { get; }
    public IReadOnlySet<string> Groups { get; }
    public IReadOnlySet<string> Questions { get; }
}

/// <summary>
/// "Only if" rules (DESIGN.md §35.3): the one evaluator, page stepping, dropping answers, and the rule as a line of text.
/// </summary>
public static class Conditions
{
    /// <summary>
    /// The option key that stands for the "Other" answer of a choice question in a <see cref="ShowTest"/>. An option key is a
    /// slug or <c>_</c> + a number (<see cref="PollRules.EditKey"/>), so this never meets one.
    /// </summary>
    public const string OtherKey = "_other";

    /// <summary>
    /// Which pages, groups and questions apply, walking the questions in order. Within a case all tests hold; a rule holds
    /// when any case does. A test on a question that is itself hidden is false, with or without <see cref="ShowTest.Not"/>
    /// (so is a test on a question the definition does not have, or one not yet walked); otherwise, for a choice question
    /// "any ticked option is picked" (<see cref="OtherKey"/> = Other), for a ranked one "the first choice is a ticked
    /// option", for a number one "the value lies within Min and Max" (either optional), and with no options and no range
    /// "answered" (any type). A shown, unanswered question fails every positive test and satisfies every "not". A question
    /// is hidden when its own rule, its group's or its page's fails. A rule without cases is no rule.
    /// </summary>
    public static Visibility Visible(PollDefinition definition, IReadOnlyDictionary<string, Answer> answers)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(answers);
        var byKey = definition.Questions.ToDictionary(q => q.Key, StringComparer.Ordinal);
        var shownQuestions = new HashSet<string>(StringComparer.Ordinal);
        var pages = new HashSet<string>(StringComparer.Ordinal);
        var groups = new HashSet<string>(StringComparer.Ordinal);
        var pageDone = new HashSet<string>(StringComparer.Ordinal);
        var groupDone = new HashSet<string>(StringComparer.Ordinal);

        bool Holds(ShowIf? rule) => RuleHolds(rule, byKey, answers, shownQuestions);
        // A rule is evaluated where its item first appears: everything it tests lies before that.
        bool PageShown(string? key)
        {
            if (key is null) return true;
            var page = definition.Pages.FirstOrDefault(p => p.Key == key);
            if (page is null) return true;
            if (pageDone.Add(key) && Holds(page.ShowIf)) pages.Add(key);
            return pages.Contains(key);
        }
        bool GroupShown(string? key)
        {
            if (key is null) return true;
            var group = definition.Groups.FirstOrDefault(g => g.Key == key);
            if (group is null) return true;
            if (groupDone.Add(key) && Holds(group.ShowIf)) groups.Add(key);
            return groups.Contains(key);
        }

        foreach (var q in definition.Questions)
        {
            var pageOk = PageShown(q.Page);
            var groupOk = GroupShown(q.Group);
            if (pageOk && groupOk && Holds(q.ShowIf)) shownQuestions.Add(q.Key);
        }
        // Pages and groups no question reached still get their verdict.
        foreach (var p in definition.Pages) PageShown(p.Key);
        foreach (var g in definition.Groups) GroupShown(g.Key);
        return new Visibility(pages, groups, shownQuestions);
    }

    /// <summary>
    /// Whether <paramref name="rule"/> holds for <paramref name="answers"/>, with the shown questions of
    /// <paramref name="visible"/> (from <see cref="Visible"/> for the same answers). The test of <see cref="Visible"/> itself, for
    /// the item's own rule alone: a vote page that hides an item live asks whether its rule holds without its group's or
    /// page's. Its tests name earlier questions only, so their verdicts in <paramref name="visible"/> are the ones the walk
    /// had when it reached the item.
    /// </summary>
    public static bool Holds(ShowIf? rule, PollDefinition definition, IReadOnlyDictionary<string, Answer> answers, Visibility visible)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(answers);
        ArgumentNullException.ThrowIfNull(visible);
        return RuleHolds(rule, definition.Questions.ToDictionary(q => q.Key, StringComparer.Ordinal), answers, visible.Questions);
    }

    private static bool RuleHolds(ShowIf? rule, Dictionary<string, PollQuestion> byKey, IReadOnlyDictionary<string, Answer> answers,
        IReadOnlySet<string> shown)
    {
        // Null-safe for rules built from form input (the preview): a missing case list is no rule, a test without a
        // question is false.
        if (rule?.Cases is not { Count: > 0 } cases) return true;
        bool Test(ShowTest? t)
        {
            if (t?.Question is not { } key || !shown.Contains(key) || !byKey.TryGetValue(key, out var q)) return false;
            return Matches(q, t, answers.GetValueOrDefault(key)) != t.Not;
        }
        return cases.Any(c => c?.Tests is { } tests && tests.All(Test));
    }

    /// <summary>
    /// The same rule (DESIGN.md §35.3, the change log): the same cases with the same tests in the same order, compared by
    /// value (the records hold lists, which compare by reference). Null and a rule without cases are the same: no rule.
    /// </summary>
    public static bool SameRule(ShowIf? a, ShowIf? b)
    {
        var ca = a?.Cases ?? [];
        var cb = b?.Cases ?? [];
        if (ca.Count != cb.Count) return false;
        for (var i = 0; i < ca.Count; i++)
        {
            var ta = ca[i]?.Tests ?? [];
            var tb = cb[i]?.Tests ?? [];
            if (ta.Count != tb.Count) return false;
            for (var j = 0; j < ta.Count; j++)
            {
                var (x, y) = (ta[j], tb[j]);
                if (x is null || y is null) { if (x is not null || y is not null) return false; continue; }
                if (!string.Equals(x.Question, y.Question, StringComparison.Ordinal) || x.Not != y.Not || x.Min != y.Min || x.Max != y.Max
                    || !(x.Options ?? []).SequenceEqual(y.Options ?? [], StringComparer.Ordinal)) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Whether the (shown) question's <paramref name="answer"/> satisfies the test, before <see cref="ShowTest.Not"/>. Fields of
    /// a test that do not fit the question's type are ignored (the validator refuses them).
    /// </summary>
    private static bool Matches(PollQuestion q, ShowTest t, Answer? answer)
    {
        var answered = answer is { Answered: true };
        var options = t.Options ?? [];
        switch (q.Type)
        {
            case PollType.Choice:
                if (options.Count == 0) return answered;
                return answered && (answer!.Picked.Any(options.Contains) || (answer.Other && options.Contains(OtherKey)));
            case PollType.Ranked:
                if (options.Count == 0) return answered;
                return answered && answer!.Picked.Count > 0 && options.Contains(answer.Picked[0]);
            case PollType.Number:
                if (t.Min is null && t.Max is null) return answered;
                return answered && answer!.Number is { } v && (t.Min is not { } lo || v >= lo) && (t.Max is not { } hi || v <= hi);
            case PollType.Points:
            case PollType.Dates:
            case PollType.Text:
                return answered;
            default:
                throw new ArgumentOutOfRangeException(nameof(q), q.Type, null);
        }
    }

    /// <summary>
    /// The answers that count: those of questions that apply (<see cref="Visible"/>). Answers of hidden questions, and of
    /// keys the definition does not have, are left out. The input is not changed.
    /// </summary>
    public static IReadOnlyDictionary<string, Answer> DropHidden(PollDefinition definition, IReadOnlyDictionary<string, Answer> answers)
    {
        var shown = Visible(definition, answers).Questions;
        return answers.Where(a => shown.Contains(a.Key)).ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
    }

    /// <summary>
    /// The indexes (into <see cref="PollDefinition.Pages"/>) of the pages to show: the page's rule holds and at least one of its
    /// questions applies. Empty for a definition without pages.
    /// </summary>
    public static IReadOnlyList<int> ApplicablePages(PollDefinition definition, IReadOnlyDictionary<string, Answer> answers)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var v = Visible(definition, answers);
        var result = new List<int>();
        for (var i = 0; i < definition.Pages.Count; i++)
        {
            var key = definition.Pages[i].Key;
            if (v.Pages.Contains(key) && definition.Questions.Any(q => q.Page == key && v.Questions.Contains(q.Key))) result.Add(i);
        }
        return result;
    }

    /// <summary>The first page after page index <paramref name="from"/> that applies (<see cref="ApplicablePages"/>), or null (submit).</summary>
    public static int? NextPage(PollDefinition definition, IReadOnlyDictionary<string, Answer> answers, int from)
    {
        foreach (var i in ApplicablePages(definition, answers)) if (i > from) return i;
        return null;
    }

    /// <summary>The last page before page index <paramref name="from"/> that applies, or null.</summary>
    public static int? PreviousPage(PollDefinition definition, IReadOnlyDictionary<string, Answer> answers, int from)
    {
        var pages = ApplicablePages(definition, answers);
        for (var k = pages.Count - 1; k >= 0; k--) if (pages[k] < from) return pages[k];
        return null;
    }

    // ---- the rule as a line (outline, labels) ----

    /// <summary>
    /// Plain text (never markup): <c>Only if Attending is Yes and Diet is Vegan or Vegetarian, or Guests is at least 2</c>.
    /// Cases are joined with ", or ", tests with " and ". Names come from the question's prompt (its key when empty) and the
    /// option labels (<see cref="OtherKey"/> reads "Other"); an unknown key is shown as it is. Empty for no rule.
    /// </summary>
    public static string Describe(ShowIf? rule, PollDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var byKey = definition.Questions.ToDictionary(q => q.Key, StringComparer.Ordinal);
        return Describe(rule, key => byKey.GetValueOrDefault(key)?.Prompt,
            (key, option) => byKey.GetValueOrDefault(key)?.Options.FirstOrDefault(o => o.Key == option)?.Label);
    }

    /// <summary>The same for a rule in the form: questions and options are named by the draft's own keys.</summary>
    public static string Describe(ShowIfDraft? rule, PollDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (rule?.Cases is null) return "";
        var byKey = new Dictionary<string, QuestionDraft>(StringComparer.Ordinal);
        foreach (var q in draft.Questions ?? []) if (!string.IsNullOrEmpty(q?.Key)) byKey.TryAdd(q.Key, q);
        // Form input (a restored browser draft) may hold nulls: they are left out, never thrown on.
        var asRule = new ShowIf(rule.Cases.Where(c => c is not null).Select(c => new ShowCase((c.Tests ?? []).Where(t => t is not null).Select(t =>
            new ShowTest(t.Question ?? "") { Options = (t.Options ?? []).OfType<string>().ToList(), Not = t.Not, Min = t.Min, Max = t.Max }).ToList())).ToList());
        return Describe(asRule, key => byKey.GetValueOrDefault(key)?.Prompt,
            (key, option) => byKey.GetValueOrDefault(key)?.Options?.FirstOrDefault(o => o?.Key == option)?.Label);
    }

    private static string Describe(ShowIf? rule, Func<string, string?> prompt, Func<string, string, string?> optionLabel)
    {
        if (rule?.Cases is not { Count: > 0 }) return "";
        string Name(string key) => key.Length == 0 ? "a removed question" : string.IsNullOrWhiteSpace(prompt(key)) ? key : prompt(key)!.Trim();
        string Label(string q, string o) => o == OtherKey ? "Other" : optionLabel(q, o) is { Length: > 0 } l ? l : o;
        string Num(decimal d) => new NumberBallot(d).ToInvariantString();
        string One(ShowTest t)
        {
            var key = t.Question ?? "";
            var name = Name(key);
            var not = t.Not ? "is not" : "is";
            var options = t.Options ?? [];
            if (options.Count > 0) return $"{name} {not} {string.Join(" or ", options.Select(o => Label(key, o ?? "")))}";
            return (t.Min, t.Max) switch
            {
                (null, null) => $"{name} {not} answered",
                ({ } lo, { } hi) when lo == hi => $"{name} {not} {Num(lo)}",
                ({ } lo, { } hi) => $"{name} {not} {Num(lo)}–{Num(hi)}",
                ({ } lo, null) => $"{name} {not} at least {Num(lo)}",
                (null, { } hi) => $"{name} {not} at most {Num(hi)}",
            };
        }
        var cases = rule.Cases.Where(c => c?.Tests is { Count: > 0 }).Select(c => string.Join(" and ", c.Tests.OfType<ShowTest>().Select(One))).ToList();
        return cases.Count == 0 ? "" : "Only if " + string.Join(", or ", cases);
    }
}
