using System.Net;
using System.Text.RegularExpressions;
using Telrang.Core.Polls;
using Telrang.Web.Data;
using Telrang.Web.Features.Voting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using static Telrang.Web.Tests.TestUtil;

namespace Telrang.Web.Tests;

/// <summary>Dates slots in the viewer's zone (DESIGN.md §35.2): a second line, by the server for an account zone, else by js/dates.js.</summary>
public class ViewerZoneTests
{
    private static PollDraft Draft() =>
        Dates("Team dinner", "2027-03-06 19:00-21:00", "2027-03-05", "2027-03-07 18:00").Zone("Europe/Amsterdam").Results(ResultsVisibility.Open);

    private static string Enc(string text) => System.Text.Encodings.Web.HtmlEncoder.Default.Encode(text);

    private static PollOption Slot(int day, TimeOnly? start, TimeOnly? end = null) =>
        new("k", "k", "") { Date = new DateOnly(2027, 3, day), Start = start, End = end };

    [Fact]
    public void Local_text_names_the_time_and_the_weekday_when_the_day_differs()
    {
        var evening = Slot(6, new TimeOnly(19, 0), new TimeOnly(21, 0));
        Assert.Equal("13:00–15:00 your time", DatesFormat.LocalText(evening, "Europe/Amsterdam", "America/New_York"));
        Assert.Equal("Sun 03:00–05:00 your time", DatesFormat.LocalText(evening, "Europe/Amsterdam", "Asia/Tokyo"));
        Assert.Equal("12:00 your time", DatesFormat.LocalText(Slot(7, new TimeOnly(18, 0)), "Europe/Amsterdam", "America/New_York"));
        // The same wall time in another zone id: no line. A whole day is never converted.
        Assert.Null(DatesFormat.LocalText(evening, "Europe/Amsterdam", "Europe/Berlin"));
        Assert.Null(DatesFormat.LocalText(Slot(5, null), "Europe/Amsterdam", "Asia/Tokyo"));
        Assert.Equal(("2027-03-06T18:00:00Z", "2027-03-06T20:00:00Z"), DatesFormat.UtcAttributes(evening, "Europe/Amsterdam"));
        Assert.Equal(("2027-03-07T17:00:00Z", (string?)null), DatesFormat.UtcAttributes(Slot(7, new TimeOnly(18, 0)), "Europe/Amsterdam"));
        Assert.Null(DatesFormat.UtcAttributes(Slot(5, null), "Europe/Amsterdam"));
    }

    private static Task SetZoneAsync(AppFactory factory, string userId, string? zone) =>
        WithScope(factory, async sp =>
        {
            var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByIdAsync(userId))!;
            user.TimeZone = zone;
            Assert.True((await users.UpdateAsync(user)).Succeeded);
            return 0;
        });

    private static async Task<string> Html(HttpClient client, string path)
    {
        var response = await GetPageAsync(client, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task An_account_zone_gets_the_second_line_from_the_server()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var voter = await CreateUserAsync(factory, "voter@example.com");
        var id = await CreatePollAsync(factory, owner, Draft());
        await SetZoneAsync(factory, voter, "America/New_York");
        var browser = await LoggedInBrowserAsync(factory, "voter@example.com");

        foreach (var path in new[] { $"/p/{id}", $"/p/{id}/results" })
        {
            var html = await Html(browser, path);
            Assert.Contains("Poll time: Europe/Amsterdam · your time: America/New_York", html); // static markup, not encoded
            // Three layouts, two timed slots each; the whole day has none. The layouts stay in the poll's zone.
            Assert.Equal(3, Regex.Matches(html, Regex.Escape(Enc("13:00–15:00 your time"))).Count);
            Assert.Equal(3, Regex.Matches(html, "12:00 your time").Count);
            Assert.Contains(Enc("Sat 2027-03-06 19:00–21:00"), html);
            Assert.DoesNotContain("data-utc", html);
            Assert.DoesNotContain("data-dates-zones", html);
        }
        Assert.DoesNotMatch("<script type=\"module\" src=\"[^\"]*js/dates", await Html(browser, $"/p/{id}/results"));

        // The poll's own zone as account zone: nothing more.
        await SetZoneAsync(factory, voter, "Europe/Amsterdam");
        var same = await Html(browser, $"/p/{id}");
        Assert.DoesNotContain("your time", same);
        Assert.DoesNotContain("data-utc", same);
    }

    [Fact]
    public async Task Without_an_account_zone_the_slots_carry_utc_for_the_browser()
    {
        await using var factory = new AppFactory();
        var owner = await CreateUserAsync(factory, "owner@example.com");
        var id = await CreatePollAsync(factory, owner, Draft());
        var anonymous = factory.CreateBrowser();

        foreach (var path in new[] { $"/p/{id}", $"/p/{id}/results" })
        {
            var html = await Html(anonymous, path);
            Assert.DoesNotContain("your time", html); // without JS only the poll's zone shows
            Assert.Contains("data-dates-zones data-poll-zone=\"Europe/Amsterdam\" hidden", html);
            Assert.Equal(3, Regex.Matches(html, "data-utc=\"2027-03-06T18:00:00Z\" data-utc-end=\"2027-03-06T20:00:00Z\" data-day=\"2027-03-06\" data-wall=\"19:00\" hidden").Count);
            Assert.Equal(3, Regex.Matches(html, "data-utc=\"2027-03-07T17:00:00Z\" data-day=\"2027-03-07\" data-wall=\"18:00\" hidden").Count);
            Assert.Equal(6, Regex.Matches(html, "data-utc=").Count);
        }
        // The results page loads js/dates.js for it; the vote page has it through js/vote.js.
        Assert.Matches("<script type=\"module\" src=\"[^\"]*js/dates[^\"]*\\.js\"", await Html(anonymous, $"/p/{id}/results"));
    }
}
