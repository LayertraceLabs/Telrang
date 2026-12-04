using System.Text.Json;
using System.Text.Json.Serialization;
using Telrang.Core.Polls;

namespace Telrang.Core.Tests;

/// <summary>DESIGN.md §35.3: the validator rules for "Only if", the model's JSON and the draft round trip.</summary>
public class ShowIfValidatorTests
{
    private static OptionDraft O(string label, string? key = null) => new() { Label = label, Key = key };

    private static QuestionDraft Choice(string prompt, string? key = null, string? page = null, ShowIfDraft? rule = null, bool other = false) => new()
    {
        Key = key,
        Prompt = prompt,
        Page = page,
        Type = PollType.Choice,
        AllowOther = other,
        Options = [O("Yes"), O("No")],
        ShowIf = rule,
    };

    private static QuestionDraft Number(string prompt, string? key = null, int decimals = 1) => new() { Key = key, Prompt = prompt, Type = PollType.Number, Decimals = decimals };

    private static ShowIfDraft Rule(params ShowTestDraft[] tests) => new() { Cases = [new ShowCaseDraft { Tests = [.. tests] }] };
    private static ShowTestDraft T(string q, params string[] options) => new() { Question = q, Options = [.. options] };

    private static PollDraft Draft(params QuestionDraft[] qs) => new() { Title = "T", Questions = [.. qs] };

    private static DraftResult Run(PollDraft d, PollDefinition? existing = null, PollLimits? limits = null) =>
        PollDraftValidator.Validate(d, limits ?? PollLimits.Default, existing);

    private static PollDefinition Ok(PollDraft d, PollDefinition? existing = null)
    {
        var r = Run(d, existing);
        Assert.True(r.Success, string.Join("; ", r.Errors.Select(e => $"{e.Field}: {e.Message}")));
        return r.Definition!;
    }

    private static IReadOnlyList<DraftError> Fail(PollDraft d, PollDefinition? existing = null, PollLimits? limits = null)
    {
        var r = Run(d, existing, limits);
        Assert.Null(r.Definition);
        return r.Errors;
    }

    private static void Has(IReadOnlyList<DraftError> errors, string field, string text = "") =>
        Assert.Contains(errors, e => e.Field == field && e.Message.Contains(text, StringComparison.Ordinal));

    // A two-question poll whose second question is conditional; the first has stored options.
    private static PollDefinition Stored(Action<PollDraft>? tweak = null)
    {
        var d = Draft(Choice("Attending", "q1"), Choice("Diet", "q2", rule: Rule(T("q1", "yes"))));
        tweak?.Invoke(d);
        return Ok(d);
    }

    // ---- accepted ----

    [Fact]
    public void A_rule_on_a_later_question_is_kept_with_the_final_keys()
    {
        var def = Ok(Draft(Choice("A", "x", other: true), Choice("B", rule: Rule(T("x", "yes", Conditions.OtherKey)))));
        Assert.Null(def.Questions[0].ShowIf);
        var test = def.Questions[1].ShowIf!.Cases[0].Tests[0];
        Assert.Equal("q1", test.Question);
        Assert.Equal(["yes", Conditions.OtherKey], test.Options);
    }

    [Fact]
    public void Draft_keys_map_to_final_keys_including_options_with_draft_keys()
    {
        var a = Choice("A", "tmp-a");
        a.Options = [O("Red", "o-red"), O("Blue", "o-blue")];
        var def = Ok(Draft(a, Choice("B", rule: Rule(T("tmp-a", "o-blue")))));
        var test = def.Questions[1].ShowIf!.Cases[0].Tests[0];
        Assert.Equal(("q1", "blue"), (test.Question, test.Options[0]));
    }

    [Fact]
    public void Number_range_and_answered_tests_fit()
    {
        var def = Ok(Draft(Number("Guests", "g"), Choice("A", "a"),
            Choice("B", rule: new ShowIfDraft { Cases = [new ShowCaseDraft { Tests = [new ShowTestDraft { Question = "g", Min = 2, Max = 5.5m }, T("a")] }] })));
        var tests = def.Questions[2].ShowIf!.Cases[0].Tests;
        Assert.Equal((2m, 5.5m), (tests[0].Min, tests[0].Max));
        Assert.Empty(tests[1].Options);
    }

