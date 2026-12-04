using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Telrang.Core.Ballots;
using Telrang.Core.Polls;
using Telrang.Web.Data;
using Telrang.Web.Features.Polls;
using Telrang.Web.Features.Voting;
using Telrang.Web.Security;
using static Telrang.Web.Tests.TestUtil;

namespace Telrang.Web.Tests;

/// <summary>
/// DESIGN.md §35.3, the Web half: "Only if" rules on the static vote page without JavaScript (the server walks the pages that
/// apply, checks and stores only the questions shown), the same-page items rendered with their rule for js/show-if.js, rule
/// lines on results and the ballots view, change log entries, and copies keeping their rules.
/// </summary>
public partial class OnlyIfTests
{
    [GeneratedRegex("name=\"_carry\" value=\"([^\"]+)\"")]
    private static partial Regex CarryRegex();

    [GeneratedRegex("name=\"fid\" value=\"([^\"]+)\"")]
    private static partial Regex FormIdRegex();

    [GeneratedRegex("<input type=\"hidden\" name=\"r\" value=\"(\\d+)\"")]
    private static partial Regex ResponseRegex();

    private static ShowIfDraft If(string question, params string[] options) =>
        new() { Cases = [new ShowCaseDraft { Tests = [new ShowTestDraft { Question = question, Options = [.. options] }] }] };

    private static List<OptionDraft> Opts(params (string Key, string Label)[] o) => o.Select(x => new OptionDraft { Key = x.Key, Label = x.Label }).ToList();

    /// <summary>
    /// Three pages. "Attending": q1 Coming? (Yes/No, required), q2 Why not? (required text, only if q1 is No: same page, live),
    /// q3 Guests (number). "Diet", only if q1 is Yes: q4 Food (required, Vegan/Fish, Other), q5 Allergies (text, only if
    /// Guests is at least 1: an earlier page, decided by the server). "Last": q6 Anything else (text). Rules use draft keys.
    /// </summary>
    public static PollDraft Party() => new()
    {
        Title = "Party",
        ResultsVisibility = ResultsVisibility.Open,
        ShowBallots = true,
        Pages =
        [
            new PageDraft { Key = "a", Title = "Attending" },
            new PageDraft { Key = "b", Title = "Diet", ShowIf = If("~q1", "~y") },
            new PageDraft { Key = "c", Title = "Last" },
        ],
        Questions =
        [
            new QuestionDraft { Key = "~q1", Prompt = "Coming?", Type = PollType.Choice, Required = true, Page = "a", Options = Opts(("~y", "Yes"), ("~n", "No")) },
            new QuestionDraft { Key = "~q2", Prompt = "Why not?", Type = PollType.Text, Required = true, Page = "a", ShowIf = If("~q1", "~n") },
            new QuestionDraft { Key = "~q3", Prompt = "Guests", Type = PollType.Number, Page = "a", Min = 0, Max = 5 },
            new QuestionDraft
            {
                Key = "~q4", Prompt = "Food", Type = PollType.Choice, Required = true, AllowOther = true, Page = "b",
                Options = Opts(("~v", "Vegan"), ("~f", "Fish")),
            },
            new QuestionDraft
            {
                Key = "~q5", Prompt = "Allergies", Type = PollType.Text, Page = "b",
                ShowIf = new ShowIfDraft { Cases = [new ShowCaseDraft { Tests = [new ShowTestDraft { Question = "~q3", Min = 1 }] }] },
            },
            new QuestionDraft { Key = "~q6", Prompt = "Anything else", Type = PollType.Text, Page = "c" },
        ],
    };

