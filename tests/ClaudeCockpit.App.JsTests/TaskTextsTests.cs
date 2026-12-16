// TaskTextsTests.cs – Wächter der Textmodule texts/task-review.* und texts/task-rules.* (Prüf-Dialog, Regelhinweise, Ablehnungen)
// Zweck: Jeder Code des Hosts (Regelhinweise, Prüf-Ergebnisse) hat in Deutsch und Englisch
//        einen Satz; keine zweite Liste in JS; Feldnamen der Prüfung; Englisch ohne deutsche Zeichen; Auswahl nach Sprache;
//        die Schlüssel, die spätere Tasks nutzen.
//        Die Gleichheit der Schlüssel beider Sprachen prüft TextModuleTests (findet die Module selbst).
// Stand: 2026-12-16
using System.Reflection;
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;
using Jint;
using Jint.Native;

namespace ClaudeCockpit.App.JsTests;

public sealed class TaskTextsTests
{
    /// <summary>Läuft durch ein Textmodul und liefert jedes Blatt als [Pfad, Text, Art]; Funktionen werden mit Beispielwerten aufgerufen.</summary>
    private const string Walker = """
        (function (root) {
          const out = [];
          const walk = (o, path) => {
            for (const k of Object.keys(o)) {
              const v = o[k];
              const p = path ? path + '.' + k : k;
              if (typeof v === 'function') {
                // Jint liefert keinen Quelltext: Parameternamen über einen Proxy, der die gelesenen Schlüssel merkt
                const names = new Set();
                const probe = new Proxy({}, { get(t, key) { if (typeof key === 'string') names.add(key); return 'x'; } });
                out.push([p, String(v(probe)), 'fn:' + Array.from(names).sort().join(',')]);
              } else if (typeof v === 'string') out.push([p, v, 'text']);
              else if (v !== null && typeof v === 'object') walk(v, p);
              else out.push([p, String(v), 'other']);
            }
          };
          walk(root, '');
          return JSON.stringify(out);
        })
        """;

    private sealed record Leaf(string Path, string Value, string Kind);

    private static List<Leaf> Leaves(string module)
    {
        var engine = new Engine(o => o.EnableModules(JsModule.Root));
        var root = engine.Modules.Import("./texts/" + module).Get("default");
        var json = engine.Invoke(engine.Evaluate(Walker), root).AsString();
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray()
            .Select(e => new Leaf(e[0].GetString()!, e[1].GetString()!, e[2].GetString()!))
            .ToList();
    }

    private static readonly string[] Languages = ["de", "en"];

    private static IEnumerable<string> ConstValues(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!);

    [Fact]
    public void Jeder_Regelcode_hat_einen_Hinweis()
    {
        var codes = ConstValues(typeof(AutoTaskRuleHints)).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(10, codes.Count);   // seit Fix Aufgaben-Ablehnungen mit handbackReview
        foreach (var lang in Languages)
        {
            var leaves = Leaves($"task-rules.{lang}.js");
            var hints = leaves.Where(l => l.Path.StartsWith("hints.", StringComparison.Ordinal)).ToList();
            Assert.Equal(codes, hints.Select(h => h.Path["hints.".Length..]).Order(StringComparer.Ordinal).ToList());
            Assert.All(hints, h => Assert.False(string.IsNullOrWhiteSpace(h.Value), $"{lang}: hints.{h.Path} leer"));
        }
    }

    [Fact]
    public void Jedes_Pruefergebnis_hat_einen_Satz()
    {
        var codes = ConstValues(typeof(AutoTaskReviewCodes)).ToList();
        Assert.Equal(7, codes.Count);
        var results = codes.Except(["done", "gone", "stale"]).Order(StringComparer.Ordinal).ToList();
        foreach (var lang in Languages)
        {
            var leaves = Leaves($"task-review.{lang}.js");
            Assert.Equal(results, leaves.Where(l => l.Path.StartsWith("result.", StringComparison.Ordinal))
                .Select(l => l.Path["result.".Length..]).Order(StringComparer.Ordinal).ToList());
            foreach (var action in new[] { "activate", "revert", "dismiss" })
            {
                var leaf = Assert.Single(leaves, l => l.Path == "done." + action);
                Assert.Equal("fn:name", leaf.Kind);
            }
            Assert.Equal("fn:fields", Assert.Single(leaves, l => l.Path == "result.beforeInvalid").Kind);
            foreach (var key in new[] { "changedAgain", "resolved", "gone", "noAnswer" })
                Assert.False(string.IsNullOrWhiteSpace(Assert.Single(leaves, l => l.Path == key).Value), $"{lang}: {key}");
        }
    }

