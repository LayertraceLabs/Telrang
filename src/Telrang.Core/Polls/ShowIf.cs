using System.Text.Json.Serialization;

namespace Telrang.Core.Polls;

/// <summary>
/// An "Only if" rule (DESIGN.md §35.3) on a page, a group or a question: shown when any <see cref="Cases"/> entry holds.
/// A bounded list of key comparisons, no expressions. A null rule (the property is omitted from the stored JSON) = always.
/// </summary>
public sealed record ShowIf(IReadOnlyList<ShowCase> Cases);

/// <summary>One case of a rule: holds when every test in it holds.</summary>
public sealed record ShowCase(IReadOnlyList<ShowTest> Tests);

/// <summary>
/// One test on the answer to an earlier question (<see cref="Question"/> is its key). Choice and ranked questions: the picked
/// (ranked: the first-ranked) option is one of <see cref="Options"/> (<see cref="Conditions.OtherKey"/> stands for "Other");
/// number questions: the value lies within <see cref="Min"/> and <see cref="Max"/> (either may be null); with neither,
/// any type: the question is answered. <see cref="Not"/> inverts (see <see cref="Conditions"/>).
/// </summary>
public sealed record ShowTest(string Question)
{
    public IReadOnlyList<string> Options { get; init; } = [];
    public bool Not { get; init; }
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }
}

/// <summary>The form model of a <see cref="ShowIf"/>.</summary>
public sealed record ShowIfDraft
{
    public List<ShowCaseDraft> Cases { get; set; } = [];

    public static ShowIfDraft? From(ShowIf? rule) => rule is null ? null : new ShowIfDraft
    {
        Cases = rule.Cases.Select(c => new ShowCaseDraft
        {
            Tests = c.Tests.Select(t => new ShowTestDraft { Question = t.Question, Options = [.. t.Options], Not = t.Not, Min = t.Min, Max = t.Max }).ToList(),
        }).ToList(),
    };
}

public sealed record ShowCaseDraft
{
    public List<ShowTestDraft> Tests { get; set; } = [];
}

/// <summary>
/// A test in the form. <see cref="Question"/> and <see cref="Options"/> are the draft's own keys (<see cref="QuestionDraft.Key"/>,
/// <see cref="OptionDraft.Key"/>): the stored key of an item being edited, otherwise any text unique in the draft; the
/// validator turns them into the final keys.
/// </summary>
public sealed record ShowTestDraft
{
    public string Question { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public bool Not { get; set; }
    public decimal? Min { get; set; }
    public decimal? Max { get; set; }
}