    private static async Task<string> PageAsync(HttpClient client, string path)
    {
        var response = await GetPageAsync(client, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string id, string html, string? nav, params (string Key, string Value)[] fields)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", AppFactory.ScrapeAntiforgeryToken(html)),
            new("_handler", VotePage.VoteForm),
        };
        if (AppFactory.ScrapeFormStamp(html) is { } stamp) form.Add(new(FormGuard.StampField, stamp));
        if (FormIdRegex().Match(html) is { Success: true } f) form.Add(new(BallotForm.FormIdField, f.Groups[1].Value));
        if (ResponseRegex().Match(html) is { Success: true } r) form.Add(new(BallotForm.ResponseField, r.Groups[1].Value));
        if (CarryRegex().Match(html) is { Success: true } c) form.Add(new(VoteCarry.Field, c.Groups[1].Value));
        if (nav is not null) form.Add(new(VotePage.NavField, nav));
        form.AddRange(fields.Select(x => new KeyValuePair<string, string>(x.Key, x.Value)));
        return client.PostAsync($"/p/{id}", new FormUrlEncodedContent(form));
    }

    private static async Task<string> OkAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static void ExpectSaved(HttpResponseMessage response, string id)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.EndsWith($"/p/{id}?saved=1", response.Headers.Location!.ToString());
    }

    /// <summary>The page shown is number <paramref name="n"/> of the indicator and is titled <paramref name="title"/>.</summary>
    private static bool OnPage(string html, int n, string title) => html.Contains($"aria-current=\"step\">{n} · {title}</li>");

    /// <summary>The page indicator's entries, in order.</summary>
    private static List<string> Steps(string html) =>
        Regex.Matches(html, "<li class=\"vote-page-step[^\"]*\"[^>]*>([^<]*)</li>").Select(m => m.Groups[1].Value).ToList();

    private static IReadOnlyDictionary<string, string> Texts(AppFactory factory, Ballot row) =>
        row.TextCipher is null ? new Dictionary<string, string>() : factory.Services.GetRequiredService<ResponseTextProtection>().RevealTexts(row.PollId, row.TextCipher)!;

    // ---- the path through the pages --------------------------------------------------------------

    [Fact]
    public async Task Next_and_back_step_to_the_pages_that_apply_and_hidden_answers_are_not_stored()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        var id = await CreatePollAsync(factory, owner, Party());
        var browser = factory.CreateBrowser();

        // Nothing answered: Diet does not apply yet.
        var page1 = await PageAsync(browser, $"/p/{id}");
        Assert.Equal(["1 · Attending", "2 · Last"], Steps(page1));

        // Yes, two guests: Diet next, Allergies shown (decided by the server: no rule, no line).
        var diet = await OkAsync(await PostAsync(browser, id, page1, VotePage.NavNext, ("q1.c", "yes"), ("q3.number", "2")));
        Assert.True(OnPage(diet, 2, "Diet"));
        Assert.Equal(["1 · Attending", "2 · Diet", "3 · Last"], Steps(diet));
        Assert.Contains("name=\"q5.text\"", diet);
        Assert.DoesNotContain("Only if Guests", diet);

        // Back from Diet with answers there (they are kept in the carry), then No: Diet is skipped both ways.
        var back = await OkAsync(await PostAsync(browser, id, diet, VotePage.NavBack, ("q4.c", "vegan"), ("q5.text", "Nuts")));
        Assert.True(OnPage(back, 1, "Attending"));
        var last = await OkAsync(await PostAsync(browser, id, back, VotePage.NavNext, ("q1.c", "no"), ("q2.text", "Busy"), ("q3.number", "0")));
        Assert.True(OnPage(last, 2, "Last"));
        Assert.Equal(["1 · Attending", "2 · Last"], Steps(last));
        Assert.Contains("Submit", last);
        var again = await OkAsync(await PostAsync(browser, id, last, VotePage.NavBack, ("q6.text", "See you")));
        Assert.True(OnPage(again, 1, "Attending"));
        Assert.Matches("value=\"no\"\\s+checked", again);

        var last2 = await OkAsync(await PostAsync(browser, id, again, VotePage.NavNext, ("q1.c", "no"), ("q2.text", "Busy"), ("q3.number", "0")));
        Assert.Contains("See you", last2);
        ExpectSaved(await PostAsync(browser, id, last2, VotePage.NavSubmit, ("q6.text", "See you")), id);

        // The Diet answers given on the way were dropped, the free text with them.
        var row = Assert.Single(await BallotsAsync(factory, id));
        Assert.Contains("\"q1\":{\"keys\":[\"no\"]}", row.PayloadJson);
        Assert.DoesNotContain("\"q4\"", row.PayloadJson);
        Assert.DoesNotContain("\"q5\"", row.PayloadJson);
        Assert.Equal(["q2", "q6"], Texts(factory, row).Keys.Order());
        Assert.DoesNotContain("Nuts", string.Join(" ", Texts(factory, row).Values));
    }

    [Fact]
    public async Task A_hidden_required_question_does_not_block_and_a_shown_one_does()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        var id = await CreatePollAsync(factory, owner, Party());
        var browser = factory.CreateBrowser();
        var page1 = await PageAsync(browser, $"/p/{id}");

        // No: Why not? applies and is required.
        var missing = await OkAsync(await PostAsync(browser, id, page1, VotePage.NavNext, ("q1.c", "no")));
        Assert.True(OnPage(missing, 1, "Attending"));
        Assert.Contains("Why not?: Enter an answer.", missing);

        // Yes: Why not? is hidden, its required check is off; on Diet, Food is required and blocks.
        var diet = await OkAsync(await PostAsync(browser, id, page1, VotePage.NavNext, ("q1.c", "yes")));
        Assert.True(OnPage(diet, 2, "Diet"));
        Assert.DoesNotContain("name=\"q5.text\"", diet); // no guests: Allergies is left out
        var food = await OkAsync(await PostAsync(browser, id, diet, VotePage.NavNext));
        Assert.Contains("Food: Pick an option.", food);

        // No on page 1 and straight to Submit from the last page: the hidden required Food does not block.
        var last = await OkAsync(await PostAsync(browser, id, page1, VotePage.NavNext, ("q1.c", "no"), ("q2.text", "Away")));
        Assert.True(OnPage(last, 2, "Last"));
        ExpectSaved(await PostAsync(browser, id, last, VotePage.NavSubmit), id);
    }

    [Fact]
    public async Task Posted_answers_to_hidden_questions_are_ignored()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        var id = await CreatePollAsync(factory, owner, Party());
        var browser = factory.CreateBrowser();
        var page1 = await PageAsync(browser, $"/p/{id}");

        // Yes plus a forged Why not? and fields of a later page: neither is kept, also not checked (an invalid number).
        var diet = await OkAsync(await PostAsync(browser, id, page1, VotePage.NavNext,
            ("q1.c", "yes"), ("q2.text", "Forged text"), ("q4.c", "nonsense"), ("q6.text", "Early")));
        Assert.True(OnPage(diet, 2, "Diet"));
        var last = await OkAsync(await PostAsync(browser, id, diet, VotePage.NavNext, ("q4.c", "fish"), ("q5.text", "Forged allergy")));
        Assert.True(OnPage(last, 3, "Last"));
        Assert.DoesNotContain("Early", last);
        ExpectSaved(await PostAsync(browser, id, last, VotePage.NavSubmit), id);
        var row = Assert.Single(await BallotsAsync(factory, id));
        Assert.DoesNotContain("\"q2\"", row.PayloadJson);
        Assert.DoesNotContain("\"q5\"", row.PayloadJson);
        Assert.Contains("\"q4\":{\"keys\":[\"fish\"]}", row.PayloadJson);
        Assert.Null(row.TextCipher);

        // The service judges the same way whatever posts to it: hidden answers are dropped before the write.
        var bob = new VisitorContext(null, "voter-key-bob-00000000000000000000", null);
        await StructuredResultsTests.SubmitAsync(factory, id, bob, StructuredResultsTests.Answers(
            ("q1", new QuestionAnswer { Choice = new ChoiceBallot(["yes"]) }),
            ("q2", new QuestionAnswer { Text = "Hidden reason" }),
            ("q4", new QuestionAnswer { Choice = new ChoiceBallot(["vegan"]) }),
            ("q5", new QuestionAnswer { Text = "Hidden allergy" })), null);
        var stored = (await BallotsAsync(factory, id)).Single(b => b.Id != row.Id);
        Assert.Contains("\"q4\"", stored.PayloadJson);
        Assert.DoesNotContain("\"q2\"", stored.PayloadJson);
        Assert.DoesNotContain("\"q5\"", stored.PayloadJson);
        Assert.Null(stored.TextCipher);
    }

    [Fact]
    public async Task A_page_that_does_not_apply_is_not_shown_by_its_number()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        var id = await CreatePollAsync(factory, owner, Party());
        var browser = factory.CreateBrowser();

        var asked = await PageAsync(browser, $"/p/{id}?page=2");
        Assert.True(OnPage(asked, 1, "Attending"));
        Assert.DoesNotContain("name=\"q4.c\"", asked);
        var third = await PageAsync(browser, $"/p/{id}?page=3");
        Assert.True(OnPage(third, 2, "Last")); // a page that applies is shown, numbered among those that apply
    }

    // ---- drafts and editing a response ------------------------------------------------------------

    [Fact]
    public async Task A_resumed_draft_and_a_changed_response_are_judged_again()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        var voter = await CreateUserAsync(factory, "v@example.com");
        var id = await CreatePollAsync(factory, owner, Party().Voters(VoterMode.Accounts).With(d => d.ResultsVisibility = ResultsVisibility.AfterVote));
        var me = VisitorContext.ForUser(voter);

        // A draft that left off on Diet with Food answered, while Coming? says No (as after an edit of the poll or a stale page).
        var answers = StructuredResultsTests.Answers(
            ("q1", new QuestionAnswer { Choice = new ChoiceBallot(["no"]) }),
            ("q2", new QuestionAnswer { Text = "Away" }),
            ("q4", new QuestionAnswer { Choice = new ChoiceBallot(["vegan"]) }));
        Assert.True(await WithScope(factory, sp => sp.GetRequiredService<BallotService>().SaveDraftAsync(id, me, 0, new CarryState(2, answers))));

        var browser = await LoggedInBrowserAsync(factory, "v@example.com");
        var resumed = await PageAsync(browser, $"/p/{id}?page=2");
        Assert.True(OnPage(resumed, 1, "Attending")); // Diet does not apply: the nearest page before it
        Assert.Matches("value=\"no\"\\s+checked", resumed);
        var last = await OkAsync(await PostAsync(browser, id, resumed, VotePage.NavNext, ("q1.c", "no"), ("q2.text", "Away")));
        Assert.True(OnPage(last, 2, "Last"));
        ExpectSaved(await PostAsync(browser, id, last, VotePage.NavSubmit), id);
        var row = Assert.Single(await BallotsAsync(factory, id));
        Assert.DoesNotContain("\"q4\"", row.PayloadJson);

        // Changing the response: Yes now, and Diet comes in between; No again drops what was given there.
        var edit1 = await PageAsync(browser, $"/p/{id}?edit=1");
        Assert.Equal(["1 · Attending", "2 · Last"], Steps(edit1));
        var diet = await OkAsync(await PostAsync(browser, id, edit1, VotePage.NavNext, ("q1.c", "yes"), ("q3.number", "1")));
        Assert.True(OnPage(diet, 2, "Diet"));
        var last2 = await OkAsync(await PostAsync(browser, id, diet, VotePage.NavNext, ("q4.c", "fish"), ("q5.text", "Nuts")));
        Assert.True(OnPage(last2, 3, "Last"));
        ExpectSaved(await PostAsync(browser, id, last2, VotePage.NavSubmit), id);
        var yes = Assert.Single(await BallotsAsync(factory, id));
        Assert.Contains("\"q4\":{\"keys\":[\"fish\"]}", yes.PayloadJson);
        Assert.Equal(["q5"], Texts(factory, yes).Keys); // Why not? is hidden now: its old text went

        var edit2 = await PageAsync(browser, $"/p/{id}?edit=1");
        var last3 = await OkAsync(await PostAsync(browser, id, edit2, VotePage.NavNext, ("q1.c", "no"), ("q2.text", "Ill"), ("q3.number", "1")));
        Assert.True(OnPage(last3, 2, "Last"));
        ExpectSaved(await PostAsync(browser, id, last3, VotePage.NavSubmit), id);
        var no = Assert.Single(await BallotsAsync(factory, id));
        Assert.DoesNotContain("\"q4\"", no.PayloadJson);
        Assert.Equal(["q2"], Texts(factory, no).Keys);
    }

    // ---- the same page: rendered with the rule, for JS and without -------------------------------

    [Fact]
    public async Task A_same_page_follow_up_is_rendered_with_its_rule_as_data_and_its_line_without_js()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        var id = await CreatePollAsync(factory, owner, Party());
        var browser = factory.CreateBrowser();
        var raw = await (await GetPageAsync(browser, $"/p/{id}")).Content.ReadAsStringAsync();
        var page1 = WebUtility.HtmlDecode(raw);

        // The follow-up is a normal field without JS (not hidden, not disabled), with its rule line.
        Assert.Contains("data-show-root", page1);
        Assert.Contains("data-show-facts=\"{}\"", page1);
        var fieldset = Regex.Match(page1, "<fieldset[^>]*data-q=\"q2\"[^>]*>").Value;
        Assert.NotEmpty(fieldset);
        Assert.Contains("data-show-if=\"[[{\"q\":\"q1\",\"o\":[\"no\"]}]]\"", fieldset);
        Assert.DoesNotContain(" hidden", fieldset);
        Assert.DoesNotContain("disabled", fieldset);
        Assert.Contains("data-show-line=\"live\">Only if Coming? is No</div>", page1);
        Assert.Contains("name=\"q2.text\"", page1);
        // The rule is data in an encoded attribute, never a script.
        Assert.Contains("data-show-if=\"[[{&quot;q&quot;:&quot;q1&quot;", raw);
        Assert.DoesNotContain("<script>", raw);
    }

    [Fact]
    public void Page_rules_decide_earlier_pages_and_pass_facts_for_live_rules()
    {
        var draft = Party();
        // Allergies also looks at Food (on its page): live, with Guests (page 1) as a fact.
        draft.Questions[4].ShowIf!.Cases[0].Tests.Add(new ShowTestDraft { Question = "~q4", Options = ["~v"] });
        var def = Definition(draft);
        var diet = VoteLayout.Pages(def)[1];
        var answers = StructuredResultsTests.Answers(
            ("q1", new QuestionAnswer { Choice = new ChoiceBallot(["yes"]) }),
            ("q3", new QuestionAnswer { Number = new NumberBallot(2.5m) }));
        var rules = PageRules.For(def, diet, answers);
        Assert.True(rules.Live);
        var allergies = def.Questions[4];
        Assert.True(rules.Shows(allergies));
        Assert.Equal("Only if Guests is at least 1 and Food is Vegan", rules.For(allergies)!.Line);
        Assert.Equal("[[{\"q\":\"q3\",\"lo\":\"1\"},{\"q\":\"q4\",\"o\":[\"vegan\"]}]]", rules.For(allergies)!.Json);
        Assert.Equal("{\"q3\":{\"s\":true,\"t\":\"number\",\"a\":true,\"n\":\"2.5\"}}", rules.FactsJson);

        // The plain survey's Allergies looks only at page 1: decided, not live, no facts.
        var plain = Definition(Party());
        var decided = PageRules.For(plain, VoteLayout.Pages(plain)[1], answers);
        Assert.False(decided.Live);
        Assert.True(decided.Shows(plain.Questions[4]));
        Assert.Null(decided.For(plain.Questions[4]));
        var none = PageRules.For(plain, VoteLayout.Pages(plain)[1], StructuredResultsTests.Answers(("q1", new QuestionAnswer { Choice = new ChoiceBallot(["yes"]) })));
        Assert.False(none.Shows(plain.Questions[4]));
    }

    [Fact]
    public async Task Rule_lines_encode_option_labels()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        var draft = new PollDraft
        {
            Title = "Markup",
            ResultsVisibility = ResultsVisibility.Open,
            ShowBallots = true,
            Questions =
            [
                new QuestionDraft { Key = "~q1", Prompt = "Pick", Type = PollType.Choice, Options = Opts(("~a", "<b>bold</b>"), ("~b", "Plain")) },
                new QuestionDraft { Key = "~q2", Prompt = "Why", Type = PollType.Text, ShowIf = If("~q1", "~a") },
            ],
        };
        var id = await CreatePollAsync(factory, owner, draft);
        var browser = factory.CreateBrowser();
        var raw = await (await GetPageAsync(browser, $"/p/{id}")).Content.ReadAsStringAsync();
        Assert.Contains("Only if Pick is &lt;b&gt;bold&lt;/b&gt;", raw);
        Assert.DoesNotContain("<b>bold</b>", raw);

        await StructuredResultsTests.SubmitAsync(factory, id, new VisitorContext(null, "voter-key-ann-00000000000000000000", null),
            StructuredResultsTests.Answers(("q1", new QuestionAnswer { Choice = new ChoiceBallot(["plain"]) })), null);
        foreach (var path in new[] { $"/p/{id}/results", $"/p/{id}/results?view=ballots" })
        {
            var page = await (await GetPageAsync(browser, path)).Content.ReadAsStringAsync();
            Assert.Contains("Only if Pick is &lt;b&gt;bold&lt;/b&gt;", page);
            Assert.DoesNotContain("<b>bold</b>", page);
        }
    }

    // ---- results, change log, copies ------------------------------------------------------------

    [Fact]
    public async Task Results_and_the_ballots_view_carry_the_rule_lines()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        var id = await CreatePollAsync(factory, owner, Party());
        await StructuredResultsTests.SubmitAsync(factory, id, new VisitorContext(null, "voter-key-ann-00000000000000000000", null),
            StructuredResultsTests.Answers(
                ("q1", new QuestionAnswer { Choice = new ChoiceBallot(["yes"]) }),
                ("q4", new QuestionAnswer { Choice = new ChoiceBallot(["fish"]) })), "Ann");
        var anon = factory.CreateBrowser();

        var summary = await PageAsync(anon, $"/p/{id}/results");
        Assert.Contains("Only if Coming? is Yes", summary); // the Diet page
        Assert.Contains("Only if Coming? is No", summary); // Why not?
        Assert.Contains("Only if Guests is at least 1", summary); // Allergies
        var ballots = await PageAsync(anon, $"/p/{id}/results?view=ballots");
        Assert.Contains("Only if Coming? is Yes", ballots);
        Assert.Contains("Only if Guests is at least 1", ballots);
    }

    [Fact]
    public async Task Setting_changing_and_removing_a_rule_after_the_first_ballot_is_logged()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        var id = await CreatePollAsync(factory, owner, Party());
        var browser = factory.CreateBrowser();
        await StructuredResultsTests.SubmitAsync(factory, id, new VisitorContext(null, "voter-key-ann-00000000000000000000", null),
            StructuredResultsTests.Answers(("q1", new QuestionAnswer { Choice = new ChoiceBallot(["yes"]) }),
                ("q4", new QuestionAnswer { Choice = new ChoiceBallot(["fish"]) })), null);

        async Task<PollDraft> Stored() =>
            PollDraft.FromDefinition((await WithScope(factory, sp => sp.GetRequiredService<PollService>().GetForEditAsync(owner, id)))!.Definition);

        // The Diet page's rule changes, Anything else gets one, Why not? loses its own.
        var d = await Stored();
        d.Pages[1].ShowIf = new ShowIfDraft { Cases = [new ShowCaseDraft { Tests = [new ShowTestDraft { Question = "q1", Options = ["no"], Not = true }] }] };
        d.Questions[5].ShowIf = If("q1", "yes");
        d.Questions[1].ShowIf = null;
        var saved = await UpdatePollAsync(factory, owner, id, d);
        Assert.True(saved.Succeeded, string.Join(", ", saved.Errors));

        var log = (await WithScope(factory, sp =>
        {
            Assert.True(Telrang.Core.Ids.PollId.TryDecode(id, out var pollId));
            return Task.FromResult(sp.GetRequiredService<ApplicationDbContext>().PollChanges.Where(c => c.PollId == pollId).ToList());
        })).OrderBy(c => c.Seq).ToList();
        string Text(PollChange c) => PollText.ChangeText(c.Kind, c.Label, c.OldLabel, c.BallotCount, c.QuestionLabel, c.QuestionKey);
        Assert.Equal(
            ["Page “Diet” now only if Coming? is not No", "Question “Why not?” no longer conditional", "Question “Anything else” now only if Coming? is Yes"],
            log.Select(Text));

        // Every viewer sees them; a save without a rule change adds none.
        var page = ChangeLogTests.Unisolated(await PageAsync(browser, $"/p/{id}"));
        Assert.Contains("Page “Diet” now only if Coming? is not No", page);
        Assert.Contains("Question “Why not?” no longer conditional", page);
        var same = await Stored();
        same.Title = "Party!";
        Assert.True((await UpdatePollAsync(factory, owner, id, same)).Succeeded);
        var after = await WithScope(factory, sp =>
        {
            Assert.True(Telrang.Core.Ids.PollId.TryDecode(id, out var pollId));
            return Task.FromResult(sp.GetRequiredService<ApplicationDbContext>().PollChanges.Count(c => c.PollId == pollId
                && (c.Kind == OptionChangeKind.RuleSet || c.Kind == OptionChangeKind.RuleRemoved)));
        });
        Assert.Equal(3, after);
    }

    [Fact]
    public async Task A_copy_keeps_its_rules_on_new_keys()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        var id = await CreatePollAsync(factory, owner, Party());
        var original = Definition(Party());

        var copy = await WithScope(factory, sp => sp.GetRequiredService<PollService>().GetCopyAsync(owner, id));
        Assert.NotNull(copy);
        // Only what a rule names gets a key, a draft-only one; the rest have none, as in any copy.
        Assert.Equal(["~q1", null, "~q2", null, null, null], copy.Questions.Select(q => q.Key));
        Assert.Equal(["~o1", "~o2"], copy.Questions[0].Options.Select(o => o.Key));
        Assert.All(copy.Questions[3].Options, o => Assert.Null(o.Key));
        Assert.Equal("Only if Coming? is Yes", Conditions.Describe(copy.Pages[1].ShowIf, copy));
        Assert.Equal("Only if Coming? is No", Conditions.Describe(copy.Questions[1].ShowIf, copy));

        var copyId = await CreatePollAsync(factory, owner, copy);
        var stored = (await WithScope(factory, sp => sp.GetRequiredService<PollService>().GetForEditAsync(owner, copyId)))!.Definition;
        Assert.True(Conditions.SameRule(original.Pages[1].ShowIf, stored.Pages[1].ShowIf));
        Assert.True(Conditions.SameRule(original.Questions[1].ShowIf, stored.Questions[1].ShowIf));
        Assert.True(Conditions.SameRule(original.Questions[4].ShowIf, stored.Questions[4].ShowIf));
    }

    // ---- review fixes ----------------------------------------------------------------------------

    [Fact]
    public async Task Submit_on_the_last_page_so_far_moves_on_when_its_answer_makes_a_later_page_apply()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        var draft = Party().With(d =>
        {
            d.Pages.RemoveAt(2);
            d.Questions.RemoveAt(5);
        });
        var id = await CreatePollAsync(factory, owner, draft);
        var browser = factory.CreateBrowser();

        // Nothing answered: Diet does not apply, so page 1 is the last one and offers Submit.
        var page1 = await PageAsync(browser, $"/p/{id}");
        Assert.Equal(["1 · Attending"], Steps(page1));
        Assert.Contains("Submit ballot", page1);
        // Yes makes Diet apply: Submit shows it instead of saving.
        var diet = await OkAsync(await PostAsync(browser, id, page1, VotePage.NavSubmit, ("q1.c", "yes")));
        Assert.True(OnPage(diet, 2, "Diet"));
        Assert.Empty(await BallotsAsync(factory, id));
        ExpectSaved(await PostAsync(browser, id, diet, VotePage.NavSubmit, ("q4.c", "fish")), id);

        // No: Submit on page 1 saves at once.
        var other = factory.CreateBrowser();
        var start = await PageAsync(other, $"/p/{id}");
        ExpectSaved(await PostAsync(other, id, start, VotePage.NavSubmit, ("q1.c", "no"), ("q2.text", "Away")), id);
        Assert.Equal(2, (await BallotsAsync(factory, id)).Count);
    }

    [Fact]
    public async Task A_long_rule_line_is_clipped_whole_with_an_ellipsis_in_the_change_log()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "o@example.com");
        // "Only if Pick is " + 80 + " or " + 80 + " or " = 184 characters: the emoji (a surrogate pair) sits at 199 and 200.
        var third = new string('x', 15) + "\U0001F600zz";
        var draft = new PollDraft
        {
            Title = "Long",
            Questions =
            [
                new QuestionDraft { Key = "~q1", Prompt = "Pick", Type = PollType.Choice, Options = Opts(("~a", new string('a', 80)), ("~b", new string('b', 80)), ("~c", third)) },
                new QuestionDraft { Key = "~q2", Prompt = "Why", Type = PollType.Text },
            ],
        };
        var id = await CreatePollAsync(factory, owner, draft);
        var d = PollDraft.FromDefinition((await WithScope(factory, sp => sp.GetRequiredService<PollService>().GetForEditAsync(owner, id)))!.Definition);
        await StructuredResultsTests.SubmitAsync(factory, id, new VisitorContext(null, "voter-key-ann-00000000000000000000", null),
            StructuredResultsTests.Answers(("q1", new QuestionAnswer { Choice = new ChoiceBallot([d.Questions[0].Options[0].Key!]) })), null);

        d.Questions[1].ShowIf = If("q1", [.. d.Questions[0].Options.Select(o => o.Key!)]);
        var saved = await UpdatePollAsync(factory, owner, id, d);
        Assert.True(saved.Succeeded, string.Join(", ", saved.Errors));

        var entry = Assert.Single(await WithScope(factory, sp =>
        {
            Assert.True(Telrang.Core.Ids.PollId.TryDecode(id, out var pollId));
            return Task.FromResult(sp.GetRequiredService<ApplicationDbContext>().PollChanges.Where(c => c.PollId == pollId).ToList());
        }));
        Assert.Equal(OptionChangeKind.RuleSet, entry.Kind);
        Assert.True(entry.Label.Length <= PollChange.MaxLabelLength);
        Assert.EndsWith("x…", entry.Label); // cut before the emoji, never inside it
        Assert.StartsWith("Only if Pick is aaaa", entry.Label);
    }

    [Fact]
    public void Clip_keeps_text_elements_whole_and_marks_the_cut()
    {
        Assert.Equal("short", PollText.Clip("short", 10));
        Assert.Equal("abcdefghi…", PollText.Clip("abcdefghijklmnop", 10));
        // A surrogate pair across the cut is dropped whole; so is a letter with a combining mark.
        Assert.Equal("abcdefgh…", PollText.Clip("abcdefgh\U0001F600xyz", 10));
        Assert.Equal("abcdefgh…", PollText.Clip("abcdefghe\u0301xyz", 10));
        Assert.Equal("abc…", PollText.Clip("abc      defghijk", 10)); // no space before the ellipsis
        foreach (var n in Enumerable.Range(2, 30))
        {
            var clipped = PollText.Clip(string.Concat(Enumerable.Repeat("a\U0001F600", 20)), n);
            Assert.True(clipped.Length <= n);
            Assert.EndsWith("…", clipped);
            for (var k = 0; k < clipped.Length; k++)
            {
                if (char.IsHighSurrogate(clipped[k])) Assert.True(k + 1 < clipped.Length && char.IsLowSurrogate(clipped[++k]));
                else Assert.False(char.IsLowSurrogate(clipped[k]));
            }
        }
    }
}