    [Fact]
    public void A_ranked_question_can_be_tested()
    {
        var ranked = new QuestionDraft { Key = "r", Prompt = "R", Type = PollType.Ranked, Options = [O("A"), O("B")] };
        Ok(Draft(ranked, Choice("B", rule: Rule(T("r", "a")))));
    }

    [Fact]
    public void A_group_and_a_page_can_have_rules()
    {
        var draft = new PollDraft
        {
            Title = "T",
            Pages = [new PageDraft { Key = "p1", Title = "One" }, new PageDraft { Key = "p2", Title = "Two", ShowIf = Rule(T("q1", "yes")) }],
            Groups = [new GroupDraft { Key = "g1", Title = "G", ShowIf = Rule(T("q1", "yes")) }],
            Questions =
            [
                Choice("A", "q1", "p1"),
                new QuestionDraft { Prompt = "B", Page = "p2", Group = "g1", Type = PollType.Choice, Options = [O("X"), O("Y")] },
            ],
        };
        var def = Ok(draft);
        Assert.Equal("q1", def.Pages[1].ShowIf!.Cases[0].Tests[0].Question);
        Assert.Equal("q1", def.Groups[0].ShowIf!.Cases[0].Tests[0].Question);
        Assert.Null(def.Pages[0].ShowIf);
    }

    [Fact]
    public void A_group_rule_may_look_at_a_question_on_its_own_page()
    {
        var draft = new PollDraft
        {
            Title = "T",
            Groups = [new GroupDraft { Key = "g1", Title = "G", ShowIf = Rule(T("q1", "yes")) }],
            Questions = [Choice("A", "q1"), new QuestionDraft { Prompt = "B", Group = "g1", Type = PollType.Choice, Options = [O("X"), O("Y")] }],
        };
        Ok(draft);
    }

    [Fact]
    public void An_empty_rule_is_no_rule()
    {
        var def = Ok(Draft(Choice("A"), Choice("B", rule: new ShowIfDraft())));
        Assert.Null(def.Questions[1].ShowIf);
    }

    // ---- refused ----

    [Fact]
    public void The_test_must_name_an_existing_earlier_question()
    {
        Has(Fail(Draft(Choice("A"), Choice("B", rule: Rule(T("zzz", "yes"))))), "questions[1].showIf.cases[0].tests[0].question");
        Has(Fail(Draft(Choice("A", rule: Rule(T("k", "yes"))), Choice("B", "k"))), "questions[0].showIf.cases[0].tests[0].question", "before");
        Has(Fail(Draft(Choice("A", "k", rule: Rule(T("k", "yes"))), Choice("B"))), "questions[0].showIf.cases[0].tests[0].question");
        Has(Fail(Draft(Choice("A"), Choice("B", rule: Rule(T("", "yes"))))), "questions[1].showIf.cases[0].tests[0].question");
    }

    [Fact]
    public void A_page_rule_needs_a_question_on_an_earlier_page()
    {
        var draft = new PollDraft
        {
            Title = "T",
            Pages = [new PageDraft { Key = "p1", Title = "One" }, new PageDraft { Key = "p2", Title = "Two", ShowIf = Rule(T("b", "yes")) }],
            Questions = [Choice("A", "a", "p1"), Choice("B", "b", "p2")],
        };
        Has(Fail(draft), "pages[1].showIf.cases[0].tests[0].question", "earlier page");
    }

    [Fact]
    public void Page_one_is_unconditional()
    {
        var draft = new PollDraft
        {
            Title = "T",
            Pages = [new PageDraft { Key = "p1", Title = "One", ShowIf = Rule(T("a", "yes")) }],
            Questions = [Choice("A", "a", "p1")],
        };
        Has(Fail(draft), "pages[0].showIf", "first page");
    }

