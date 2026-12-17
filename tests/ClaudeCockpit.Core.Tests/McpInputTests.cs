// McpInputTests.cs – Prüfung der Eingaben der Werkzeuge von „cockpit-aufgaben“ aus dem Schema des Katalogs
// Zweck: McpInput deutet nur die
//        Schlüsselwörter des Katalogs (eine Quelle für Schema und Prüfung) – unbekannte Felder (auch im Takt, mit Pfad),
//        Felder für Rechte oder Ordner, fehlende Pflichtfelder, falsche Typen, Grenzen aus minimum,
//        maximum und maxLength (in string.Length), null für Modell und Effort. Fehler sind Sätze für Claude, keine
//        Ausnahmen; das Protokoll nennt nur bekannte Feldnamen.
// Stand: 2026-12-16
using System.Text.Json;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Mcp;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpInputTests
{
    private const string Daily = """{"kind":"daily","times":["15:00"]}""";

    private static McpToolDefinition Tool(string name) => McpToolCatalog.All.Single(t => t.Name == name);

    private static McpArgs? Read(string tool, string json, out string? error)
    {
        using var doc = JsonDocument.Parse(json);
        return McpInput.Read(Tool(tool), doc.RootElement, out error);
    }

    private static McpArgs? Read(string tool, JsonObject json, out string? error) => Read(tool, json.ToJsonString(), out error);

    private static void Accepted(string tool, string json)
    {
        Assert.NotNull(Read(tool, json, out var error));
        Assert.Null(error);
    }

    private static string Rejected(string tool, string json)
    {
        Assert.Null(Read(tool, json, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
        return error;
    }

    private static JsonObject Create(string name = "Nachrichten", string prompt = "Fasse die Nachrichten zusammen.") =>
        new() { ["name"] = name, ["prompt"] = prompt, ["schedule"] = JsonNode.Parse(Daily) };

    [Fact]
    public void Gueltige_Eingabe_liefert_die_Werte()
    {
        McpArgs args;
        using (var doc = JsonDocument.Parse(
            """{"name":"Nachrichten ä😀","prompt":"Fasse zusammen.","schedule":{"kind":"daily","times":["15:00"]},"model":"sonnet","effort":null,"max_minutes":30,"toast_on_done":true}"""))
        {
            args = McpInput.Read(Tool("create_task"), doc.RootElement, out var error)!;
            Assert.Null(error);
        }
        // Die Werte gelten auch nach dem Ende des Dokuments (der Dispatcher gibt es nach dem Aufruf frei).
        Assert.Equal("Nachrichten ä😀", args.Text("name"));
        Assert.Equal("sonnet", args.Text("model"));
        Assert.True(args.Has("effort"));
        Assert.Null(args.Text("effort"));
        Assert.Equal(30, args.Int("max_minutes"));
        Assert.True(args.Bool("toast_on_done"));
        Assert.False(args.Has("folder"));
        Assert.Null(args.Raw("folder"));
        Assert.Null(args.Int("name"));
        Assert.Null(args.Bool("name"));
        var schedule = args.Raw("schedule");
        Assert.NotNull(schedule);
        Assert.Equal("daily", schedule.Value.GetProperty("kind").GetString());

        Accepted("list_tasks", "{}");
        Accepted("get_run", """{"task_id":"0000000a","run_id":"20261117-080000"}""");
        Accepted("set_task_active", """{"task_id":"0000000a","active":false}""");
        Accepted("create_task", """{"name":"N","prompt":"a b","schedule":{"kind":"manual"},"max_minutes":30.0}""");   // 30.0 ist ganzzahlig
    }

    [Fact]
    public void Unbekanntes_Feld_wird_abgelehnt()
    {
        var error = Rejected("get_task", """{"task_id":"0000000a","taskId":"0000000a"}""");
        Assert.Contains("„taskId“", error);
        Assert.Contains("task_id", error);   // nennt, was erlaubt ist
        Rejected("list_tasks", """{"alle":true}""");

        // auch im Takt, mit Pfad.
        var nested = Create();
        nested["schedule"]!["zone"] = "Europe/Berlin";
        Assert.Contains("„schedule.zone“", Rejected("create_task", nested.ToJsonString()));

        // Ein Feldname mit Steuerzeichen oder überlang erscheint nur gekürzt in einer Zeile.
        var odd = Rejected("get_task", "{\"task_id\":\"0000000a\",\"x\\ny" + new string('z', 500) + "\":1}");
        Assert.DoesNotContain('\n', odd);
        Assert.True(odd.Length < 400, odd.Length.ToString());
    }

    [Theory]
    [InlineData("approval")]
    [InlineData("allowed_tools")]
    [InlineData("allowedTools")]
    [InlineData("max_budget_usd")]
    [InlineData("maxBudgetUsd")]
    [InlineData("permission_mode")]
    [InlineData("permissionMode")]
    [InlineData("folder")]
    public void Feld_fuer_Rechte_nennt_den_Owner(string key)
    {
        const string Owner = "Freigabemodus, erlaubte Werkzeuge, Kostengrenze und Ordner ändert nur der Owner im Fenster „Aufgaben“. Erlaubte Werkzeuge kannst du mit proposed_tools nur vorschlagen.";
        Assert.Equal(Owner, McpTexts.OwnerOnly);
        var update = new JsonObject { ["task_id"] = "0000000a", [key] = "auto" };
        Assert.Equal(Owner, Rejected("update_task", update.ToJsonString()));
        var create = Create();
        create[key] = "x";
        Assert.Equal(Owner, Rejected("create_task", create.ToJsonString()));
    }

    [Fact]
    public void Pflichtfeld_fehlt()
    {
        var error = Rejected("get_task", "{}");
        Assert.Contains("„task_id“", error);
        Assert.Contains("fehlt", error);
        Assert.Contains("„run_id“", Rejected("get_run", """{"task_id":"0000000a"}"""));
        Assert.Contains("„active“", Rejected("set_task_active", """{"task_id":"0000000a"}"""));
        Assert.Contains("„schedule“", Rejected("create_task", """{"name":"N","prompt":"a b"}"""));
        Assert.Contains("„schedule.kind“", Rejected("create_task", """{"name":"N","prompt":"a b","schedule":{"times":["15:00"]}}"""));

        // Mehrere Fehler zugleich: jeder Satz einmal.
        var many = Rejected("create_task", "{}");
        Assert.Contains("„name“", many);
        Assert.Contains("„prompt“", many);
        Assert.Contains("„schedule“", many);
    }

    [Fact]
    public void Falscher_Typ()
    {
        Assert.Contains("ganze Zahl", Rejected("update_task", """{"task_id":"0000000a","max_minutes":"30"}"""));
        Assert.Contains("ganze Zahl", Rejected("update_task", """{"task_id":"0000000a","max_minutes":30.5}"""));
        Assert.Contains("ganze Zahl", Rejected("update_task", """{"task_id":"0000000a","max_minutes":1e400}"""));
        Assert.Contains("Text", Rejected("get_task", """{"task_id":5}"""));
        Assert.Contains("Text", Rejected("get_task", """{"task_id":null}"""));   // null nur bei Modell und Effort
        Assert.Contains("true oder false", Rejected("update_task", """{"task_id":"0000000a","toast_on_done":"ja"}"""));
        Assert.Contains("true oder false", Rejected("set_task_active", """{"task_id":"0000000a","active":null}"""));
        Assert.Contains("Objekt", Rejected("update_task", """{"task_id":"0000000a","schedule":"täglich um 15 Uhr"}"""));
        Assert.Contains("Liste", Rejected("update_task", """{"task_id":"0000000a","schedule":{"kind":"daily","times":"15:00"}}"""));
        Assert.Contains("ganze Zahl", Rejected("update_task", """{"task_id":"0000000a","schedule":{"kind":"monthly","dayOfMonth":"1"}}"""));
        var model = Rejected("update_task", """{"task_id":"0000000a","model":5}""");
        Assert.Contains("„model“", model);
        Assert.Contains("Text oder null", model);
    }

    [Fact]
    public void Einzelnes_Ersatzzeichen_ist_Feldfehler()
    {
        // GetString wirft bei einem maskierten einzelnen Ersatzzeichen InvalidOperationException (keine JsonException):
        // ein Fehler des Felds mit dem Satz wie bei falschem Typ, nie InternalError.
        var wrongType = Rejected("update_task", """{"task_id":"0000000a","name":5}""");
        foreach (var value in new[] { "\\ud800", "a\\udc00b", "\\ud83d" })
        {
            var json = "{\"task_id\":\"0000000a\",\"name\":\"" + value + "\"}";
            Assert.Equal(wrongType, Rejected("update_task", json));
            using var doc = JsonDocument.Parse(json);
            McpInput.Read(Tool("update_task"), doc.RootElement, out _, out var fields);
            Assert.Equal(["name"], fields);
        }
        Assert.Contains("„task_id“", Rejected("get_task", """{"task_id":"\ud800"}"""));
        Assert.Contains("„schedule.cron“", Rejected("update_task", """{"task_id":"0000000a","schedule":{"kind":"cron","cron":"\udfff"}}"""));
        Assert.Contains("„model“", Rejected("update_task", """{"task_id":"0000000a","model":"\ud800"}"""));

        // Auch ein Feldname mit einzelnem Ersatzzeichen ist ein Fehler der Eingabe.
        using var key = JsonDocument.Parse("""{"task_id":"0000000a","\ud800":1}""");
        Assert.Null(McpInput.Read(Tool("get_task"), key.RootElement, out var keyError, out var keyFields));
        Assert.False(string.IsNullOrWhiteSpace(keyError));
        Assert.Equal(["(unbekanntes Feld)"], keyFields);
    }

    [Fact]
    public void Grenzen_aus_dem_Schema()
    {
        Assert.Contains("zwischen 5 und 240", Rejected("update_task", """{"task_id":"0000000a","max_minutes":4}"""));
        Assert.Contains("zwischen 5 und 240", Rejected("update_task", """{"task_id":"0000000a","max_minutes":241}"""));
        Assert.Contains("zwischen 5 und 240", Rejected("update_task", """{"task_id":"0000000a","max_minutes":-2147483649}"""));
        Accepted("update_task", """{"task_id":"0000000a","max_minutes":5}""");
        Accepted("update_task", """{"task_id":"0000000a","max_minutes":240}""");

        Assert.Contains("höchstens 80 Zeichen", Rejected("create_task", Create(name: new string('a', 81)).ToJsonString()));
        Assert.NotNull(Read("create_task", Create(name: new string('a', 80)), out _));
        // Längen in string.Length (UTF-16) wie AutoTask.Validate – ein Emoji zählt zwei.
        Assert.Contains("höchstens 80 Zeichen", Rejected("create_task", Create(name: new string('a', 79) + "😀").ToJsonString()));
        Assert.NotNull(Read("create_task", Create(prompt: new string('a', 3999) + " " + new string('b', 3998) + "😀"), out _));
        Assert.Contains("höchstens 8000 Zeichen",
            Rejected("create_task", Create(prompt: new string('a', 3999) + " " + new string('b', 3999) + "😀").ToJsonString()));
    }

    [Fact]
    public void Null_fuer_model_erlaubt()
    {
        var create = Create();
        create["model"] = null;
        create["effort"] = null;
        var args = Read("create_task", create, out var error);
        Assert.Null(error);
        Assert.NotNull(args);
        Assert.True(args.Has("model"));
        Assert.Null(args.Text("model"));
        Assert.True(args.Has("effort"));
        Accepted("update_task", """{"task_id":"0000000a","model":null,"effort":""}""");
    }

    [Fact]
    public void Protokoll_nennt_nur_bekannte_Felder()
    {
        using var doc = JsonDocument.Parse(
            """{"task_id":"0000000a","Geheimer Name":1,"approval":"auto","max_minutes":1,"schedule":{"kind":"daily","Geheim":2}}""");
        Assert.Null(McpInput.Read(Tool("update_task"), doc.RootElement, out var error, out var fields));
        Assert.NotNull(error);
        Assert.Equal(["(unbekanntes Feld)", "approval", "max_minutes", "schedule.(unbekanntes Feld)"], fields.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(fields, f => f.Contains("Geheim", StringComparison.Ordinal));

        using var ok = JsonDocument.Parse("""{"task_id":"0000000a"}""");
        Assert.NotNull(McpInput.Read(Tool("get_task"), ok.RootElement, out _, out var none));
        Assert.Empty(none);
    }

    [Fact]
    public void Unbekanntes_Schluesselwort_im_Schema_wirft()
    {
        // Ein Schlüsselwort, das McpInput nicht deutet, wäre ein Versprechen ohne Prüfung: ein Fehler des Katalogs, nicht der Eingabe.
        var tool = new McpToolDefinition("probe", "Probe", "Probe.",
            """{"type":"object","properties":{"kind":{"type":"string","enum":["a"]}},"additionalProperties":false}""", ReadOnly: true);
        using var doc = JsonDocument.Parse("""{"kind":"b"}""");
        Assert.Throws<InvalidOperationException>(() => McpInput.Read(tool, doc.RootElement, out _));
    }
}
