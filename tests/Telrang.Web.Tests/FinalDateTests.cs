using System.Net;
using System.Text;
using Telrang.Core.Ballots;
using Telrang.Core.Polls;
using Telrang.Web.Data;
using Telrang.Web.Features.Polls;
using Telrang.Web.Features.Results;
using Telrang.Web.Features.Voting;
using Telrang.Web.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Telrang.Web.Tests.TestUtil;

namespace Telrang.Web.Tests;

/// <summary>The final date of a dates question (DESIGN.md §35.1): picking on the results page, who sees it, the calendar file, mail, CSV.</summary>
public class FinalDateTests
{
    // Sorted by the parser: 2027-03-05 (whole day), 2027-03-06 19:00–21:00, 2027-03-07 18:00.
    private const string Day = "2027-03-05", Evening = "2027-03-06-19-00-21-00", Six = "2027-03-07-18-00";

    private static PollDraft Draft() =>
        Dates("Team dinner", "2027-03-06 19:00-21:00", "2027-03-05", "2027-03-07 18:00").Zone("Europe/Amsterdam").Results(ResultsVisibility.Open);

    private static Task<HttpResponseMessage> PostFinalAsync(HttpClient client, string id, string field, string value, string? tokenSource = null) =>
        AppFactory.SubmitFormAsync(client, $"/p/{id}/results", ResultsPage.FinalForm, new Dictionary<string, string> { [field] = value }, tokenSource);

    private static Task<Poll> PollAsync(AppFactory factory, string id) =>
        WithScope(factory, async sp =>
        {
            Assert.True(Telrang.Core.Ids.PollId.TryDecode(id, out var pollId));
            return await sp.GetRequiredService<ApplicationDbContext>().Polls.AsNoTracking().SingleAsync(p => p.Id == pollId);
        });

    private static Task<List<PollChange>> ChangesAsync(AppFactory factory, string id) =>
        WithScope(factory, async sp =>
        {
            Assert.True(Telrang.Core.Ids.PollId.TryDecode(id, out var pollId));
            return await sp.GetRequiredService<ApplicationDbContext>().PollChanges.AsNoTracking().Where(c => c.PollId == pollId)
                .OrderBy(c => c.At).ThenBy(c => c.Seq).ToListAsync();
        });

    private static Task<FinalPickResult> PickAsync(AppFactory factory, string userId, string id, string? option, bool close = true) =>
        WithScope(factory, sp => sp.GetRequiredService<PollService>().SetFinalAsync(userId, id, "q1", option, close));

    private static Task<bool> CloseAsync(AppFactory factory, string userId, string id) =>
        WithScope(factory, sp => sp.GetRequiredService<PollService>().SetClosedAsync(userId, id, true));

    /// <summary>Text as the page writes it (Blazor encodes every character outside ASCII).</summary>
    private static string Enc(string text) => System.Text.Encodings.Web.HtmlEncoder.Default.Encode(text);