    [Fact]
    public void Options_must_exist_on_the_question()
    {
        Has(Fail(Draft(Choice("A", "a"), Choice("B", rule: Rule(T("a", "maybe"))))), "questions[1].showIf.cases[0].tests[0].options");
        // Other only when the question offers it.
        Has(Fail(Draft(Choice("A", "a"), Choice("B", rule: Rule(T("a", Conditions.OtherKey))))), "questions[1].showIf.cases[0].tests[0].options");
    }

    [Fact]
    public void The_test_must_fit_the_type()
    {
        var text = new QuestionDraft { Key = "t", Prompt = "T", Type = PollType.Text };
        Has(Fail(Draft(text, Choice("B", rule: Rule(T("t", "x"))))), "questions[1].showIf.cases[0].tests[0].options");
        Ok(Draft(text, Choice("B", rule: Rule(T("t")))));
        Has(Fail(Draft(Choice("A", "a"), Choice("B", rule: new ShowIfDraft { Cases = [new ShowCaseDraft { Tests = [new ShowTestDraft { Question = "a", Min = 1 }] }] }))),
            "questions[1].showIf.cases[0].tests[0].min");
        Has(Fail(Draft(Number("N", "n"), Choice("B", rule: new ShowIfDraft { Cases = [new ShowCaseDraft { Tests = [new ShowTestDraft { Question = "n", Options = ["x"] }] }] }))),
            "questions[1].showIf.cases[0].tests[0].options");
    }

    [Fact]
    public void Number_range_respects_order_and_decimals()
    {
        ShowIfDraft R(decimal? min, decimal? max) => new() { Cases = [new ShowCaseDraft { Tests = [new ShowTestDraft { Question = "n", Min = min, Max = max }] }] };
        Has(Fail(Draft(Number("N", "n"), Choice("B", rule: R(5, 2)))), "questions[1].showIf.cases[0].tests[0].min", "Lower the minimum");
        Has(Fail(Draft(Number("N", "n", decimals: 1), Choice("B", rule: R(1.25m, null)))), "questions[1].showIf.cases[0].tests[0].min", "decimal places");
        Has(Fail(Draft(Number("N", "n", decimals: 0), Choice("B", rule: R(null, 1.5m)))), "questions[1].showIf.cases[0].tests[0].max", "whole number");
        Ok(Draft(Number("N", "n", decimals: 2), Choice("B", rule: R(1.25m, 1.25m))));
    }

    [Fact]
    public void Limits_on_cases_tests_and_empty_cases()
    {
        var qs = Enumerable.Range(1, 6).Select(i => Choice("Q" + i, "k" + i)).ToList();
        ShowIfDraft Cases(int n) => new() { Cases = Enumerable.Range(0, n).Select(_ => new ShowCaseDraft { Tests = [T("k1", "yes")] }).ToList() };
        Ok(Draft([.. qs, Choice("X", rule: Cases(3))]));
        Has(Fail(Draft([.. qs, Choice("X", rule: Cases(4))])), "questions[6].showIf.cases", "at most 3");
        ShowIfDraft Tests(int n) => Rule(Enumerable.Range(1, n).Select(i => T("k" + i, "yes")).ToArray());
        Ok(Draft([.. qs, Choice("X", rule: Tests(5))]));
        Has(Fail(Draft([.. qs, Choice("X", rule: Tests(6))])), "questions[6].showIf.cases[0].tests", "at most 5");
        Has(Fail(Draft([.. qs, Choice("X", rule: new ShowIfDraft { Cases = [new ShowCaseDraft()] })])), "questions[6].showIf.cases[0]", "Add a test");
        // The limits are the PollLimits' own.
        Has(Fail(Draft([.. qs, Choice("X", rule: Cases(2))]), limits: new PollLimits(ShowCasesMax: 1)), "questions[6].showIf.cases");
    }

    [Fact]
    public void No_two_tests_on_one_question_in_a_case()
    {
        Has(Fail(Draft(Choice("A", "a"), Choice("B", rule: Rule(T("a", "yes"), T("a", "no"))))), "questions[1].showIf.cases[0].tests[1].question", "once");
        // Across cases the same question is fine.
        Ok(Draft(Choice("A", "a"), Choice("B", rule: new ShowIfDraft { Cases = [new ShowCaseDraft { Tests = [T("a", "yes")] }, new ShowCaseDraft { Tests = [T("a", "no")] }] })));
    }

