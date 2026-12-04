using System.Globalization;
using Telrang.Core.Polls;

namespace Telrang.Web.Features.Polls;

/// <summary>
/// "Only if" rules in the poll form (DESIGN.md §35.3): which questions an item's rule may look at, the draft keys a rule names
/// questions and options by, and the edits the "Only if" control makes. A rule names questions by <see cref="QuestionDraft.Key"/>
/// and options by <see cref="OptionDraft.Key"/>; an item without a key gets a draft-only one (<c>~q1</c>, <c>~o1</c>) when a rule
/// first names it. Those can never be a stored key (<c>q1</c>, a slug, <c>_1</c>), so the validator treats the item as new,
/// exactly as without a key, and rewrites the rule to the final keys.
/// </summary>
public static class RuleDrafts
{
    public const string DraftQuestionPrefix = "~q", DraftOptionPrefix = "~o";

    /// <summary>
    /// The questions the rule of <paramref name="item"/> may look at, per the validator's order rule: a question's or a group's
    /// the questions before it (a group: before its first question), a page's those on earlier pages. The first page has none.
    /// </summary>
    public static IReadOnlyList<QuestionDraft> Candidates(PollDraft d, object item)
    {
        ArgumentNullException.ThrowIfNull(d);
        switch (item)
        {
            case QuestionDraft q:
            {
                var i = DraftOutline.IndexOf(d, q);
                return i <= 0 ? [] : d.Questions.Take(i).ToList();
            }
            case GroupDraft g:
            {
                var first = d.Questions.FindIndex(x => x.Group is not null && x.Group == g.Key);
                return first <= 0 ? [] : d.Questions.Take(first).ToList();
            }
            case PageDraft p:
            {
                var pi = d.Pages.FindIndex(x => ReferenceEquals(x, p));
                return pi <= 0 ? [] : d.Questions.Where(x => DraftOutline.PageIndex(d, x) < pi).ToList();
            }
            default:
                return [];
        }
    }

    /// <summary>The rule an item holds (pages, groups and questions have one).</summary>
    public static ShowIfDraft? RuleOf(object item) => item switch
    {
        QuestionDraft q => q.ShowIf,
        GroupDraft g => g.ShowIf,
        PageDraft p => p.ShowIf,
        _ => null,
    };

    public static void SetRule(object item, ShowIfDraft? rule)
    {
        switch (item)
        {
            case QuestionDraft q: q.ShowIf = rule; break;
            case GroupDraft g: g.ShowIf = rule; break;
            case PageDraft p: p.ShowIf = rule; break;
            default: throw new ArgumentOutOfRangeException(nameof(item));
        }
    }

    /// <summary>The question's draft key, given one first when it has none.</summary>
    public static string KeyOf(PollDraft d, QuestionDraft q)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(q);
        if (!string.IsNullOrWhiteSpace(q.Key)) return q.Key;
        var used = d.Questions.Select(x => x.Key).OfType<string>().ToHashSet(StringComparer.Ordinal);
        q.Key = Fresh(DraftQuestionPrefix, used);
        return q.Key;
    }

    /// <summary>The option's draft key within its question, given one first when it has none.</summary>
    public static string KeyOf(QuestionDraft q, OptionDraft o)
    {
        ArgumentNullException.ThrowIfNull(q);
        ArgumentNullException.ThrowIfNull(o);
        if (!string.IsNullOrWhiteSpace(o.Key)) return o.Key;
        var used = q.Options.Select(x => x.Key).OfType<string>().ToHashSet(StringComparer.Ordinal);
        o.Key = Fresh(DraftOptionPrefix, used);
        return o.Key;
    }

    private static string Fresh(string prefix, HashSet<string> used)
    {
        for (var n = 1; ; n++)
        {
            var key = prefix + n.ToString(CultureInfo.InvariantCulture);
            if (!used.Contains(key)) return key;
        }
    }

    /// <summary>
    /// A copy of a poll is a new poll (DESIGN.md §26, §34.2): its questions and options get draft-only keys, never the
    /// original's: no key at all, except that the questions and options a rule names get draft-only ones, and every rule is
    /// rewritten to them, so the copy keeps its rules.
    /// </summary>
    public static void Rekey(PollDraft d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var named = d.Pages.Select(p => p.ShowIf).Concat(d.Groups.Select(g => g.ShowIf)).Concat(d.Questions.Select(q => q.ShowIf))
            .OfType<ShowIfDraft>().SelectMany(r => r.Cases).SelectMany(c => c.Tests).ToList();
        var questions = new Dictionary<string, (string Key, Dictionary<string, string> Options)>(StringComparer.Ordinal);
        var n = 0;
        foreach (var q in d.Questions)
        {
            var tests = q.Key is { Length: > 0 } k ? named.Where(t => string.Equals(t.Question, k, StringComparison.Ordinal)).ToList() : [];
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            var m = 0;
            foreach (var o in q.Options)
            {
                var ok = DraftOptionPrefix + (++m).ToString(CultureInfo.InvariantCulture);
                var was = o.Key;
                o.Key = null;
                if (was is { Length: > 0 } && tests.Any(t => t.Options.Contains(was, StringComparer.Ordinal)) && options.TryAdd(was, ok)) o.Key = ok;
            }
            var old = q.Key;
            q.Key = null;
            if (tests.Count == 0 || old is null) continue;
            q.Key = DraftQuestionPrefix + (++n).ToString(CultureInfo.InvariantCulture);
            questions.TryAdd(old, (q.Key, options));
        }
        ShowIfDraft? Map(ShowIfDraft? rule) => rule is null ? null : new ShowIfDraft
        {
            Cases = rule.Cases.Select(c => new ShowCaseDraft
            {
                Tests = c.Tests.Select(t => questions.TryGetValue(t.Question, out var q)
                    ? t with { Question = q.Key, Options = t.Options.Select(o => q.Options.GetValueOrDefault(o, o)).ToList() }
                    : t).ToList(),
            }).ToList(),
        };
        foreach (var p in d.Pages) p.ShowIf = Map(p.ShowIf);
        foreach (var g in d.Groups) g.ShowIf = Map(g.ShowIf);
        foreach (var q in d.Questions) q.ShowIf = Map(q.ShowIf);
    }

    // ---- the edits of the "Only if" control ----

    /// <summary>The test of <paramref name="key"/> in the case, or null.</summary>
    public static ShowTestDraft? TestOf(ShowCaseDraft c, string? key) =>
        key is null ? null : c.Tests.FirstOrDefault(t => string.Equals(t.Question, key, StringComparison.Ordinal));

    /// <summary>A question in or out of a case; in, it tests "answered" until something is ticked.</summary>
    public static void ToggleQuestion(PollDraft d, ShowCaseDraft c, QuestionDraft q)
    {
        var key = KeyOf(d, q);
        if (TestOf(c, key) is { } t) c.Tests.Remove(t);
        else c.Tests.Add(new ShowTestDraft { Question = key });
    }

    /// <summary>Ticks or unticks an option (<paramref name="option"/> null = Other); ticking takes the question into the case.</summary>
    public static void ToggleOption(PollDraft d, ShowCaseDraft c, QuestionDraft q, OptionDraft? option)
    {
        var key = KeyOf(d, q);
        var ok = option is null ? Conditions.OtherKey : KeyOf(q, option);
        var t = TestOf(c, key);
        if (t is null)
        {
            t = new ShowTestDraft { Question = key };
            c.Tests.Add(t);
        }
        if (!t.Options.Remove(ok)) t.Options.Add(ok);
    }
}
