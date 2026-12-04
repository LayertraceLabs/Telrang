using System.Text.Json.Nodes;
using Telrang.Core.Polls;
using Telrang.Web.Features.Polls;

namespace Telrang.Web.Tests;

/// <summary>
/// DESIGN.md §35.3, the "Only if" control's edits (<see cref="RuleDrafts"/>) and restored browser drafts: draft-only keys are never
/// handed out again while a rule still names them, dead ticks can be unticked one by one, and a rule with nulls is refused.
/// </summary>
public class RuleDraftsTests
{
    private static OptionDraft O(string label) => new() { Label = label };

    private static PollDraft Draft(params QuestionDraft[] qs) => new() { Title = "T", Questions = [.. qs] };

    [Fact]
    public void A_removed_options_key_is_not_given_to_a_new_option_while_a_rule_ticks_it()
    {
        var coming = new QuestionDraft { Prompt = "Coming?", Type = PollType.Choice, Options = [O("Yes"), O("Maybe")] };
        var why = new QuestionDraft { Prompt = "Why", Type = PollType.Text };
        var d = Draft(coming, why);
        var c = new ShowCaseDraft();
        why.ShowIf = new ShowIfDraft { Cases = [c] };

        RuleDrafts.ToggleOption(d, c, coming, coming.Options[1]); // Maybe
        var maybe = coming.Options[1].Key!;
        Assert.Equal([maybe], c.Tests[0].Options);

        coming.Options.RemoveAt(1); // Maybe is deleted; the tick stays, an error until changed
        coming.Options.Add(O("Later"));
        RuleDrafts.ToggleOption(d, c, coming, coming.Options[1]); // Later
        var later = coming.Options[1].Key!;

        Assert.NotEqual(maybe, later);
        Assert.Equal([maybe, later], c.Tests[0].Options); // ticking Later did not untick the dead Maybe
        Assert.Equal([maybe], RuleDrafts.DeadTicks(coming, c.Tests[0]));
        Assert.Equal("Removed option", RuleDrafts.DeadLabel(coming, maybe));
        Assert.Contains("Coming? is", Conditions.Describe(why.ShowIf, d));
        Assert.False(PollDraftValidator.Validate(d, PollLimits.Default).Success);
    }

    [Fact]
    public void A_removed_questions_key_is_not_given_to_a_new_question_while_a_rule_names_it()
    {
        var first = new QuestionDraft { Prompt = "First", Type = PollType.Choice, Options = [O("A")] };
        var second = new QuestionDraft { Prompt = "Second", Type = PollType.Choice, Options = [O("B")] };
        var last = new QuestionDraft { Prompt = "Last", Type = PollType.Text };
        var d = Draft(first, second, last);
        var c = new ShowCaseDraft();
        last.ShowIf = new ShowIfDraft { Cases = [c] };

        RuleDrafts.ToggleQuestion(d, c, second);
        var gone = second.Key!;
        d.Questions.Remove(second);
        var added = new QuestionDraft { Prompt = "Added", Type = PollType.Choice, Options = [O("C")] };
        d.Questions.Insert(1, added);
        RuleDrafts.ToggleQuestion(d, c, added);

        Assert.NotEqual(gone, added.Key);
        Assert.Equal([gone, added.Key], c.Tests.Select(t => t.Question)); // the orphan stays, as an error, not as "Added"
        Assert.Equal(2, RuleDrafts.Candidates(d, last).Count);
        Assert.Contains(PollDraftValidator.Validate(d, PollLimits.Default).Errors, e => e.Field.StartsWith("questions[2].showIf", StringComparison.Ordinal));
    }

    [Fact]
    public void Ticks_without_a_chip_are_dead()
    {
        var q = new QuestionDraft { Type = PollType.Choice, Options = [new OptionDraft { Key = "a", Label = "A" }, new OptionDraft { Key = "b", Label = " " }] };
        var t = new ShowTestDraft { Question = "q1", Options = ["a", "b", "gone", Conditions.OtherKey] };
        Assert.Equal(["b", "gone", Conditions.OtherKey], RuleDrafts.DeadTicks(q, t));
        Assert.Equal(["Unnamed option", "Removed option", "Other"], RuleDrafts.DeadTicks(q, t).Select(k => RuleDrafts.DeadLabel(q, k)));
        q.AllowOther = true;
        Assert.Equal(["b", "gone"], RuleDrafts.DeadTicks(q, t));
        q.Type = PollType.Number; // a type without options: every tick is dead
        Assert.Equal(4, RuleDrafts.DeadTicks(q, t).Count);
    }

    [Theory]
    [InlineData("""{"cases":[{"tests":[{"question":null,"options":[]}]}]}""")]
    [InlineData("""{"cases":[{"tests":[{"question":"","options":[]}]}]}""")]
    [InlineData("""{"cases":[{"tests":[{"question":"~q1","options":null}]}]}""")]
    [InlineData("""{"cases":[{"tests":[{"question":"~q1","options":[null]}]}]}""")]
    [InlineData("""{"cases":[{"tests":[null]}]}""")]
    [InlineData("""{"cases":[{"tests":null}]}""")]
    [InlineData("""{"cases":[null]}""")]
    [InlineData("""{"cases":null}""")]
    public void A_restored_draft_with_nulls_in_a_rule_is_refused(string rule)
    {
        var d = Draft(new QuestionDraft { Key = "~q1", Prompt = "Coming?", Type = PollType.Choice, Options = [O("Yes")] },
            new QuestionDraft { Prompt = "Why", Type = PollType.Text, ShowIf = new ShowIfDraft { Cases = [new ShowCaseDraft { Tests = [new ShowTestDraft { Question = "~q1" }] }] } });
        Assert.True(PollEditor.DraftFits(d, PollLimits.Default));

        var json = JsonNode.Parse(PollJson.Serialize(d))!;
        json["questions"]![1]!["showIf"] = JsonNode.Parse(rule);
        var restored = PollJson.DeserializeDraft(json.ToJsonString());
        Assert.NotNull(restored);
        Assert.False(PollEditor.DraftFits(restored, PollLimits.Default));
        // Core reads it without throwing either way.
        _ = Conditions.Describe(restored.Questions[1].ShowIf, restored);
        _ = PollDraftValidator.Validate(restored, PollLimits.Default);
    }
}
