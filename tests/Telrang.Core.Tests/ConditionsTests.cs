using Telrang.Core.Ballots;
using Telrang.Core.Polls;

namespace Telrang.Core.Tests;

/// <summary>DESIGN.md §35.3: the evaluator, page stepping, dropping answers and the rule line.</summary>
public class ConditionsTests
{
    private static PollOption Opt(string key) => new(key, key.ToUpperInvariant(), "");

    private static PollQuestion Choice(string key, ShowIf? rule = null, string? page = null, string? group = null, bool other = false) =>
        new(key, PollType.Choice, [Opt("a"), Opt("b"), Opt("c")]) { Prompt = key.ToUpperInvariant() + "?", ShowIf = rule, Page = page, Group = group, AllowOther = other };

    private static PollQuestion Num(string key, ShowIf? rule = null, string? page = null) =>
        new(key, PollType.Number, []) { Prompt = key, ShowIf = rule, Page = page, Decimals = 2 };

    private static ShowIf If(params ShowTest[] tests) => new([new ShowCase(tests)]);
    private static ShowTest T(string q, params string[] options) => new(q) { Options = options };

    private static PollDefinition Def(params PollQuestion[] qs) => new("T", "", qs);

    private static Dictionary<string, Answer> A(params (string, Answer)[] a) => a.ToDictionary(x => x.Item1, x => x.Item2);
    private static Answer Picked(params string[] keys) => Answer.From(new ChoiceBallot(keys));

    private static bool Shown(PollDefinition d, Dictionary<string, Answer> a, string q) => Conditions.Visible(d, a).Questions.Contains(q);

    // ---- truth table per type ----

    [Theory]
    [InlineData("a", false, true)]
    [InlineData("b", false, false)]
    [InlineData("a,b", false, true)]
    [InlineData("c", false, false)]
    [InlineData("a", true, false)]
    [InlineData("b", true, true)]
    public void Choice_any_of_the_ticked_options(string picked, bool not, bool shown)
    {
        var d = Def(Choice("q1"), Choice("q2", If(T("q1", "a") with { Not = not })));
        Assert.Equal(shown, Shown(d, A(("q1", Picked(picked.Split(',')))), "q2"));
    }

    [Fact]
    public void Choice_several_ticks_are_any_of_them()
    {
        var d = Def(Choice("q1"), Choice("q2", If(T("q1", "a", "c"))));
        Assert.True(Shown(d, A(("q1", Picked("c"))), "q2"));
        Assert.False(Shown(d, A(("q1", Picked("b"))), "q2"));
    }

    [Fact]
    public void Choice_other_is_a_pseudo_option()
    {
        var d = Def(Choice("q1", other: true), Choice("q2", If(T("q1", Conditions.OtherKey))));
        Assert.True(Shown(d, A(("q1", Answer.From(new ChoiceBallot([], Other: true)))), "q2"));
        Assert.False(Shown(d, A(("q1", Picked("a"))), "q2"));
        var not = Def(Choice("q1", other: true), Choice("q2", If(T("q1", Conditions.OtherKey) with { Not = true })));
        Assert.False(Shown(not, A(("q1", Answer.From(new ChoiceBallot([], Other: true)))), "q2"));
        Assert.True(Shown(not, A(("q1", Picked("a"))), "q2"));
    }

    [Fact]
    public void Unanswered_is_false_for_any_of_and_true_for_not()
    {
        var any = Def(Choice("q1"), Choice("q2", If(T("q1", "a"))));
        var not = Def(Choice("q1"), Choice("q2", If(T("q1", "a") with { Not = true })));
        Assert.False(Shown(any, A(), "q2"));
        Assert.True(Shown(not, A(), "q2"));
        Assert.False(Shown(any, A(("q1", Picked())), "q2"));
        Assert.True(Shown(not, A(("q1", Picked())), "q2"));
    }

    [Theory]
    [InlineData("a,b,c", "a", true)]
    [InlineData("b,a,c", "a", false)]
    [InlineData("b,a", "a,b", true)]
    [InlineData("b,a", "c", false)]
    public void Ranked_first_choice_is_one_of_the_ticked(string ranked, string ticked, bool shown)
    {
        var q1 = new PollQuestion("q1", PollType.Ranked, [Opt("a"), Opt("b"), Opt("c")]);
        var d = Def(q1, Choice("q2", If(T("q1", ticked.Split(',')))));
        Assert.Equal(shown, Shown(d, A(("q1", Answer.From(new RankedBallot(ranked.Split(','), [])))), "q2"));
    }

