using System.Text;
using Microsoft.AspNetCore.Identity;
using Telrang.Core.Calendar;
using Telrang.Core.Polls;
using Telrang.Web.Data;
using Telrang.Web.Features.Polls;
using Telrang.Web.Features.Settings;
using Telrang.Web.Features.Voting;
using Telrang.Web.Security;

namespace Telrang.Web.Features.Results;

/// <summary>
/// <c>GET /p/{id}/final.ics?q=q3</c> (DESIGN.md §35.1): the final date of a dates question as a calendar file, for whoever may
/// view the poll (<see cref="PollAccessService"/>; unknown = 404, disabled = 410 for everyone but the owner and admins, as the
/// page). 404 for a question without a pick. Without <c>q</c> the poll's first pick. One <c>VEVENT</c>, written by
/// <see cref="CalendarFile"/>: summary the poll title (a structured poll: the question), description and URL the poll link,
/// a UID per poll and question so a changed pick replaces the entry, <c>SEQUENCE</c> = <see cref="Poll.FinalSeq"/>.
/// Counted as a page GET (not a heavy one); <c>/p/*</c> answers are <c>no-store</c>.
/// </summary>
public static class FinalCalendarEndpoint
{
    public static IEndpointRouteBuilder MapFinalCalendar(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/p/{id}/final.ics", async (string id, string? q, HttpContext http, PollAccessService access, SettingsService settings,
                UserManager<ApplicationUser> users, TimeProvider time) =>
            {
                var a = await access.GetAsync(id, VisitorContext.ForUser(users.GetUserId(http.User)), http.RequestAborted);
                if (a is { Unavailable: true }) return PollUnavailable.Result(); // DESIGN.md §34.8
                if (a is null || !a.CanView) return Microsoft.AspNetCore.Http.Results.NotFound();
                var picks = FinalDateView.Of(a.Definition, a.Poll.FinalJson);
                var pick = q is null ? picks.FirstOrDefault() : picks.FirstOrDefault(p => string.Equals(p.Question.Key, q, StringComparison.Ordinal));
                if (pick is null || EventTimes.For(pick.Option, PollTime.Zone(a.Definition.TimeZone)) is not { } times)
                    return Microsoft.AspNetCore.Http.Results.NotFound();

                var d = a.Definition;
                var summary = VoteLayout.IsSimple(d) || pick.Question.Prompt.Length == 0 ? d.Title : pick.Question.Prompt;
                // The public URL when set, as in every mail; else the address this request came in on (the file goes back to it).
                var root = settings.Current.PublicUrl is { Length: > 0 } publicUrl
                    ? publicUrl.TrimEnd('/')
                    : $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}";
                var link = root + "/p/" + a.EncodedId;
                var ics = CalendarFile.Write(new CalendarEvent($"{a.EncodedId}-{pick.Question.Key}@telrang", a.Poll.FinalSeq,
                    time.GetUtcNow().UtcDateTime, summary, link, link, times));
                http.Response.Headers.XContentTypeOptions = "nosniff";
                return Microsoft.AspNetCore.Http.Results.File(Encoding.UTF8.GetBytes(ics), CalendarFile.ContentType, FileName(d.Title));
            })
            .AllowAnonymous()
            .ExcludeFromDescription();
        return endpoints;
    }

    /// <summary>"Team-dinner-final.ics": the title's letters and digits, as the CSV files are named.</summary>
    public static string FileName(string title) => Path.ChangeExtension(Csv.SafeFileName(title, "final"), ".ics");
}
