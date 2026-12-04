using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Telrang.Core.Ballots;
using Telrang.Core.Polls;
using Telrang.Web.Features.Voting;

namespace Telrang.Web.Tests;

/// <summary>
/// DESIGN.md §35.3: the server's side of the shared table <c>tests/show-if-cases.json</c>. Each case's posted fields are read as
/// the vote page reads them (<see cref="BallotForm"/>), turned into rule answers and judged by Core's one evaluator; the
/// result must be the table's visible set. The e2e flow <c>only-if</c> runs the same table through js/show-if.js in the
/// browser, so the two evaluators are pinned to one table.
/// </summary>
public class ShowIfParityTests
{
    private static readonly Lazy<JsonArray> Cases = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Telrang.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var doc = JsonNode.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "tests", "show-if-cases.json")))!;
        return doc["cases"]!.AsArray();
    });

    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var c in Cases.Value) data.Add((string)c!["name"]!);
        return data;
    }

    [Fact]
    public void The_table_covers_every_kind_of_test()
    {
        Assert.True(Cases.Value.Count >= 40);
        Assert.Equal(Cases.Value.Count, Cases.Value.Select(c => (string)c!["name"]!).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void The_server_judges_each_case_as_the_table_says(string name)
    {
        var c = Cases.Value.Single(x => (string)x!["name"]! == name)!;
        var groups = (c["groups"]?.AsArray() ?? []).Select(g => new PollGroup((string)g!["key"]!, "G", "") { ShowIf = Rule(g["showIf"]) }).ToList();
        var questions = c["questions"]!.AsArray().Select(Question).ToList();
        var def = new PollDefinition("Parity", "", questions) { Groups = groups };

        // The rule as the page sends it to the browser is the table's (PageRules.Json round trip).
        foreach (var (q, node) in questions.Zip(c["questions"]!.AsArray()))
        {
            if (q.ShowIf is not null) Assert.True(JsonNode.DeepEquals(node!["showIf"], JsonNode.Parse(PageRules.Json(q.ShowIf))), q.Key);
        }

        var form = new FormCollection(c["fields"]!.AsArray()
            .Select(f => ((string)f![0]!, (string)f[1]!))
            .GroupBy(f => f.Item1)
            .ToDictionary(g => g.Key, g => new StringValues(g.Select(x => x.Item2).ToArray())));
        var answers = new Dictionary<string, QuestionAnswer>(StringComparer.Ordinal);
        foreach (var q in questions)
        {
            if (BallotForm.FromForm(q, form, q.Key + ".").ToAnswer(q, []) is { } a) answers[q.Key] = a;
        }
        var visible = Conditions.Visible(def, ResponseAnswers.ForRules(def, answers)).Questions;
        var expected = c["visible"]!.AsArray().Select(v => (string)v!).ToList();
        Assert.Equal(expected, questions.Select(q => q.Key).Where(visible.Contains));
    }

    private static PollQuestion Question(JsonNode? n)
    {
        var type = (string)n!["type"]! switch
        {
            "choice" => PollType.Choice,
            "ranked" => PollType.Ranked,
            "points" => PollType.Points,
            "number" => PollType.Number,
            "text" => PollType.Text,
            var t => throw new InvalidOperationException($"No type {t} in the table."),
        };
        var options = (n["options"]?.AsArray() ?? []).Select(o => new PollOption((string)o!, ((string)o!).ToUpperInvariant(), "")).ToList();
        return new PollQuestion((string)n["key"]!, type, options)
        {
            Prompt = (string)n["key"]!,
            AllowOther = (bool?)n["other"] ?? false,
            Group = (string?)n["group"],
            ShowIf = Rule(n["showIf"]),
            MaxBans = type == PollType.Ranked ? 1 : 0,
            Decimals = type == PollType.Number ? 4 : 0,
        };
    }

    /// <summary>A rule in the data-show-if format: cases of tests <c>{q, o, not, lo, hi}</c>.</summary>
    private static ShowIf? Rule(JsonNode? n) => n is null ? null : new ShowIf(n.AsArray().Select(c => new ShowCase(c!.AsArray().Select(t => new ShowTest((string)t!["q"]!)
    {
        Options = (t["o"]?.AsArray() ?? []).Select(o => (string)o!).ToList(),
        Not = (bool?)t["not"] ?? false,
        Min = t["lo"] is { } lo ? decimal.Parse((string)lo!, CultureInfo.InvariantCulture) : null,
        Max = t["hi"] is { } hi ? decimal.Parse((string)hi!, CultureInfo.InvariantCulture) : null,
    }).ToList())).ToList());
}
