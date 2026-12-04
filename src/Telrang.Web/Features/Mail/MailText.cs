using System.Globalization;
using System.Text;

namespace Telrang.Web.Features.Mail;

/// <summary>
/// Text written by people (a poll title, a question, the instance's name) as it goes into a mail subject or body: one
/// line. Line breaks, other controls and Unicode line/paragraph separators become a space, format characters (bidi
/// overrides and isolates, zero-width characters), private-use characters and lone surrogates are dropped, and runs of
/// white space collapse to one space. The validator refuses all of these in new titles and prompts; this keeps a value
/// stored before that (or written past it) from adding lines that read as the mail's own (DESIGN.md §14.5).
/// </summary>
public static class MailText
{
    public static string Line(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        var space = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsSurrogatePair(text, i))
            {
                var pair = CharUnicodeInfo.GetUnicodeCategory(text, i);
                if (pair is not (UnicodeCategory.Format or UnicodeCategory.PrivateUse)) Append(text.AsSpan(i, 2));
                i++;
                continue;
            }
            var c = text[i];
            switch (CharUnicodeInfo.GetUnicodeCategory(c))
            {
                case UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                    or UnicodeCategory.SpaceSeparator:
                    space = true;
                    break;
                case UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate:
                    break;
                default:
                    Append([c]);
                    break;
            }
        }
        return sb.ToString();

        void Append(ReadOnlySpan<char> s)
        {
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(s);
        }
    }
}
