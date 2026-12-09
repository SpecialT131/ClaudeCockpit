// ClaudeModelCatalogTests.cs – Tests des Lesers von Claudes Modellkatalog
// Zweck: Name, Fenster und Effort-Folge je Modell in der Reihenfolge der Datei (künstliche, verkleinerte Datei in der Form
//        von cache\model-catalog\*.json); fehlende Felder und jeder Lesefehler liefern keine Ausnahme.
// Stand: 2026-12-01
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class ClaudeModelCatalogTests
{
    private const string Sample = """
        {"version":1,"fetchedAt":"2026-11-24T10:00:00Z","staleAt":"2026-11-25T10:00:00Z","catalog":{"surface":"cc","config":{"id":"x","models":[
          {"id":"claude-opus-5-5","name":"Opus 5.5","runtime":{"max_input_tokens":1000000,"effort_levels":["low","medium","high","xhigh","max"]}},
          {"id":"claude-haiku-4-5-20251001","name":"Haiku 4.5","runtime":{"max_input_tokens":200000}},
          {"id":"claude-alt","name":"Alt","runtime":{"effort_levels":null}},
          {"id":"claude-ohne-runtime","name":"Ohne"},
          {"name":"ohne Kennung"}
        ]}}}
        """;

    private static string Root(string json)
    {
        var root = Path.Combine(Path.GetTempPath(), "ClaudeModelCatalogTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "cache", "model-catalog"));
        File.WriteAllText(Path.Combine(root, "cache", "model-catalog", "a.json"), json);
        return root;
    }

    [Fact]
    public void Katalog_liest_Name_Fenster_und_Efforts_in_Folge()
    {
        var root = Root(Sample);
        try
        {
            var m = ClaudeModelCatalog.Load(root);
            Assert.Equal(new[] { "claude-opus-5-5", "claude-haiku-4-5-20251001", "claude-alt", "claude-ohne-runtime" }, m.Select(x => x.Id));
            Assert.Equal("Opus 5.5", m[0].Name);
            Assert.Equal(1_000_000, m[0].Window);
            Assert.Equal(new[] { "low", "medium", "high", "xhigh", "max" }, m[0].Efforts);
            Assert.Equal(200_000, m[1].Window);
            Assert.Empty(m[1].Efforts);            // fehlt → leere Liste, Modell bleibt
            Assert.Null(m[2].Window);
            Assert.Empty(m[2].Efforts);            // null → leer
            Assert.Null(m[3].Window);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Katalog_ungewoehnliche_Formen_einzelner_Modelle()
    {
        const string json = """
            {"catalog":{"config":{"models":[
              {"id":"a","name":"A","runtime":5},
              {"id":"b","name":"B","runtime":{"effort_levels":"low","max_input_tokens":"viel"}},
              {"id":"c","name":"C","runtime":{"effort_levels":["low",5,"",null,"max"],"max_input_tokens":1000.5}},
              {"id":"d","runtime":{"max_input_tokens":null}},
              7
            ]}}}
            """;
        var root = Root(json);
        try
        {
            var m = ClaudeModelCatalog.Load(root);
            Assert.Equal(new[] { "a", "b", "c", "d" }, m.Select(x => x.Id));
            Assert.Null(m[0].Window); Assert.Empty(m[0].Efforts);
            Assert.Null(m[1].Window); Assert.Empty(m[1].Efforts);
            Assert.Null(m[2].Window);
            Assert.Equal(new[] { "low", "max" }, m[2].Efforts);
            Assert.Equal("d", m[3].Name);          // ohne Namen gilt die Kennung
            Assert.Null(m[3].Window);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Katalog_mehrere_Dateien_gilt_die_zuletzt_geschriebene()
    {
        var root = Root("""{"catalog":{"config":{"models":[{"id":"alt","name":"Alt"}]}}}""");
        try
        {
            var dir = Path.Combine(root, "cache", "model-catalog");
            var neu = Path.Combine(dir, "0-neu.json");
            File.WriteAllText(neu, """{"catalog":{"config":{"models":[{"id":"neu","name":"Neu"}]}}}""");
            File.SetLastWriteTimeUtc(Path.Combine(dir, "a.json"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(neu, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.Equal("neu", Assert.Single(ClaudeModelCatalog.Load(root)).Id);

            // Gleichstand: die erste nach Name.
            File.SetLastWriteTimeUtc(Path.Combine(dir, "a.json"), new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.Equal("neu", Assert.Single(ClaudeModelCatalog.Load(root)).Id);   // "0-neu.json" < "a.json"
            File.SetLastWriteTimeUtc(Path.Combine(dir, "a.json"), new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.Equal("alt", Assert.Single(ClaudeModelCatalog.Load(root)).Id);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Katalog_Datei_ohne_runtime_zaehlt_nicht_vor_einer_mit()
    {
        // Claude schreibt neben ‹…›-cc.json eine ‹…›-cc.badges.json (nur Kennung und Abschnitt) mit derselben Änderungszeit
        var root = Root("""{"catalog":{"config":{"models":[{"id":"m","name":"Modell","runtime":{"max_input_tokens":1000000}}]}}}""");
        try
        {
            var dir = Path.Combine(root, "cache", "model-catalog");
            var badges = Path.Combine(dir, "a.badges.json");
            File.WriteAllText(badges, """{"catalog":{"config":{"models":[{"id":"m","section":"x"},{"id":"n","section":"y"}]}}}""");
            foreach (var later in new[] { 0, 5 })   // gleich alt, dann sogar jünger
            {
                var t = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(Path.Combine(dir, "a.json"), t);
                File.SetLastWriteTimeUtc(badges, t.AddSeconds(later));
                var m = Assert.Single(ClaudeModelCatalog.Load(root, out var failure));
                Assert.Equal(("m", "Modell", 1_000_000L), (m.Id, m.Name, m.Window!.Value));
                Assert.Null(failure);
            }
            // andere Form derselben Nebendatei: ebenso; nur sie allein: ihr Fehler bzw. ihre Modelle wie bisher
            File.WriteAllText(badges, "[]");
            File.SetLastWriteTimeUtc(badges, new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.Equal("m", Assert.Single(ClaudeModelCatalog.Load(root, out var other)).Id);
            Assert.Null(other);
            File.Delete(Path.Combine(dir, "a.json"));
            Assert.Empty(ClaudeModelCatalog.Load(root, out var alone));
            Assert.Equal("InvalidDataException", alone);
            File.WriteAllText(badges, """{"catalog":{"config":{"models":[{"id":"n","section":"y"}]}}}""");
            Assert.Equal("n", Assert.Single(ClaudeModelCatalog.Load(root)).Id);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Katalog_fehlt_oder_kaputt_leer()
    {
        Assert.Empty(ClaudeModelCatalog.Load(Path.Combine(Path.GetTempPath(), "gibt-es-nicht-" + Guid.NewGuid().ToString("N"))));
        Assert.Empty(ClaudeModelCatalog.Load(""));
        foreach (var json in new[] { "{kaputt", "[]", "{\"catalog\":{\"config\":{\"models\":5}}}", "{\"catalog\":null}", "" })
        {
            var root = Root(json);
            try { Assert.Empty(ClaudeModelCatalog.Load(root)); }
            finally { Directory.Delete(root, true); }
        }
    }

    [Fact]
    public void Katalog_meldet_den_Typ_eines_Lesefehlers()   // Zeile „Modellkatalog nicht lesbar (‹Typ›).“ im Dienst
    {
        // fehlt (Ordner oder Datei) oder leere Wurzel: kein Fehler, nur keine Modelle
        Assert.Empty(ClaudeModelCatalog.Load(Path.Combine(Path.GetTempPath(), "gibt-es-nicht-" + Guid.NewGuid().ToString("N")), out var missing));
        Assert.Null(missing);
        Assert.Empty(ClaudeModelCatalog.Load("", out var empty));
        Assert.Null(empty);

        // gelesen: kein Fehler
        var ok = Root(Sample);
        try
        {
            Assert.Equal(4, ClaudeModelCatalog.Load(ok, out var none).Count);
            Assert.Null(none);
        }
        finally { Directory.Delete(ok, true); }

        // kaputt oder leer: der Typ der Ausnahme des Lesers; andere Form: InvalidDataException; nie ein Pfad
        foreach (var (json, expected) in new[] { ("{kaputt", "Json"), ("", "Json"), ("[]", "InvalidDataException"),
                                                  ("{\"catalog\":{\"config\":{\"models\":5}}}", "InvalidDataException") })
        {
            var root = Root(json);
            try
            {
                Assert.Empty(ClaudeModelCatalog.Load(root, out var failure));
                Assert.NotNull(failure);
                Assert.Contains(expected, failure);
                Assert.DoesNotContain("\\", failure);
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