    [Fact]
    public void Ranked_bans_alone_are_no_answer()
    {
        var q1 = new PollQuestion("q1", PollType.Ranked, [Opt("a"), Opt("b")]);
        var d = Def(q1, Choice("q2", If(new ShowTest("q1"))));
        Assert.False(Shown(d, A(("q1", Answer.From(new RankedBallot([], ["a"])))), "q2"));
    }

    [Theory]
    [InlineData("2", "2", "5", false, true)]
    [InlineData("5", "2", "5", false, true)]
    [InlineData("1.99", "2", "5", false, false)]
    [InlineData("5.01", "2", "5", false, false)]
    [InlineData("7", "2", null, false, true)]
    [InlineData("1", "2", null, false, false)]
    [InlineData("1", null, "5", false, true)]
    [InlineData("6", null, "5", false, false)]
    [InlineData("3", "2", "5", true, false)]
    [InlineData("9", "2", "5", true, true)]
    public void Number_value_in_range(string value, string? min, string? max, bool not, bool shown)
    {
        decimal? Dec(string? s) => s is null ? null : decimal.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        var d = Def(Num("q1"), Choice("q2", If(new ShowTest("q1") { Min = Dec(min), Max = Dec(max), Not = not })));
        var answer = Answer.From(new NumberBallot(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(shown, Shown(d, A(("q1", answer)), "q2"));
    }

    [Fact]
    public void Number_unanswered_range_is_false_and_true_for_not()
    {
        var any = Def(Num("q1"), Choice("q2", If(new ShowTest("q1") { Min = 1 })));
        var not = Def(Num("q1"), Choice("q2", If(new ShowTest("q1") { Min = 1, Not = true })));
        Assert.False(Shown(any, A(), "q2"));
        Assert.True(Shown(not, A(), "q2"));
    }

    [Fact]
    public void Answered_test_for_every_type()
    {
        var qs = new PollQuestion[]
        {
            new("q1", PollType.Points, [Opt("a"), Opt("b")]) { Budget = 5 },
            new("q2", PollType.Dates, [Opt("a"), Opt("b")]),
            new("q3", PollType.Text, []),
            Num("q4"),
            Choice("q5"),
            new("q6", PollType.Ranked, [Opt("a"), Opt("b")]),
        };
        var answers = new Dictionary<string, Answer>
        {
            ["q1"] = Answer.From(new PointsBallot(new Dictionary<string, int> { ["a"] = 2 })),
            ["q2"] = Answer.From(new DatesBallot(new Dictionary<string, Availability> { ["a"] = Availability.Maybe })),
            ["q3"] = Answer.FromText("hi"),
            ["q4"] = Answer.From(new NumberBallot(0)),
            ["q5"] = Picked("a"),
            ["q6"] = Answer.From(new RankedBallot(["b"], [])),
        };
        var empty = new Dictionary<string, Answer>
        {
            ["q1"] = Answer.From(new PointsBallot(new Dictionary<string, int> { ["a"] = 0 })),
            ["q2"] = Answer.From(new DatesBallot(new Dictionary<string, Availability> { ["a"] = Availability.No })),
            ["q3"] = Answer.FromText("  "),
            ["q4"] = Answer.From((NumberBallot?)null),
        };
        foreach (var q in qs)
        {
            var d = Def([.. qs, Choice("z", If(new ShowTest(q.Key)))]);
            var dn = Def([.. qs, Choice("z", If(new ShowTest(q.Key) { Not = true }))]);
            Assert.True(Shown(d, answers, "z"), q.Key);
            Assert.False(Shown(dn, answers, "z"), q.Key);
            Assert.False(Shown(d, empty, "z"), q.Key);
            Assert.True(Shown(dn, empty, "z"), q.Key);
        }
    }

    // ---- cases, tests, hidden sources, chains ----

    [Fact]
    public void Tests_in_a_case_are_all_and_cases_are_any()
    {
        var rule = new ShowIf([new ShowCase([T("q1", "a"), T("q2", "a")]), new ShowCase([T("q1", "c")])]);
        var d = Def(Choice("q1"), Choice("q2"), Choice("q3", rule));
        Assert.True(Shown(d, A(("q1", Picked("a")), ("q2", Picked("a"))), "q3"));
        Assert.False(Shown(d, A(("q1", Picked("a")), ("q2", Picked("b"))), "q3"));
        Assert.True(Shown(d, A(("q1", Picked("c")), ("q2", Picked("b"))), "q3"));
        Assert.False(Shown(d, A(("q1", Picked("b"))), "q3"));
    }

    [Fact]
    public void Test_on_a_hidden_question_is_false_with_or_without_not()
    {
        var q2 = Choice("q2", If(T("q1", "a")));
        foreach (var not in new[] { false, true })
        {
            var d = Def(Choice("q1"), q2, Choice("q3", If(T("q2", "a") with { Not = not })));
            // q1 = b hides q2; q2's stale answer a must not count
            var a = A(("q1", Picked("b")), ("q2", Picked("a")));
            Assert.False(Shown(d, a, "q2"));
            Assert.False(Shown(d, a, "q3"));
        }
        // Answered test on a hidden question also false, also with Not.
        var d2 = Def(Choice("q1"), q2, Choice("q3", If(new ShowTest("q2") { Not = true })));
        Assert.False(Shown(d2, A(("q1", Picked("b"))), "q3"));
    }

    [Fact]
    public void Rules_chain()
    {
        var d = Def(Choice("q1"), Choice("q2", If(T("q1", "a"))), Choice("q3", If(T("q2", "b"))));
        Assert.True(Shown(d, A(("q1", Picked("a")), ("q2", Picked("b"))), "q3"));
        Assert.False(Shown(d, A(("q1", Picked("c")), ("q2", Picked("b"))), "q3"));
    }

    [Fact]
    public void Test_on_an_unknown_or_later_question_is_false()
    {
        var d = Def(Choice("q1", If(T("q2", "a") with { Not = true })), Choice("q2"), Choice("q3", If(T("nope", "a") with { Not = true })));
        var a = A(("q2", Picked("b")));
        Assert.False(Shown(d, a, "q1"));
        Assert.False(Shown(d, a, "q3"));
    }

    [Fact]
    public void A_rule_without_cases_is_no_rule()
    {
        var d = Def(Choice("q1", new ShowIf([])));
        Assert.True(Shown(d, A(), "q1"));
    }

    [Fact]
    public void Group_and_page_rules_hide_their_questions()
    {
        var d = new PollDefinition("T", "", [Choice("q1", page: "p1"), Choice("q2", page: "p2", group: "g1"), Choice("q3", page: "p2"), Choice("q4", page: "p3")])
        {
            Pages = [new PollPage("p1", "One", ""), new PollPage("p2", "Two", ""), new PollPage("p3", "Three", "") { ShowIf = If(T("q1", "b")) }],
            Groups = [new PollGroup("g1", "G", "") { ShowIf = If(T("q1", "a")) }],
        };
        var a = Conditions.Visible(d, A(("q1", Picked("a"))));
        Assert.Contains("q2", a.Questions);
        Assert.Contains("g1", a.Groups);
        Assert.DoesNotContain("p3", a.Pages);
        Assert.DoesNotContain("q4", a.Questions);
        var b = Conditions.Visible(d, A(("q1", Picked("b"))));
        Assert.DoesNotContain("q2", b.Questions);
        Assert.DoesNotContain("g1", b.Groups);
        Assert.Contains("q3", b.Questions);
        Assert.Contains("q4", b.Questions);
    }

    [Fact]
    public void A_test_on_a_question_of_a_hidden_page_is_false()
    {
        var d = new PollDefinition("T", "", [Choice("q1", page: "p1"), Choice("q2", page: "p2"), Choice("q3", If(T("q2") with { Not = true }), page: "p3")])
        {
            Pages = [new PollPage("p1", "1", ""), new PollPage("p2", "2", "") { ShowIf = If(T("q1", "a")) }, new PollPage("p3", "3", "")],
        };
        Assert.DoesNotContain("q3", Conditions.Visible(d, A(("q1", Picked("b")))).Questions);
        Assert.Contains("q3", Conditions.Visible(d, A(("q1", Picked("a")))).Questions);
    }

    [Fact]
    public void Same_page_rule()
    {
        var d = new PollDefinition("T", "", [Choice("q1", page: "p1"), Choice("q2", If(T("q1", "a")), page: "p1")])
        {
            Pages = [new PollPage("p1", "1", "")],
        };
        Assert.True(Shown(d, A(("q1", Picked("a"))), "q2"));
        Assert.False(Shown(d, A(("q1", Picked("b"))), "q2"));
    }

    // ---- dropping and stepping ----

    [Fact]
    public void DropHidden_removes_answers_of_hidden_questions_only()
    {
        var d = Def(Choice("q1"), Choice("q2", If(T("q1", "a"))), Choice("q3", If(T("q2", "a"))));
        var a = A(("q1", Picked("b")), ("q2", Picked("a")), ("q3", Picked("a")), ("zz", Picked("a")));
        var kept = Conditions.DropHidden(d, a);
        Assert.Equal(["q1"], kept.Keys);
        Assert.Equal(4, a.Count);
    }

    private static PollDefinition ThreePages(ShowIf? second, ShowIf? third) =>
        new("T", "", [Choice("q1", page: "p1"), Choice("q2", page: "p2"), Choice("q3", page: "p3")])
        {
            Pages = [new PollPage("p1", "1", ""), new PollPage("p2", "2", "") { ShowIf = second }, new PollPage("p3", "3", "") { ShowIf = third }],
        };

    [Fact]
    public void Pages_step_to_the_nearest_applicable_one()
    {
        var d = ThreePages(If(T("q1", "a")), null);
        var no = A(("q1", Picked("b")));
        var yes = A(("q1", Picked("a")));
        Assert.Equal(2, Conditions.NextPage(d, no, 0));
        Assert.Equal(1, Conditions.NextPage(d, yes, 0));
        Assert.Equal(2, Conditions.NextPage(d, yes, 1));
        Assert.Null(Conditions.NextPage(d, yes, 2));
        Assert.Equal(0, Conditions.PreviousPage(d, no, 2));
        Assert.Equal(1, Conditions.PreviousPage(d, yes, 2));
        Assert.Null(Conditions.PreviousPage(d, yes, 0));
        Assert.Equal([0, 2], Conditions.ApplicablePages(d, no));
    }

    [Fact]
    public void A_page_whose_questions_are_all_hidden_is_skipped()
    {
        var d = new PollDefinition("T", "", [Choice("q1", page: "p1"), Choice("q2", If(T("q1", "a")), page: "p2"), Choice("q3", page: "p3")])
        {
            Pages = [new PollPage("p1", "1", ""), new PollPage("p2", "2", ""), new PollPage("p3", "3", "")],
        };
        Assert.Equal(2, Conditions.NextPage(d, A(("q1", Picked("b"))), 0));
        Assert.Equal(1, Conditions.NextPage(d, A(("q1", Picked("a"))), 0));
    }

    [Fact]
    public void A_definition_without_pages_has_no_pages_to_step_to()
    {
        var d = Def(Choice("q1"));
        Assert.Null(Conditions.NextPage(d, A(), -1));
        Assert.Empty(Conditions.ApplicablePages(d, A()));
    }

    // ---- the rule line ----

    private static PollDefinition Named()
    {
        var attending = new PollQuestion("q1", PollType.Choice, [new("yes", "Yes", ""), new("no", "No", "")]) { Prompt = "Attending", AllowOther = true };
        var diet = new PollQuestion("q2", PollType.Choice, [new("vegan", "Vegan", ""), new("veg", "Vegetarian", "")]) { Prompt = "Diet" };
        var guests = new PollQuestion("q3", PollType.Number, []) { Prompt = "Guests" };
        return Def(attending, diet, guests);
    }

    [Fact]
    public void Line_names_questions_and_options()
    {
        var d = Named();
        Assert.Equal("Only if Attending is Yes and Diet is Vegan or Vegetarian", Conditions.Describe(If(T("q1", "yes"), T("q2", "vegan", "veg")), d));
        Assert.Equal("Only if Attending is not No", Conditions.Describe(If(T("q1", "no") with { Not = true }), d));
        Assert.Equal("Only if Attending is Other", Conditions.Describe(If(T("q1", Conditions.OtherKey)), d));
    }

    [Fact]
    public void Line_joins_cases_with_or()
    {
        var rule = new ShowIf([new ShowCase([T("q1", "yes"), T("q2", "vegan")]), new ShowCase([T("q1", "no")])]);
        Assert.Equal("Only if Attending is Yes and Diet is Vegan, or Attending is No", Conditions.Describe(rule, Named()));
    }

    [Theory]
    [InlineData("2", "5", false, "Only if Guests is 2–5")]
    [InlineData("2", null, false, "Only if Guests is at least 2")]
    [InlineData(null, "5", false, "Only if Guests is at most 5")]
    [InlineData("3", "3", false, "Only if Guests is 3")]
    [InlineData("2.5", "5", true, "Only if Guests is not 2.5–5")]
    [InlineData("2", null, true, "Only if Guests is not at least 2")]
    public void Line_for_ranges(string? min, string? max, bool not, string expected)
    {
        decimal? Dec(string? s) => s is null ? null : decimal.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, Conditions.Describe(If(new ShowTest("q3") { Min = Dec(min), Max = Dec(max), Not = not }), Named()));
    }

    [Fact]
    public void Line_for_answered_and_no_rule()
    {
        Assert.Equal("Only if Diet is answered", Conditions.Describe(If(new ShowTest("q2")), Named()));
        Assert.Equal("Only if Diet is not answered", Conditions.Describe(If(new ShowTest("q2") { Not = true }), Named()));
        Assert.Equal("", Conditions.Describe((ShowIf?)null, Named()));
    }

    [Fact]
    public void Line_for_a_draft_uses_the_drafts_keys()
    {
        var draft = new PollDraft
        {
            Questions =
            [
                new QuestionDraft { Key = "x", Prompt = "Attending", Type = PollType.Choice, Options = [new OptionDraft { Key = "y", Label = "Yes" }] },
            ],
        };
        var rule = new ShowIfDraft { Cases = [new ShowCaseDraft { Tests = [new ShowTestDraft { Question = "x", Options = ["y"] }] }] };
        Assert.Equal("Only if Attending is Yes", Conditions.Describe(rule, draft));
        Assert.Equal("", Conditions.Describe((ShowIfDraft?)null, draft));
    }

    // ---- one rule on its own, and comparing rules ----

    [Fact]
    public void Holds_judges_one_rule_with_the_walks_verdicts()
    {
        // q3 sits in a group whose rule fails; its own rule holds: Visible hides it, Holds says its own rule holds.
        var q1 = Choice("q1");
        var q2 = Choice("q2", If(T("q1", "b")));
        var d = Def(q1, q2, Choice("q3", If(T("q1", "a"))) with { Group = "g1" }) with
        {
            Groups = [new PollGroup("g1", "G", "") { ShowIf = If(T("q1", "c")) }],
        };
        var a = A(("q1", Picked("a")), ("q2", Picked("a")));
        var v = Conditions.Visible(d, a);
        Assert.DoesNotContain("q3", v.Questions);
        Assert.True(Conditions.Holds(d.Questions[2].ShowIf, d, a, v));
        Assert.False(Conditions.Holds(d.Groups[0].ShowIf, d, a, v));
        Assert.True(Conditions.Holds(null, d, a, v));
        // A test on a hidden question is false, also with "is not".
        Assert.False(Conditions.Holds(If(T("q2", "c") with { Not = true }), d, a, v));
    }

    [Fact]
    public void Same_rule_compares_by_value()
    {
        ShowIf R(string option, bool not = false, decimal? min = null) => If(T("q1", option) with { Not = not, Min = min });
        Assert.True(Conditions.SameRule(R("a"), R("a")));
        Assert.True(Conditions.SameRule(null, new ShowIf([])));
        Assert.False(Conditions.SameRule(R("a"), R("b")));
        Assert.False(Conditions.SameRule(R("a"), R("a", not: true)));
        Assert.False(Conditions.SameRule(R("a"), R("a", min: 1)));
        Assert.False(Conditions.SameRule(R("a"), null));
        Assert.False(Conditions.SameRule(If(T("q1", "a")), new ShowIf([new ShowCase([T("q1", "a")]), new ShowCase([T("q1", "b")])])));
    }

    [Fact]
    public void A_rule_with_nulls_from_form_input_is_judged_without_throwing()
    {
        var bad = new ShowIf([new ShowCase([new ShowTest(null!) { Options = null! }]), null!, new ShowCase(null!)]);
        var d = Def(Choice("q1"), Choice("q2", bad), Choice("q3", new ShowIf(null!)));
        var v = Conditions.Visible(d, A(("q1", Picked("a"))));
        Assert.DoesNotContain("q2", v.Questions); // a test without a question is false
        Assert.Contains("q3", v.Questions); // no case list: no rule
        var withNullOptions = Def(Choice("q1"), Choice("q2", If(new ShowTest("q1") { Options = null! })));
        Assert.True(Shown(withNullOptions, A(("q1", Picked("a"))), "q2")); // no options: answered
        Assert.True(Conditions.SameRule(If(new ShowTest("q1") { Options = null! }), If(T("q1"))));
        Assert.Equal("Only if a removed question is answered", Conditions.Describe(bad, d));
    }
}
