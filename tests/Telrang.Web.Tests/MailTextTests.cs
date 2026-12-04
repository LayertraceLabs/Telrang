using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Telrang.Web.Data;
using Telrang.Web.Features.Mail;
using Telrang.Web.Features.Settings;
using static Telrang.Web.Tests.TestUtil;

namespace Telrang.Web.Tests;

/// <summary>Text written by people goes into mail as one line; a subject can never add a header (DESIGN.md §14.5).</summary>
public class MailTextTests
{
    [Theory]
    [InlineData("Lunch", "Lunch")]
    [InlineData("Lunch\r\n\r\nResults: https://evil.example/r", "Lunch Results: https://evil.example/r")]
    [InlineData("  a\tb\u2028c\u2029d\u0085e  ", "a b c d e")]
    [InlineData("Pay \u202E51\u202C now", "Pay 51 now")]
    [InlineData("Zero\u200Bwidth\uFEFF", "Zerowidth")]
    [InlineData("Private\uE000use", "Privateuse")]
    [InlineData("Pizza 🍕 Café שלום", "Pizza 🍕 Café שלום")]
    [InlineData("\r\n", "")]
    public void A_line_keeps_the_text_and_drops_breaks_and_hidden_characters(string text, string expected) =>
        Assert.Equal(expected, MailText.Line(text));

    [Fact]
    public void A_lone_surrogate_is_dropped() => // not as InlineData: the test runner replaces it on the way
        Assert.Equal("ab", MailText.Line("a" + (char)0xD800 + "b"));

    [Fact]
    public void A_long_subject_is_cut_without_splitting_a_character()
    {
        Assert.Equal(200, MailQueue.Subject(new string('a', 300)).Length);
        var cut = MailQueue.Subject(new string('a', 199) + "🍕🍕");
        Assert.Equal(new string('a', 199), cut);
    }

    private static readonly MailSettings Settings = new("smtp.example.com", 587, MailSecurity.StartTls, null, false,
        "vote@example.com", "Telrang", 100, 15, 3, true);

    private static (string Headers, string Body) Written(MimeMessage message)
    {
        using var stream = new MemoryStream();
        message.WriteTo(stream);
        var text = System.Text.Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal);
        var end = text.IndexOf("\n\n", StringComparison.Ordinal);
        return (text[..end], text[(end + 2)..]);
    }

    private static IEnumerable<string> HeaderNames(string headers) =>
        headers.Split('\n').Where(l => l.Length > 0 && l[0] is not (' ' or '\t')).Select(l => l[..l.IndexOf(':')]);

    [Fact]
    public void A_subject_with_line_breaks_adds_no_header_or_body_line()
    {
        const string subject = "Poll closed: Lunch\r\nBcc: victim@example.com\r\n\r\nResults: https://evil.example/r";
        // MimeKit alone already folds the value into the one Subject header (it drops CR and LF) ...
        var raw = new MimeMessage();
        raw.From.Add(MailboxAddress.Parse("vote@example.com"));
        raw.To.Add(MailboxAddress.Parse("alice@example.com"));
        raw.Subject = subject;
        raw.Body = new TextPart("plain") { Text = "Body" };
        var (rawHeaders, rawBody) = Written(raw);
        Assert.DoesNotContain("Bcc", HeaderNames(rawHeaders));
        Assert.Equal("Body", rawBody.TrimEnd());

        // ... and the transport sends the flattened line in any case.
        var message = SmtpMailTransport.Build(new OutgoingMail("alice@example.com", subject, "Body", null), Settings);
        Assert.Equal("Poll closed: Lunch Bcc: victim@example.com Results: https://evil.example/r", message.Subject);
        var (headers, _) = Written(message);
        Assert.Single(HeaderNames(headers), n => n.Equals("Subject", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Bcc", HeaderNames(headers));
        Assert.Equal(["alice@example.com"], message.To.Mailboxes.Select(m => m.Address));
        Assert.Empty(message.Bcc);
    }

    [Fact]
    public async Task The_queue_stores_every_subject_as_one_line()
    {
        await using var factory = new AppFactory();
        await ConfigureMailAsync(factory);
        Assert.True(await WithScope(factory, sp => sp.GetRequiredService<IMailQueue>()
            .EnqueueAsync("alice@example.com", "Hello\r\nBcc: victim@example.com", "Body", MailType.Test)));
        var stored = await WithScope(factory, sp => sp.GetRequiredService<ApplicationDbContext>().OutboxMessages.AsNoTracking().SingleAsync());
        Assert.Equal("Hello Bcc: victim@example.com", stored.Subject);
    }
}