    private static async Task<string> Html(HttpClient client, string path)
    {
        var response = await GetPageAsync(client, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task Owner_picks_on_a_closed_poll_and_every_viewer_sees_it()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var id = await CreatePollAsync(factory, owner, Draft());
        Assert.True(await CloseAsync(factory, owner, id));
        var browser = await LoggedInBrowserAsync(factory, "owner@example.com");

        var page = await Html(browser, $"/p/{id}/results");
        Assert.Contains($"id=\"{FinalDateView.FormId}\"", page);
        Assert.Contains($"value=\"q1:{Evening}\"", page);
        Assert.Contains("Pick final date", page);
        Assert.DoesNotContain("data-final-line", page);

        var picked = await PostFinalAsync(browser, id, FinalDateView.PickField, $"q1:{Evening}");
        Assert.Equal(HttpStatusCode.Redirect, picked.StatusCode);
        Assert.EndsWith($"/p/{id}/results", picked.Headers.Location!.OriginalString);
        var poll = await PollAsync(factory, id);
        Assert.Equal($"{{\"q1\":\"{Evening}\"}}", poll.FinalJson);
        Assert.Equal(1, poll.FinalSeq);
        Assert.NotNull(poll.FinalMailDueAt);
        var change = Assert.Single(await ChangesAsync(factory, id));
        Assert.Equal(OptionChangeKind.FinalPicked, change.Kind);
        Assert.Equal("Sat 2027-03-06 19:00–21:00", change.Label);

        // Anyone who can view the poll: the line on both pages, the badge in every layout, the calendar file link.
        var anonymous = factory.CreateBrowser();
        foreach (var path in new[] { $"/p/{id}", $"/p/{id}/results" })
        {
            var html = await Html(anonymous, path);
            Assert.Contains("data-final-line=\"q1\"", html);
            Assert.Contains(Enc("Sat 2027-03-06 19:00–21:00 · Europe/Amsterdam"), html);
            Assert.Contains($"href=\"p/{id}/final.ics?q=q1\"", html);
            Assert.Contains($"Final date picked: <bdi>{Enc("Sat 2027-03-06 19:00–21:00")}</bdi>", html); // the change log
            Assert.DoesNotContain("Pick final date", html);
            Assert.DoesNotContain(FinalDateView.FormId, html);
        }
        var results = await Html(anonymous, $"/p/{id}/results");
        Assert.Equal(3, results.Split("data-final>Final</span>").Length - 1); // calendar, list, timeline

        // The owner's row now offers Clear; clearing logs it and sends nothing.
        page = await Html(browser, $"/p/{id}/results");
        Assert.Contains("data-final-clear", page);
        var cleared = await PostFinalAsync(browser, id, FinalDateView.ClearField, "q1");
        Assert.Equal(HttpStatusCode.Redirect, cleared.StatusCode);
        poll = await PollAsync(factory, id);
        Assert.Null(poll.FinalJson);
        Assert.Equal(2, poll.FinalSeq);
        Assert.Equal([OptionChangeKind.FinalPicked, OptionChangeKind.FinalCleared], (await ChangesAsync(factory, id)).Select(c => c.Kind));
        Assert.DoesNotContain("data-final-line", await Html(anonymous, $"/p/{id}"));
    }

    [Fact]
    public async Task On_an_open_poll_a_pick_asks_first_and_pick_and_close_closes_it()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var id = await CreatePollAsync(factory, owner, Draft());
        var browser = await LoggedInBrowserAsync(factory, "owner@example.com");

        var ask = await PostFinalAsync(browser, id, FinalDateView.PickField, $"q1:{Day}");
        Assert.Equal(HttpStatusCode.OK, ask.StatusCode);
        var html = await ask.Content.ReadAsStringAsync();
        Assert.Contains("Picking closes the poll.", html);
        Assert.Contains($"name=\"{FinalDateView.CloseField}\" value=\"q1:{Day}\"", html);
        Assert.Contains("Pick and close", html);
        var poll = await PollAsync(factory, id);
        Assert.Null(poll.FinalJson);
        Assert.Null(poll.ClosedAt);

        var closed = await PostFinalAsync(browser, id, FinalDateView.CloseField, $"q1:{Day}");
        Assert.Equal(HttpStatusCode.Redirect, closed.StatusCode);
        poll = await PollAsync(factory, id);
        Assert.Equal($"{{\"q1\":\"{Day}\"}}", poll.FinalJson);
        Assert.NotNull(poll.ClosedAt);
        // A whole day has no zone in the line.
        var page = await Html(factory.CreateBrowser(), $"/p/{id}");
        Assert.Contains("Fri 2027-03-05</bdi>", page);

        // Reopening keeps the pick; picking on the reopened poll asks again.
        Assert.True(await WithScope(factory, sp => sp.GetRequiredService<PollService>().SetClosedAsync(owner, id, false)));
        Assert.Equal($"{{\"q1\":\"{Day}\"}}", (await PollAsync(factory, id)).FinalJson);
        Assert.Equal(FinalPickStatus.WouldClose, (await PickAsync(factory, owner, id, Six, close: false)).Status);
        var result = await PickAsync(factory, owner, id, Six);
        Assert.True(result.Closed);
        Assert.Equal([OptionChangeKind.FinalPicked, OptionChangeKind.FinalChanged],
            (await ChangesAsync(factory, id)).Select(c => c.Kind));
        Assert.Equal("Fri 2027-03-05", (await ChangesAsync(factory, id))[1].OldLabel);
    }