    // ---- edits ----

    [Fact]
    public void Removing_a_question_a_rule_uses_is_an_error_on_the_item_holding_the_rule()
    {
        var existing = Stored();
        var d = PollDraft.FromDefinition(existing);
        d.Questions.RemoveAt(0);
        d.Questions.Insert(0, Choice("New"));
        var errors = Fail(d, existing);
        Assert.Contains(errors, e => e.Field == "questions[1].showIf" && e.Message == "Change the rule or remove it.");
    }

    [Fact]
    public void Removing_an_option_a_rule_uses_is_an_error_on_the_item_holding_the_rule()
    {
        var existing = Stored();
        var d = PollDraft.FromDefinition(existing);
        d.Questions[0].Options.RemoveAt(0); // "Yes"
        d.Questions[0].Options.Add(O("Maybe"));
        Assert.Contains(Fail(d, existing), e => e.Field == "questions[1].showIf" && e.Message == "Change the rule or remove it.");
    }

    [Fact]
    public void An_edit_may_add_change_and_remove_rules()
    {
        var existing = Stored();
        var d = PollDraft.FromDefinition(existing);
        d.Questions[1].ShowIf = Rule(T("q1", "no"));
        var changed = Ok(d, existing);
        Assert.Equal(["no"], changed.Questions[1].ShowIf!.Cases[0].Tests[0].Options);

        var d2 = PollDraft.FromDefinition(changed);
        d2.Questions[1].ShowIf = null;
        d2.Questions[0].Options.Add(O("Maybe"));
        d2.Questions.Add(Choice("Third", rule: Rule(T("q2", "yes"))));
        var removed = Ok(d2, changed);
        Assert.Null(removed.Questions[1].ShowIf);
        Assert.Equal("q2", removed.Questions[2].ShowIf!.Cases[0].Tests[0].Question);
    }

    [Fact]
    public void A_new_option_added_by_an_edit_can_be_ticked_through_its_draft_key()
    {
        var existing = Stored();
        var d = PollDraft.FromDefinition(existing);
        d.Questions[0].Options.Add(O("Maybe", "fresh"));
        d.Questions[1].ShowIf = Rule(T("q1", "fresh"));
        var def = Ok(d, existing);
        Assert.Equal(["_1"], def.Questions[1].ShowIf!.Cases[0].Tests[0].Options);
    }

    // ---- model and JSON ----

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public void FromDefinition_round_trips_rules_through_the_validator()
    {
        var existing = Ok(new PollDraft
        {
            Title = "T",
            Pages = [new PageDraft { Key = "p1", Title = "One" }, new PageDraft { Key = "p2", Title = "Two", ShowIf = Rule(T("q1", "yes")) }],
            Groups = [new GroupDraft { Key = "g1", Title = "G", ShowIf = Rule(T("q1", "no")) }],
            Questions = [Choice("A", "q1", "p1"), new QuestionDraft { Prompt = "B", Page = "p2", Group = "g1", Type = PollType.Number, ShowIf = Rule(T("q1")) }],
        });
        var again = Ok(PollDraft.FromDefinition(existing), existing);
        Assert.Equal(existing.Pages[1].ShowIf, again.Pages[1].ShowIf, new RuleComparer());
        Assert.Equal(existing.Groups[0].ShowIf, again.Groups[0].ShowIf, new RuleComparer());
        Assert.Equal(existing.Questions[1].ShowIf, again.Questions[1].ShowIf, new RuleComparer());
    }

    private sealed class RuleComparer : IEqualityComparer<ShowIf?>
    {
        public bool Equals(ShowIf? a, ShowIf? b) => Json(a) == Json(b);
        public int GetHashCode(ShowIf? o) => Json(o).GetHashCode();
        private static string Json(ShowIf? r) => JsonSerializer.Serialize(r, Web);
    }

