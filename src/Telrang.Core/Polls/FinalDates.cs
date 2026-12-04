using System.Text.Json;

namespace Telrang.Core.Polls;

/// <summary>
/// The final dates of a poll (DESIGN.md §35.1): per dates question at most one picked option, stored on the poll (not in the
/// definition) as <c>{"q3": "2026-11-05-19-00"}</c>, question key → option key. An outcome like closing, not a setting.
/// </summary>
public static class FinalDates
{
    /// <summary>Most characters of a key read from the stored JSON (question keys are short, option keys are slugs of labels).</summary>
    private const int MaxKeyLength = 512;

    public static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The stored picks; null, empty or unreadable JSON is none, entries that are not two strings are skipped.</summary>
    public static IReadOnlyDictionary<string, string> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return None;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return None;
            var picks = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.String || p.Value.GetString() is not { Length: > 0 and <= MaxKeyLength } option) continue;
                if (p.Name.Length is 0 or > MaxKeyLength) continue;
                picks[p.Name] = option;
            }
            return picks;
        }
        catch (JsonException)
        {
            return None;
        }
    }

    /// <summary>The JSON to store, keys in ordinal order; null when there is no pick.</summary>
    public static string? Serialize(IReadOnlyDictionary<string, string> picks)
    {
        ArgumentNullException.ThrowIfNull(picks);
        if (picks.Count == 0) return null;
        var sorted = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in picks) sorted[k] = v;
        return JsonSerializer.Serialize(sorted);
    }

    /// <summary>
    /// The picks that still name an option of a dates question of <paramref name="definition"/>, in question order. A pick
    /// whose question or option an edit removed is gone (DESIGN.md §35.1: an option removed by an edit clears its pick).
    /// </summary>
    public static IReadOnlyDictionary<string, string> Valid(PollDefinition definition, IReadOnlyDictionary<string, string> picks)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(picks);
        if (picks.Count == 0) return None;
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var q in definition.Questions)
        {
            if (q.Type != PollType.Dates || !picks.TryGetValue(q.Key, out var key)) continue;
            if (q.Options.Any(o => string.Equals(o.Key, key, StringComparison.Ordinal))) kept[q.Key] = key;
        }
        return kept;
    }

    /// <summary>The picked option of <paramref name="question"/>, or null.</summary>
    public static PollOption? Option(PollQuestion question, IReadOnlyDictionary<string, string> picks)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(picks);
        if (question.Type != PollType.Dates || !picks.TryGetValue(question.Key, out var key)) return null;
        return question.Options.FirstOrDefault(o => string.Equals(o.Key, key, StringComparison.Ordinal));
    }
}
