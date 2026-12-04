using System.Text.Json;
using System.Text.Json.Nodes;
using Telrang.Core.Ballots;
using Telrang.Core.Polls;

namespace Telrang.Web.Features.Voting;

/// <summary>
/// A rule as one page shows it (DESIGN.md §35.3): its line ("Only if …", plain text, encoded by the page like any text) and,
/// when the browser judges it live, the rule as JSON for <c>js/show-if.js</c> (<see cref="Json"/>; null = the line only).
/// </summary>
public sealed record RuleView(string Line, string? Json);

/// <summary>
/// What one page of a form shows of its "Only if" rules (DESIGN.md §35.3). The server decides with Core's one evaluator
/// (<see cref="Conditions"/>): an item whose rule looks only at earlier pages is shown or left out. An item whose rule looks
/// at a question on its own page is always rendered with its rule: as <c>data-show-if</c> for the browser, which shows and
/// hides it as the voter answers, and as a line for a browser without JS. The questions such a rule looks at that are not
/// fields on the page (earlier pages, or left out) go to the browser as facts (<see cref="FactsJson"/>): shown or not, and
/// the scored parts of the answer (never free text). Whatever the browser shows, the server judges the posted answers again.
/// </summary>
public sealed class PageRules
{
    private readonly HashSet<string> hidden;
    private readonly Dictionary<string, RuleView> views;

    private PageRules(HashSet<string> hidden, Dictionary<string, RuleView> views, string? facts)
    {
        this.hidden = hidden;
        this.views = views;
        FactsJson = facts;
    }

    /// <summary>No rules: everything shows, nothing is live.</summary>
    public static readonly PageRules None = new([], [], null);

    /// <summary>The facts the browser judges live rules with (<c>data-show-facts</c>); null when nothing on the page is live.</summary>
    public string? FactsJson { get; }

    /// <summary>A rule on the page is judged in the browser (<c>data-show-root</c>: js/show-if.js runs).</summary>
    public bool Live => FactsJson is not null;

    public bool Shows(PollGroup g) => !hidden.Contains("g:" + g.Key);

    public bool Shows(PollQuestion q) => !hidden.Contains("q:" + q.Key);

    public RuleView? For(PollGroup g) => views.GetValueOrDefault("g:" + g.Key);

    public RuleView? For(PollQuestion q) => views.GetValueOrDefault("q:" + q.Key);

    /// <summary>
    /// The vote page (<paramref name="preview"/> false): items whose rule looks only at earlier pages are decided here from
    /// <paramref name="answers"/> (the carry field's; the page's own answers do not matter to them), the rest are live.
    /// The editor's preview (<paramref name="preview"/> true) has no earlier answers: a rule that looks only at questions on
    /// the page is live, every other rule shows as its line.
    /// </summary>
    public static PageRules For(PollDefinition def, VotePageLayout page, IReadOnlyDictionary<string, QuestionAnswer> answers, bool preview = false)
    {
        ArgumentNullException.ThrowIfNull(def);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(answers);
        var onPage = page.Questions.Select(q => q.Key).ToHashSet(StringComparer.Ordinal);
        var groups = page.Blocks.Where(b => b.Group is not null).Select(b => b.Group!).DistinctBy(g => g.Key).ToList();
        if (groups.All(g => g.ShowIf is not { Cases.Count: > 0 }) && page.Questions.All(q => q.ShowIf is not { Cases.Count: > 0 })) return None;

        var rules = ResponseAnswers.ForRules(def, answers);
        var visible = Conditions.Visible(def, rules);
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var views = new Dictionary<string, RuleView>(StringComparer.Ordinal);
        var live = new List<ShowIf>();

        bool Looks(ShowIf rule, Func<string, bool> at) => rule.Cases.SelectMany(c => c.Tests).Any(t => at(t.Question));
        // Decides one item: true when it is rendered.
        bool Decide(string id, ShowIf? rule)
        {
            if (rule is not { Cases.Count: > 0 }) return true;
            if (preview)
            {
                var all = !Looks(rule, k => !onPage.Contains(k));
                views[id] = new RuleView(Conditions.Describe(rule, def), all ? Json(rule) : null);
                if (all) live.Add(rule);
                return true;
            }
            if (Looks(rule, onPage.Contains))
            {
                views[id] = new RuleView(Conditions.Describe(rule, def), Json(rule));
                live.Add(rule);
                return true;
            }
            if (Conditions.Holds(rule, def, rules, visible)) return true;
            hidden.Add(id);
            return false;
        }

        foreach (var g in groups) Decide("g:" + g.Key, g.ShowIf);
        foreach (var q in page.Questions)
        {
            if (q.Group is { } gk && hidden.Contains("g:" + gk)) { hidden.Add("q:" + q.Key); continue; }
            Decide("q:" + q.Key, q.ShowIf);
        }
        if (live.Count == 0) return new PageRules(hidden, views, null);

        // Facts: every question a live rule looks at that is no field on this page.
        var byKey = def.Questions.ToDictionary(q => q.Key, StringComparer.Ordinal);
        var facts = new JsonObject();
        foreach (var key in live.SelectMany(r => r.Cases).SelectMany(c => c.Tests).Select(t => t.Question).Distinct(StringComparer.Ordinal))
        {
            if (onPage.Contains(key) && !hidden.Contains("q:" + key)) continue;
            var fact = new JsonObject();
            if (!onPage.Contains(key) && !preview && visible.Questions.Contains(key) && byKey.TryGetValue(key, out var source))
            {
                fact["s"] = true;
                fact["t"] = TypeName(source.Type);
                if (rules.GetValueOrDefault(key) is { } a)
                {
                    fact["a"] = a.Answered;
                    if (a.Picked.Count > 0) fact["p"] = new JsonArray([.. a.Picked.Select(p => (JsonNode?)JsonValue.Create(p))]);
                    if (a.Other) fact["o"] = true;
                    if (a.Number is { } n) fact["n"] = new NumberBallot(n).ToInvariantString();
                }
            }
            facts[key] = fact;
        }
        return new PageRules(hidden, views, facts.ToJsonString());
    }

    /// <summary>The question type as js/show-if.js names it (<c>data-q-type</c>).</summary>
    public static string TypeName(PollType type) => type switch
    {
        PollType.Ranked => "ranked",
        PollType.Points => "points",
        PollType.Dates => "dates",
        PollType.Choice => "choice",
        PollType.Text => "text",
        PollType.Number => "number",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>
    /// The rule for js/show-if.js: <c>[[{"q": key, "o": [option keys], "not": true, "lo": "2", "hi": "5"}, …], …]</c>, the cases
    /// in order, each the list of its tests; bounds as invariant decimal strings (compared exactly in the browser).
    /// </summary>
    public static string Json(ShowIf rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var cases = new JsonArray();
        foreach (var c in rule.Cases)
        {
            var tests = new JsonArray();
            foreach (var t in c.Tests)
            {
                var o = new JsonObject { ["q"] = t.Question };
                if (t.Options.Count > 0) o["o"] = new JsonArray([.. t.Options.Select(x => (JsonNode?)JsonValue.Create(x))]);
                if (t.Not) o["not"] = true;
                if (t.Min is { } lo) o["lo"] = new NumberBallot(lo).ToInvariantString();
                if (t.Max is { } hi) o["hi"] = new NumberBallot(hi).ToInvariantString();
                tests.Add(o);
            }
            cases.Add(tests);
        }
        return cases.ToJsonString(Compact);
    }

    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false };
}