    [Fact]
    public void Json_has_no_showIf_property_when_there_is_no_rule_and_reads_old_json()
    {
        var def = Ok(Draft(Choice("A", "q1"), Choice("B", rule: Rule(T("q1", "yes")))));
        var json = JsonSerializer.Serialize(def, Web);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"showIf\""));
        var back = JsonSerializer.Deserialize<PollDefinition>(json, Web)!;
        Assert.Equal(json, JsonSerializer.Serialize(back, Web));
        Assert.Equal(["yes"], back.Questions[1].ShowIf!.Cases[0].Tests[0].Options);

        var plain = JsonSerializer.Serialize(Ok(Draft(Choice("A"), Choice("B"))), Web);
        Assert.DoesNotContain("showIf", plain, StringComparison.OrdinalIgnoreCase);
        var paged = JsonSerializer.Serialize(Ok(new PollDraft
        {
            Title = "T", Pages = [new PageDraft { Key = "p1", Title = "P" }], Groups = [new GroupDraft { Key = "g1", Title = "G" }],
            Questions = [new QuestionDraft { Prompt = "A", Page = "p1", Group = "g1", Type = PollType.Text }]
        }), Web);
        Assert.DoesNotContain("showIf", paged, StringComparison.OrdinalIgnoreCase);

        // A definition stored before §35 reads unchanged.
        const string old = """{"title":"T","descriptionMarkdown":"","questions":[{"key":"q1","type":"Ranked","options":[{"key":"a","label":"A","descriptionMarkdown":""},{"key":"b","label":"B","descriptionMarkdown":""}],"page":"p1","group":null}],"pages":[{"key":"p1","title":"One","descriptionMarkdown":""}],"groups":[]}""";
        var read = JsonSerializer.Deserialize<PollDefinition>(old, Web)!;
        Assert.Null(read.Questions[0].ShowIf);
        Assert.Null(read.Pages[0].ShowIf);
        Assert.DoesNotContain("showIf", JsonSerializer.Serialize(read, Web), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Draft_json_round_trips_rules()
    {
        var d = Draft(Choice("A", "q1"), Choice("B", rule: Rule(T("q1", "yes"))));
        d.Questions[1].ShowIf!.Cases[0].Tests[0].Not = true;
        var back = JsonSerializer.Deserialize<PollDraft>(JsonSerializer.Serialize(d, Web), Web)!;
        var t = back.Questions[1].ShowIf!.Cases[0].Tests[0];
        Assert.Equal(("q1", true), (t.Question, t.Not));
        Assert.Equal(["yes"], t.Options);
    }

    // ---- form input with nulls (a restored browser draft) ----

    [Fact]
    public void Nulls_in_a_rule_are_errors_never_exceptions()
    {
        // JSON can carry null where the model has non-null lists and strings.
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var first = JsonSerializer.Deserialize<ShowIfDraft>("""{"cases":[{"tests":[{"question":null,"options":null}]},null,{"tests":null}]}""", web)!;
        var second = JsonSerializer.Deserialize<ShowIfDraft>("""{"cases":[{"tests":[null,{"question":"x","options":[null]}]}]}""", web)!;
        var d = Draft(Choice("Attending", "x"), Choice("Diet", rule: first), Choice("Notes", rule: second));

        var errors = Fail(d);
        Assert.True(errors.Count >= 5, string.Join("; ", errors.Select(e => $"{e.Field}: {e.Message}")));
        Has(errors, "questions[1].showIf.cases[0].tests[0].question");
        Has(errors, "questions[1].showIf.cases[1]");
        Has(errors, "questions[1].showIf.cases[2]");
        Has(errors, "questions[2].showIf.cases[0].tests[0].question");
        Has(errors, "questions[2].showIf.cases[0].tests[1].options");

        // The line names what it can and skips the rest.
        Assert.Equal("Only if a removed question is answered", Conditions.Describe(first, d));
        Assert.Equal("Only if Attending is answered", Conditions.Describe(second, d));
        Assert.Equal("", Conditions.Describe(new ShowIfDraft { Cases = null! }, d));
    }
}
