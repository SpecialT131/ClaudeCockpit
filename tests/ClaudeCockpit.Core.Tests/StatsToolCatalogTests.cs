// StatsToolCatalogTests.cs – Werkzeugkatalog des MCP-Servers „cockpit-statistik“
// Zweck: genau sechs Werkzeuge mit festen Namen, alle lesend (ReadOnly), Schemas nur mit den Schlüsselwörtern, die McpInput
//        deutet (kein enum, kein items; Muster McpToolCatalogTests), jedes Objekt ohne zusätzliche Felder, kein Feld für Rechte
//        oder Ordner, Beschreibungen höchstens 200 Zeichen in einer Zeile; Zeitraum und Filter an summary, ranking, series und
//        compare, status ohne Felder, hints nur mit level, rule und include_seen; McpInput liest jedes Schema.
// Stand: 2026-12-02
using System.Text.Json;
using ClaudeCockpit.Core.Mcp;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsToolCatalogTests
{
    private static readonly string[] Names =
        ["stats_status", "stats_summary", "stats_ranking", "stats_series", "stats_compare", "stats_hints"];
    private static readonly string[] Types = ["string", "integer", "number", "boolean", "object", "array", "null"];
    private static readonly string[] RangeAndFilter =
        ["period", "month", "from", "to", "project", "session", "model", "effort", "agent_type", "who"];

    private static JsonElement Schema(string tool)
    {
        using var doc = JsonDocument.Parse(StatsToolCatalog.All.Single(t => t.Name == tool).InputSchema);
        return doc.RootElement.Clone();
    }

    private static IEnumerable<(string Path, JsonElement Node)> Nodes(JsonElement schema, string path)
    {
        yield return (path, schema);
        if (!schema.TryGetProperty("properties", out var properties)) yield break;
        foreach (var property in properties.EnumerateObject())
            foreach (var node in Nodes(property.Value, path + "." + property.Name))
                yield return node;
    }

    private static string[] TypeNames(JsonElement type) => type.ValueKind == JsonValueKind.Array
        ? type.EnumerateArray().Select(t => t.GetString()!).ToArray()
        : [type.GetString()!];

    private static string[] Fields(string tool) =>
        Schema(tool).GetProperty("properties").EnumerateObject().Select(p => p.Name).ToArray();

    [Fact]
    public void Sechs_Werkzeuge_mit_Namen_alle_lesend()
    {
        Assert.Equal(Names, StatsToolCatalog.All.Select(t => t.Name));
        Assert.Equal(
            [StatsToolCatalog.Status, StatsToolCatalog.Summary, StatsToolCatalog.Ranking, StatsToolCatalog.Series,
             StatsToolCatalog.Compare, StatsToolCatalog.Hints],
            StatsToolCatalog.All.Select(t => t.Name));
        Assert.All(StatsToolCatalog.All, t => Assert.True(t.ReadOnly, t.Name));
        Assert.Equal(6, StatsToolCatalog.All.Select(t => t.Title).Distinct().Count());
        Assert.Same(StatsToolCatalog.All[2], StatsToolCatalog.Find("stats_ranking"));
        Assert.Null(StatsToolCatalog.Find("STATS_RANKING"));   // ordinal
        Assert.Null(StatsToolCatalog.Find("list_tasks"));      // die Aufgaben-Werkzeuge gehören nicht dazu
    }

    [Fact]
    public void Schemas_nur_mit_Schluesselwoertern_von_McpInput()
    {
        foreach (var tool in StatsToolCatalog.All)
        {
            var schema = Schema(tool.Name);
            Assert.Equal("object", schema.GetProperty("type").GetString());
            Assert.Equal(JsonValueKind.False, schema.GetProperty("additionalProperties").ValueKind);
            foreach (var (path, node) in Nodes(schema, tool.Name))
            {
                Assert.Equal(JsonValueKind.Object, node.ValueKind);
                foreach (var keyword in node.EnumerateObject())
                {
                    Assert.True(McpInput.Keywords.Contains(keyword.Name), $"{path}: {keyword.Name}");
                    if (keyword.Name == "type") Assert.All(TypeNames(keyword.Value), t => Assert.Contains(t, Types));
                    if (keyword.Name == "description") Assert.False(string.IsNullOrWhiteSpace(keyword.Value.GetString()), path);
                }
                Assert.True(node.TryGetProperty("type", out var type), path);
                if (TypeNames(type).Contains("object"))
                    Assert.True(node.TryGetProperty("additionalProperties", out var additional)
                                && additional.ValueKind == JsonValueKind.False, path);
            }
        }
    }

    [Fact]
    public void Keine_Rechte_Felder()
    {
        string[] parts = ["approval", "permission", "allow", "budget", "usd", "folder", "cwd", "dir", "path", "bypass"];
        foreach (var tool in StatsToolCatalog.All)
            foreach (var field in Fields(tool.Name))
            {
                Assert.DoesNotContain(parts, p => field.Contains(p, StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(field, McpInput.RightsFields);
            }
    }

    [Fact]
    public void Beschreibungen_hoechstens_200_Zeichen_in_einer_Zeile()
    {
        Assert.All(StatsToolCatalog.All, t =>
        {
            Assert.InRange(t.Description.Length, 1, 200);
            Assert.DoesNotContain('\n', t.Description);
            Assert.InRange(t.Title.Length, 1, 60);
        });
    }

    [Fact]
    public void Felder_je_Werkzeug()
    {
        Assert.Empty(Fields("stats_status"));
        Assert.Equal(RangeAndFilter, Fields("stats_summary"));
        Assert.Equal([.. RangeAndFilter, "area", "sort", "limit"], Fields("stats_ranking"));
        Assert.Equal([.. RangeAndFilter, "step", "split"], Fields("stats_series"));
        Assert.Equal([.. RangeAndFilter, "against", "from_b", "to_b", "area", "sort", "limit"], Fields("stats_compare"));
        Assert.Equal(["level", "rule", "include_seen"], Fields("stats_hints"));
        Assert.Equal(["area"], Schema("stats_ranking").GetProperty("required").EnumerateArray().Select(r => r.GetString()));
        var limit = Schema("stats_ranking").GetProperty("properties").GetProperty("limit");
        Assert.Equal(1, limit.GetProperty("minimum").GetInt32());
        Assert.Equal(100, limit.GetProperty("maximum").GetInt32());
        // erlaubte Werte stehen in der Beschreibung (kein enum)
        var area = Schema("stats_ranking").GetProperty("properties").GetProperty("area").GetProperty("description").GetString()!;
        foreach (var value in new[] { "projects", "sessions", "models", "efforts", "model_effort", "agents", "tools", "mcp", "skills", "files" })
            Assert.Contains(value, area);
    }

    [Fact]
    public void McpInput_liest_jedes_Schema()
    {
        using var empty = JsonDocument.Parse("{}");
        foreach (var tool in StatsToolCatalog.All)
        {
            var args = McpInput.Read(tool, empty.RootElement, [], out var error, out _);
            if (tool.Name == StatsToolCatalog.Ranking)
            {
                Assert.Null(args);
                Assert.Equal(McpTexts.MissingField("area"), error);
            }
            else
            {
                Assert.NotNull(args);
                Assert.Null(error);
            }
        }
    }
}