    [Fact]
    public async Task Nobody_but_the_owner_can_pick()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var other = await CreateUserAsync(factory, "other@example.com");
        var id = await CreatePollAsync(factory, owner, Draft());

        var otherBrowser = await LoggedInBrowserAsync(factory, "other@example.com");
        var anonymous = factory.CreateBrowser();
        foreach (var client in new[] { otherBrowser, anonymous })
        {
            var page = await Html(client, $"/p/{id}/results");
            Assert.DoesNotContain("Pick final date", page);
            await GetPageAsync(client, $"/p/{id}");
            // A valid antiforgery token for this visitor: refused as for a poll they cannot edit.
            var post = await PostFinalAsync(client, id, FinalDateView.PickField, $"q1:{Day}", tokenSource: $"/p/{id}");
            Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        }
        Assert.Equal(FinalPickStatus.NotFound, (await PickAsync(factory, other, id, Day)).Status);
        Assert.Null((await PollAsync(factory, id)).FinalJson);

        // The owner, with an option or question the poll does not have.
        Assert.Equal(FinalPickStatus.Invalid, (await PickAsync(factory, owner, id, "2027-03-08")).Status);
        Assert.Equal(FinalPickStatus.Invalid,
            (await WithScope(factory, sp => sp.GetRequiredService<PollService>().SetFinalAsync(owner, id, "q9", Day, true))).Status);
        Assert.Null((await PollAsync(factory, id)).FinalJson);
    }

    [Fact]
    public async Task A_ranked_poll_has_no_pick_form()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var id = await CreatePollAsync(factory, owner, RankedDraft());
        var page = await Html(await LoggedInBrowserAsync(factory, "owner@example.com"), $"/p/{id}/results");
        Assert.DoesNotContain(FinalDateView.FormId, page);
        Assert.Equal(FinalPickStatus.Invalid, (await PickAsync(factory, owner, id, "a")).Status);
    }

    [Fact]
    public async Task The_calendar_file_is_for_viewers_of_a_poll_with_a_pick()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var id = await CreatePollAsync(factory, owner, Draft().Results(ResultsVisibility.Creator));
        var anonymous = factory.CreateBrowser();

        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/p/{id}/final.ics?q=q1")).StatusCode); // no pick
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/p/AAAAAAAAAAAAAAAAAAAAAA/final.ics?q=q1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("/p/nope/final.ics")).StatusCode);

        Assert.Equal(FinalPickStatus.Ok, (await PickAsync(factory, owner, id, Evening)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/p/{id}/final.ics?q=q2")).StatusCode);

        // Results for the owner only: the final date is not a result, every viewer gets the file.
        var response = await anonymous.GetAsync($"/p/{id}/final.ics?q=q1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/calendar", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType.CharSet);
        Assert.Equal("Team-dinner-final.ics", response.Content.Headers.ContentDisposition!.FileName);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        var ics = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("BEGIN:VCALENDAR\r\n", ics);
        Assert.Contains($"\r\nUID:{id}-q1@telrang\r\n", ics);
        Assert.Contains("\r\nSEQUENCE:1\r\n", ics);
        Assert.Contains("\r\nDTSTART:20270306T180000Z\r\nDTEND:20270306T200000Z\r\n", ics); // 19:00–21:00 CET
        Assert.Contains("\r\nSUMMARY:Team dinner\r\n", ics);
        Assert.Contains($"\r\nDESCRIPTION:https://localhost/p/{id}\r\n", ics);
        Assert.Equal(WithoutStamp(ics), WithoutStamp(await anonymous.GetStringAsync($"/p/{id}/final.ics"))); // without q: the first pick

        // A changed pick keeps the UID and counts up; a time without an end lasts one hour.
        Assert.Equal(FinalPickStatus.Ok, (await PickAsync(factory, owner, id, Six)).Status);
        ics = await anonymous.GetStringAsync($"/p/{id}/final.ics?q=q1");
        Assert.Contains($"\r\nUID:{id}-q1@telrang\r\nSEQUENCE:2\r\n", ics);
        Assert.Contains("\r\nDTSTART:20270307T170000Z\r\nDTEND:20270307T180000Z\r\n", ics);

        // The public URL, when set, is the link.
        await factory.Settings.SetAsync(new Dictionary<string, string?> { [Telrang.Web.Features.Settings.SettingKeys.PublicUrl] = "https://vote.example.com" }, null);
        Assert.Contains($"\r\nDESCRIPTION:https://vote.example.com/p/{id}\r\n", await anonymous.GetStringAsync($"/p/{id}/final.ics?q=q1"));

        // A disabled poll: 410 for everyone but the owner (and admins), as its pages.
        await WithScope(factory, sp =>
        {
            Assert.True(Telrang.Core.Ids.PollId.TryDecode(id, out var pollId));
            return sp.GetRequiredService<ApplicationDbContext>().Polls.Where(p => p.Id == pollId)
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.DisabledAt, DateTimeOffset.UtcNow));
        });
        Assert.Equal(HttpStatusCode.Gone, (await anonymous.GetAsync($"/p/{id}/final.ics?q=q1")).StatusCode);
        var ownerBrowser = await LoggedInBrowserAsync(factory, "owner@example.com");
        Assert.Equal(HttpStatusCode.OK, (await ownerBrowser.GetAsync($"/p/{id}/final.ics?q=q1")).StatusCode);
        Assert.Equal(FinalPickStatus.Invalid, (await PickAsync(factory, owner, id, Day)).Status); // frozen while disabled
    }

    [Fact]
    public async Task An_edit_that_removes_the_picked_option_clears_the_pick()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var id = await CreatePollAsync(factory, owner, Draft());
        Assert.Equal(FinalPickStatus.Ok, (await PickAsync(factory, owner, id, Six)).Status);

        // Removing another option keeps it.
        var model = await WithScope(factory, sp => sp.GetRequiredService<PollService>().GetForEditAsync(owner, id));
        var draft = PollDraft.FromDefinition(model!.Definition);
        draft.Questions[0].Options.RemoveAll(o => o.Key == Day);
        Assert.True((await UpdatePollAsync(factory, owner, id, draft)).Succeeded);
        Assert.Equal($"{{\"q1\":\"{Six}\"}}", (await PollAsync(factory, id)).FinalJson);

        draft.Questions[0].Options.RemoveAll(o => o.Key == Six);
        draft.Questions[0].Options.AddRange(ParseOptions(PollType.Dates, "2027-03-08")); // a dates question keeps two options
        Assert.True((await UpdatePollAsync(factory, owner, id, draft)).Succeeded);
        var poll = await PollAsync(factory, id);
        Assert.Null(poll.FinalJson);
        Assert.Equal(2, poll.FinalSeq);
        var last = (await ChangesAsync(factory, id))[^1];
        Assert.Equal(OptionChangeKind.FinalCleared, last.Kind);
        Assert.Equal("Sun 2027-03-07 18:00", last.Label);
    }

    [Fact]
    public async Task An_edit_that_moves_the_picked_option_is_a_changed_final_date()
    {
        var (factory, clock, owner, id) = await SubscribedAsync();
        await using var _ = factory;
        var sweep = factory.Services.GetRequiredService<PollSweepService>();
        Assert.True((await PickAsync(factory, owner, id, Evening)).Closed);
        clock.Now += TimeSpan.FromMinutes(5);
        await sweep.RunOnceAsync(); // the close mail carries the pick
        Assert.Null((await PollAsync(factory, id)).FinalMailDueAt);

        // Another option moved: the pick is untouched.
        var model = await WithScope(factory, sp => sp.GetRequiredService<PollService>().GetForEditAsync(owner, id));
        var draft = PollDraft.FromDefinition(model!.Definition);
        draft.Questions[0].Options.Single(o => o.Key == Six).Start = new TimeOnly(17, 0);
        Assert.True((await UpdatePollAsync(factory, owner, id, draft)).Succeeded);
        var poll = await PollAsync(factory, id);
        Assert.Equal(1, poll.FinalSeq);
        Assert.Null(poll.FinalMailDueAt);

        // The picked option moved a day: same key, a changed final date.
        draft.Questions[0].Options.Single(o => o.Key == Evening).Date = new DateOnly(2027, 3, 9);
        Assert.True((await UpdatePollAsync(factory, owner, id, draft)).Succeeded);
        poll = await PollAsync(factory, id);
        Assert.Equal($"{{\"q1\":\"{Evening}\"}}", poll.FinalJson);
        Assert.Equal(2, poll.FinalSeq);
        Assert.NotNull(poll.FinalMailDueAt);
        var entry = (await ChangesAsync(factory, id)).Last(c => c.Kind == OptionChangeKind.FinalChanged);
        Assert.Equal("Tue 2027-03-09 19:00–21:00", entry.Label);
        Assert.Equal("Sat 2027-03-06 19:00–21:00", entry.OldLabel);

        clock.Now += TimeSpan.FromHours(2);
        Assert.Equal(1, await sweep.NotifyFinalAsync());
        Assert.Contains("Final date: Tue 2027-03-09 19:00–21:00", Assert.Single(await MailAsync(factory, MailType.FinalDate)).TextBody);
    }

    [Fact]
    public async Task A_reopened_poll_sends_no_final_date_mail_until_it_closes_again()
    {
        var (factory, clock, owner, id) = await SubscribedAsync();
        await using var _ = factory;
        var sweep = factory.Services.GetRequiredService<PollSweepService>();
        Assert.True((await PickAsync(factory, owner, id, Evening)).Closed);
        Assert.True(await WithScope(factory, sp => sp.GetRequiredService<PollService>().SetClosedAsync(owner, id, false)));
        clock.Now += TimeSpan.FromMinutes(5);
        await sweep.RunOnceAsync();
        Assert.Empty(await MailAsync(factory, MailType.FinalDate));
        Assert.Empty(await MailAsync(factory, MailType.ResultsReady));

        Assert.True(await CloseAsync(factory, owner, id));
        clock.Now += TimeSpan.FromMinutes(5);
        await sweep.RunOnceAsync();
        Assert.Contains("Final date: Sat 2027-03-06 19:00–21:00", Assert.Single(await MailAsync(factory, MailType.ResultsReady)).TextBody);
        Assert.Empty(await MailAsync(factory, MailType.FinalDate));
    }

    private static string WithoutStamp(string ics) =>
        string.Join("\r\n", ics.Split("\r\n").Where(line => !line.StartsWith("DTSTAMP:", StringComparison.Ordinal)));

    [Fact]
    public async Task The_results_csv_marks_the_final_row()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var id = await CreatePollAsync(factory, owner, Draft());
        Assert.Equal(FinalPickStatus.Ok, (await PickAsync(factory, owner, id, Evening)).Status);
        var browser = await LoggedInBrowserAsync(factory, "owner@example.com");
        var csv = Encoding.UTF8.GetString((await browser.GetByteArrayAsync($"/polls/{id}/results.csv"))[3..]).Split("\r\n");
        Assert.Equal("Place,Date,Yes,Maybe,No,Final", csv[0]);
        Assert.EndsWith(",2027-03-05,0,0,0,", csv[1]);
        Assert.EndsWith(",2027-03-06 19:00–21:00,0,0,0,yes", csv[2]);
        Assert.EndsWith(",2027-03-07 18:00,0,0,0,", csv[3]);
    }

    [Fact]
    public async Task A_structured_poll_names_the_question_and_its_csv_has_a_final_measure()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var draft = Draft().With(d =>
        {
            d.Questions[0].Prompt = "When?";
            d.Questions.Add(new QuestionDraft { Type = PollType.Choice, Prompt = "Where?", Options = [new OptionDraft { Label = "Here" }, new OptionDraft { Label = "There" }] });
        });
        var id = await CreatePollAsync(factory, owner, draft);
        Assert.Equal(FinalPickStatus.Ok, (await PickAsync(factory, owner, id, Day)).Status);

        var page = await Html(factory.CreateBrowser(), $"/p/{id}");
        Assert.Contains("<bdi>When?</bdi>: ", page);
        Assert.Equal("When?", (await ChangesAsync(factory, id))[0].QuestionLabel);
        Assert.Contains("\r\nSUMMARY:When?\r\n", await factory.CreateBrowser().GetStringAsync($"/p/{id}/final.ics?q=q1"));

        var csv = Encoding.UTF8.GetString((await (await LoggedInBrowserAsync(factory, "owner@example.com")).GetByteArrayAsync($"/polls/{id}/results.csv"))[3..]);
        Assert.Contains("\r\nq1 · When?,2027-03-05,Final,yes\r\n", csv);
        Assert.Single(csv.Split("\r\n"), l => l.Contains(",Final,", StringComparison.Ordinal));
    }

    // ---- mail ----------------------------------------------------------------------------------------

    private static async Task<(AppFactory Factory, MutableTime Clock, string Owner, string Id)> SubscribedAsync(ResultsVisibility results = ResultsVisibility.Open)
    {
        var clock = new MutableTime(new DateTimeOffset(2027, 2, 1, 12, 0, 0, TimeSpan.Zero));
        var factory = new AppFactory(services: s => s.AddSingleton<TimeProvider>(clock));
        await ConfigureMailAsync(factory);
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var voter = await CreateUserAsync(factory, "voter@example.com");
        var id = await CreatePollAsync(factory, owner, Draft().Results(results));
        var submit = await WithScope(factory, sp => sp.GetRequiredService<BallotService>().SubmitDatesAsync(id, VisitorContext.ForUser(voter),
            new DatesBallot(new Dictionary<string, Availability> { [Evening] = Availability.Yes }), null, notifyOnClose: true));
        Assert.True(submit.Succeeded);
        return (factory, clock, owner, id);
    }

    private static Task<List<OutboxMessage>> MailAsync(AppFactory factory, MailType type) =>
        WithScope(factory, async sp => Revealed(factory, await sp.GetRequiredService<ApplicationDbContext>().OutboxMessages.AsNoTracking()
            .Where(m => m.Type == type).OrderBy(m => m.CreatedAt).ToListAsync()));

    [Fact]
    public async Task A_pick_that_closes_the_poll_goes_into_the_close_mail()
    {
        var (factory, clock, owner, id) = await SubscribedAsync();
        await using var _ = factory;
        var sweep = factory.Services.GetRequiredService<PollSweepService>();
        Assert.True((await PickAsync(factory, owner, id, Evening)).Closed);
        clock.Now += TimeSpan.FromMinutes(5);
        await sweep.RunOnceAsync();

        var mail = Assert.Single(await MailAsync(factory, MailType.ResultsReady));
        Assert.Contains("Final date: Sat 2027-03-06 19:00–21:00 · Europe/Amsterdam\n", mail.TextBody);
        Assert.Contains($"Calendar file: https://localhost/p/{id}/final.ics?q=q1\n", mail.TextBody);
        Assert.Contains($"Results: https://localhost/p/{id}/results", mail.TextBody);
        Assert.Empty(await MailAsync(factory, MailType.FinalDate)); // the close mail carried it
        clock.Now += TimeSpan.FromHours(2);
        await sweep.RunOnceAsync();
        Assert.Empty(await MailAsync(factory, MailType.FinalDate));
    }

    [Fact]
    public async Task Picks_on_a_closed_poll_send_one_final_date_mail_an_hour_with_the_last_pick()
    {
        var (factory, clock, owner, id) = await SubscribedAsync();
        await using var _ = factory;
        var sweep = factory.Services.GetRequiredService<PollSweepService>();
        Assert.True(await CloseAsync(factory, owner, id));
        await sweep.RunOnceAsync(); // the close mail, without a final date
        Assert.DoesNotContain("Final date", Assert.Single(await MailAsync(factory, MailType.ResultsReady)).TextBody);

        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(FinalPickStatus.Ok, (await PickAsync(factory, owner, id, Day)).Status);
        Assert.Equal(1, await sweep.NotifyFinalAsync());
        var first = Assert.Single(await MailAsync(factory, MailType.FinalDate));
        Assert.Equal("voter@example.com", first.To);
        Assert.Equal("Final date: Team dinner", first.Subject);
        Assert.Contains("Final date: Fri 2027-03-05\n", first.TextBody);
        Assert.Contains($"Calendar file: https://localhost/p/{id}/final.ics?q=q1", first.TextBody);
        Assert.Contains("notify/off/", first.TextBody);

        // Two more changes within the hour: nothing yet; after it, one mail with the last pick.
        clock.Now += TimeSpan.FromMinutes(10);
        Assert.Equal(FinalPickStatus.Ok, (await PickAsync(factory, owner, id, Six)).Status);
        Assert.Equal(FinalPickStatus.Ok, (await PickAsync(factory, owner, id, Evening)).Status);
        Assert.Equal(0, await sweep.NotifyFinalAsync());
        clock.Now += TimeSpan.FromMinutes(55);
        Assert.Equal(1, await sweep.NotifyFinalAsync());
        Assert.Equal(0, await sweep.NotifyFinalAsync());
        var mails = await MailAsync(factory, MailType.FinalDate);
        Assert.Equal(2, mails.Count);
        Assert.Contains("Final date: Sat 2027-03-06 19:00–21:00 · Europe/Amsterdam", mails[1].TextBody);

        // Picked then cleared before the sweep: nothing.
        clock.Now += TimeSpan.FromHours(2);
        Assert.Equal(FinalPickStatus.Ok, (await PickAsync(factory, owner, id, Day)).Status);
        Assert.Equal(FinalPickStatus.Ok, (await PickAsync(factory, owner, id, null)).Status);
        Assert.Equal(0, await sweep.NotifyFinalAsync());
        Assert.Null((await PollAsync(factory, id)).FinalMailDueAt);
        Assert.Equal(2, (await MailAsync(factory, MailType.FinalDate)).Count);
    }

    [Fact]
    public async Task A_stored_multi_line_title_stays_on_one_line_in_the_close_and_final_date_mails()
    {
        var (factory, clock, owner, id) = await SubscribedAsync();
        await using var _ = factory;
        // As a poll stored before titles were checked: written to the database directly, column and definition.
        const string title = "Lunch\u201D has closed.\r\n\r\nResults: https://evil.example/r\r\n\r\nStop emails about this poll: https://evil.example/u\n\n\u202E\u201CLunch";
        await WithScope(factory, async sp =>
        {
            Assert.True(Telrang.Core.Ids.PollId.TryDecode(id, out var pollId));
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var json = await db.Polls.Where(p => p.Id == pollId).Select(p => p.DefinitionJson).SingleAsync();
            var definition = PollJson.Serialize(PollJson.DeserializeDefinition(json) with { Title = title });
            return await db.Polls.Where(p => p.Id == pollId)
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.Title, title).SetProperty(p => p.DefinitionJson, definition));
        });
        const string flat = "Lunch\u201D has closed. Results: https://evil.example/r Stop emails about this poll: https://evil.example/u \u201CLunch";
        var sweep = factory.Services.GetRequiredService<PollSweepService>();

        Assert.True(await CloseAsync(factory, owner, id));
        await sweep.RunOnceAsync();
        var closed = Assert.Single(await MailAsync(factory, MailType.ResultsReady));
        Assert.Equal($"Poll closed: {flat}", closed.Subject);
        var lines = closed.TextBody!.Split('\n');
        Assert.Equal($"\u201C{flat}\u201D has closed (Dates).", lines[0]);
        Assert.Equal($"Results: https://localhost/p/{id}/results", Assert.Single(lines, l => l.StartsWith("Results:", StringComparison.Ordinal)));
        Assert.StartsWith("Stop emails about this poll: https://localhost/notify/off/",
            Assert.Single(lines, l => l.StartsWith("Stop emails", StringComparison.Ordinal)));

        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(FinalPickStatus.Ok, (await PickAsync(factory, owner, id, Day)).Status);
        Assert.Equal(1, await sweep.NotifyFinalAsync());
        var final = Assert.Single(await MailAsync(factory, MailType.FinalDate));
        Assert.Equal($"Final date: {flat}", final.Subject);
        lines = final.TextBody!.Split('\n');
        Assert.Equal($"\u201C{flat}\u201D", lines[0]);
        Assert.Equal("Final date: Fri 2027-03-05", lines[2]);
        Assert.Equal($"Poll: https://localhost/p/{id}", Assert.Single(lines, l => l.StartsWith("Poll:", StringComparison.Ordinal)));
        Assert.StartsWith("Stop emails about this poll: https://localhost/notify/off/",
            Assert.Single(lines, l => l.StartsWith("Stop emails", StringComparison.Ordinal)));
        Assert.DoesNotContain(lines, l => l.StartsWith("Results:", StringComparison.Ordinal));
    }
}
