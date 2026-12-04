using System.Net;
using Microsoft.EntityFrameworkCore;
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
/// DESIGN.md §18.1: a dates option at a wall time the poll's zone skips (spring clock change) is refused on create and for
/// new or changed options on edit; a poll stored with one before stays viewable, votable and editable.
/// </summary>
public class ClockChangeTests
{
    private const string Zone = "Europe/Amsterdam"; // 2027-03-28: 02:00 → 03:00; 2027-10-31: 03:00 → 02:00

    private static DraftResult Check(PollDraft draft, PollDefinition? existing = null, string? defaultZone = null) =>
        PollParsing.Validate(draft, PollLimits.Default, existing: existing, defaultZone: defaultZone);

    [Theory]
    [InlineData("2027-03-28 02:30", "start")]
    [InlineData("2027-03-28 02:00", "start")]
    [InlineData("2027-03-28 01:30-02:30", "end")]
    [InlineData("2027-03-28 02:15-02:45", "start", "end")]
    public void A_time_the_zone_skips_is_refused_on_that_option(string line, params string[] fields)
    {
        var draft = Dates("Dinner", "2027-03-27 19:00", line).Zone(Zone);
        var errors = Check(draft).Errors;
        var index = draft.Questions[0].Options.FindIndex(o => o.Date == new DateOnly(2027, 3, 28));
        Assert.Equal(fields.Select(f => new DraftError($"questions[0].options[{index}].{f}", PollParsing.SkippedTime)), errors);
    }

    [Theory]
    [InlineData("2027-03-28 01:59")]
    [InlineData("2027-03-28 03:00")]
    [InlineData("2027-03-28")]           // a whole day has no time
    [InlineData("2027-10-31 02:30")]     // the autumn hour occurs twice: allowed, the first one counts
    [InlineData("2027-10-31 02:00-02:59")]
    public void Times_that_exist_pass(string line) =>
        Assert.True(Check(Dates("Dinner", line, "2027-12-01").Zone(Zone)).Success);

    [Fact]
    public void The_zone_decides()
    {
        Assert.True(Check(Dates("Dinner", "2027-03-28 02:30", "2027-12-01").Zone("UTC")).Success);
        Assert.False(Check(Dates("Dinner", "2027-03-14 02:30", "2027-12-01").Zone("America/New_York")).Success);
        // No zone in the draft: the owner's zone a new poll gets.
        Assert.False(Check(Dates("Dinner", "2027-03-28 02:30", "2027-12-01").Zone(null), defaultZone: Zone).Success);
        Assert.True(Check(Dates("Dinner", "2027-03-28 02:30", "2027-12-01").Zone(null), defaultZone: "UTC").Success);
    }

    [Fact]
    public async Task Create_refuses_it()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var result = await WithScope(factory, sp => sp.GetRequiredService<PollService>()
            .CreatePollAsync(owner, Dates("Dinner", "2027-03-28 02:30", "2027-03-29 19:00").Zone(Zone)));
        Assert.False(result.Succeeded);
        Assert.Equal([new DraftError("questions[0].options[0].start", PollParsing.SkippedTime)], result.Errors);
    }

    private static async Task<PollDefinition> StoredAsync(AppFactory factory, string id) =>
        await WithScope(factory, async sp =>
        {
            Assert.True(Telrang.Core.Ids.PollId.TryDecode(id, out var pollId));
            var json = await sp.GetRequiredService<ApplicationDbContext>().Polls.Where(p => p.Id == pollId).Select(p => p.DefinitionJson).SingleAsync();
            return PollJson.DeserializeDefinition(json);
        });

    [Fact]
    public async Task A_poll_stored_with_a_skipped_time_stays_viewable_votable_and_editable()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var id = await CreatePollAsync(factory, owner, Dates("Dinner", "2027-03-28 03:30", "2027-03-29 19:00").Zone(Zone));

        // As a poll stored before the check: the 03:30 option becomes 02:30, written to the database directly.
        var def = await StoredAsync(factory, id);
        var skipped = def.Questions[0].Options.Single(o => o.Date == new DateOnly(2027, 3, 28));
        var at = new TimeOnly(2, 30);
        var moved = skipped with { Start = at, Label = Telrang.Core.Polls.PollRules.DateLabel(skipped.Date!.Value, at, null) };
        def = def with { Questions = [def.Questions[0] with { Options = [.. def.Questions[0].Options.Select(o => o == skipped ? moved : o)] }] };
        await WithScope(factory, async sp =>
        {
            Assert.True(Telrang.Core.Ids.PollId.TryDecode(id, out var pollId));
            var json = PollJson.Serialize(def);
            return await sp.GetRequiredService<ApplicationDbContext>().Polls.Where(p => p.Id == pollId)
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.DefinitionJson, json));
        });

        var page = await GetPageAsync(factory.CreateBrowser(), $"/p/{id}");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("02:30", await page.Content.ReadAsStringAsync());
        var voter = await CreateUserAsync(factory, "voter@example.com");
        var vote = await WithScope(factory, sp => sp.GetRequiredService<BallotService>().SubmitDatesAsync(id, VisitorContext.ForUser(voter),
            new DatesBallot(new Dictionary<string, Availability> { [moved.Key] = Availability.Yes }), null, notifyOnClose: false));
        Assert.True(vote.Succeeded);

        // An edit that leaves the option as it is goes through; changing it to another skipped time, or adding one, does not.
        var edit = PollDraft.FromDefinition(def);
        edit.Title = "Team dinner";
        edit.Questions[0].Options.Add(new OptionDraft { Date = new DateOnly(2027, 3, 30), Start = new TimeOnly(19, 0) });
        var saved = await UpdatePollAsync(factory, owner, id, edit);
        Assert.True(saved.Succeeded, string.Join(", ", saved.Errors));
        def = await StoredAsync(factory, id);
        Assert.Equal("Team dinner", def.Title);
        Assert.Contains(def.Questions[0].Options, o => o.Key == moved.Key && o.Start == at);

        var changed = PollDraft.FromDefinition(def);
        var i = changed.Questions[0].Options.FindIndex(o => o.Key == moved.Key);
        changed.Questions[0].Options[i].Start = new TimeOnly(2, 15);
        var refused = await UpdatePollAsync(factory, owner, id, changed);
        Assert.Equal([new DraftError($"questions[0].options[{i}].start", PollParsing.SkippedTime)], refused.Errors);

        var added = PollDraft.FromDefinition(def);
        added.Questions[0].Options.Add(new OptionDraft { Date = new DateOnly(2028, 3, 26), Start = new TimeOnly(2, 30) });
        refused = await UpdatePollAsync(factory, owner, id, added);
        Assert.Equal([new DraftError($"questions[0].options[{added.Questions[0].Options.Count - 1}].start", PollParsing.SkippedTime)], refused.Errors);
    }
}