    [Fact]
    public void Feldnamen_der_Pruefung()
    {
        foreach (var lang in Languages)
        {
            var fields = Leaves($"task-review.{lang}.js").Where(l => l.Path.StartsWith("fields.", StringComparison.Ordinal))
                .Select(l => l.Path["fields.".Length..]).Order(StringComparer.Ordinal).ToList();
            Assert.Equal(new[] { "active", "effort", "maxMinutes", "model", "name", "prompt", "schedule", "toastOnDone" }, fields);
        }
    }

    [Fact]
    public void Kein_Text_ist_leer()
    {
        foreach (var module in new[] { "task-review", "task-rules" })
            foreach (var lang in Languages)
                Assert.All(Leaves($"{module}.{lang}.js"), l => Assert.False(string.IsNullOrWhiteSpace(l.Value), $"{module}.{lang}: {l.Path} leer"));
    }

    [Fact]
    public void Schluessel_fuer_spaetere_Tasks()
    {
        foreach (var lang in Languages)
        {
            var review = Leaves($"task-review.{lang}.js").Select(l => l.Path).ToHashSet();
            var rules = Leaves($"task-rules.{lang}.js").Select(l => l.Path).ToHashSet();
            Assert.Contains("entry.label", review);
            Assert.Contains("denial.none", rules);
            Assert.Contains("denial.folderNone", rules);
            Assert.Contains("denial.hintBody", rules);
            Assert.Contains("allow.nothing", rules);
            Assert.Contains("allow.requestedAuto", rules);
        }
    }

    [Fact]
    public void Der_neue_Satz_der_Ablehnung_ohne_Regel_sagt_eng()
    {
        var de = Leaves("task-rules.de.js").Single(l => l.Path == "denial.none").Value;
        Assert.StartsWith("Kein enger Vorschlag: ", de, StringComparison.Ordinal);
        var en = Leaves("task-rules.en.js").Single(l => l.Path == "denial.none").Value;
        Assert.StartsWith("No narrow suggestion: ", en, StringComparison.Ordinal);
    }

    [Fact]
    public void Englisch_ohne_deutsche_Zeichen()
    {
        foreach (var module in new[] { "task-review", "task-rules" })
            Assert.All(Leaves($"{module}.en.js"), l =>
                Assert.DoesNotMatch("[äöüÄÖÜß„“]", l.Value));
    }

    [Fact]
    public void Deutsch_hat_echte_Umlaute_und_deutsche_Anfuehrungszeichen()
    {
        var all = string.Concat(Leaves("task-review.de.js").Concat(Leaves("task-rules.de.js")).Select(l => l.Value));
        Assert.Contains("„", all);
        Assert.Contains("ü", all);    }

    [Fact]
    public void Auswahl_nach_Sprache()
    {
        JsModule.LoadWithQuery("?lang=en", "texts/task-review.js", "texts/task-rules.js").Check("""
            eq(taskReviewTexts.buttons.revert, 'Revert', 'en Zurücknehmen');
            eq(taskReviewTexts.entry.label, 'Review prompt…', 'en entry.label');
            eq(taskRulesTexts.allow.broader, 'Allow more broadly', 'en breiter');
            eq(taskRulesTexts.denial.reason, 'Reason from Claude Code: ', 'en Begründung');
            """);
        JsModule.Load("texts/task-review.js", "texts/task-rules.js").Check("""
            eq(taskReviewTexts.buttons.revert, 'Zurücknehmen', 'de Zurücknehmen');
            eq(taskReviewTexts.entry.label, 'Auftrag prüfen …', 'de entry.label');
            eq(taskRulesTexts.allow.broader, 'Breiter erlauben', 'de breiter');
            eq(taskReviewTexts.done.revert({ name: 'N' }), '„N“ ist auf den Stand vor Claudes Änderung zurückgenommen.', 'de done.revert');
            """);
    }
}
