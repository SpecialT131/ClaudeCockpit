// StatsHintReportFileTests.cs – Tests von hints-report.json
// Zweck: Build aus HintsOut (Projekt = cwd, „Alle Projekte“ = null, Zahlen je Regel, gesehene mit seen = true), kein Inhalt
//        (Kanarienwert in HintFacts und in nicht gemeldeten Feldern), hin und zurück, kaputt/unbekannte version → null, Kürzung, Protokollzeile.
//        Nur Temp-Ordner.
// Stand: 2026-12-02
using System.Text;
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsHintReportFileTests : IDisposable
{
    private const string Canary = "KANARIENWERT-INHALT-4711";
    private static readonly DateTimeOffset At = new(2026, 12, 2, 10, 0, 5, TimeSpan.Zero);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cockpit-report-" + Guid.NewGuid().ToString("N"));
    private string File_ => StatsPaths.ReportPath(StatsPaths.ForTesting(_dir));

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static HintItem Item(string dir, string rule, string level, string subject, long? n = null, long? g = null, string? unit = null,
        string? name = null, long? m = null, bool disk = false, string? window = null, string? model = null) =>
        new("key-" + Canary + "|" + dir + "|" + rule + "|" + subject, dir, rule, level, "topic-" + Canary, subject, name, "folder-" + Canary, new DateOnly(2026, 12, 1), null, n, m, g, unit,
            window, model, disk, ["name-" + Canary], 0, new HintAlso("H7", 3, false));

    private static HintsOut State(DateTimeOffset? checkedAt, IReadOnlyList<HintItem> items, IReadOnlyList<HintSeenOut>? seen = null) =>
        new(checkedAt, false, "ok", 0, new DateOnly(2026, 10, 1), [new HintProject("dir-a", @"C:\Work\A"), new HintProject("dir-b", null)],
            items, seen ?? [], false);

    [Fact]
    public void Build_WirdGeprueft_Null()
    {
        Assert.Null(StatsHintReportFile.Build(State(null, [Item("dir-a", "H4", "warn", "CLAUDE.md")])));
    }

    [Fact]
    public void Build_ProjektZahlenUndGesehene()
    {
        var items = new[]
        {
            Item("dir-a", "H4", "warn", @"C:\Work\A\CLAUDE.md", n: 64000, g: 40000, unit: null),
            Item("", "H9", "info", "Read", n: 30000, g: 25000, unit: "token", name: "Anzeige"),
            Item("dir-b", "H7", "info", "x.md", n: 12),
            Item("dir-gone", "H8", "info", "y.md"),
        };
        var seen = new[]
        {
            new HintSeenOut(new HintSeenEntry("k1", "dir-a", @"C:\Work\A", "t", "alt.md", null, "H4", "warn", new DateOnly(2026, 11, 30)), 0, false),
            new HintSeenOut(new HintSeenEntry("k2", "", null, "t", "global", "N", "H1", "info", new DateOnly(2026, 11, 30)), -1, false),
        };
        var report = StatsHintReportFile.Build(State(At, items, seen))!;
        Assert.Equal(At, report.CheckedAt);
        Assert.Equal(6, report.Items.Count);
        Assert.Equal(new StatsHintReportItem("H4", "warn", @"C:\Work\A", @"C:\Work\A\CLAUDE.md", null, 64000, 40000, null, false), report.Items[0]);
        Assert.Equal(new StatsHintReportItem("H9", "info", null, "Read", "Anzeige", 30000, 25000, "token", false), report.Items[1]);
        Assert.Equal("dir-b", report.Items[2].Project);   // Projekt ohne bekanntes cwd: wie die Seite, der Ordnername unter projects
        Assert.Equal(12, report.Items[2].Value);
        Assert.Equal("dir-gone", report.Items[3].Project);   // Projekt nicht in der Liste
        Assert.Equal(new StatsHintReportItem("H4", "warn", @"C:\Work\A", "alt.md", null, null, null, null, true), report.Items[4]);
        Assert.Equal(new StatsHintReportItem("H1", "info", null, "global", "N", null, null, null, true), report.Items[5]);
    }

    private static HintSeenOut Seen(HintItem item, string level, string? cwd = null) =>
        new(new HintSeenEntry(item.Key, item.Dir, cwd, "t", item.Subject, item.Name, item.Rule, level, new DateOnly(2026, 11, 30)), 0, false);

    [Fact]
    public void Build_GeseheneMeldungDieNochZutrifft_EinmalMitSeenTrue()
    {
        var item = Item("dir-a", "H4", "warn", @"C:\Work\A\CLAUDE.md", n: 64000, g: 40000);
        var report = StatsHintReportFile.Build(State(At, [item], [Seen(item, "warn", @"C:\Work\A")]))!;
        var only = Assert.Single(report.Items);
        Assert.True(only.Seen);
        Assert.Equal(64000, only.Value);   // mit den Zahlen der Meldung
    }

    [Fact]
    public void Build_GesehenAlsInfoMeldungWirdWarnung_BleibtUngesehen()
    {
        var item = Item("dir-a", "H4", "warn", "CLAUDE.md", n: 64000, g: 40000);
        var report = StatsHintReportFile.Build(State(At, [item], [Seen(item, "info", @"C:\Work\A")]))!;
        var only = Assert.Single(report.Items);   // der Aufstieg steht oben als Meldung, die gesehene Zeile entfällt (wie die Seite)
        Assert.False(only.Seen);
    }

    [Fact]
    public void Build_GesehenAlsWarnungMeldungNurInfo_GiltAlsGesehen()
    {
        var item = Item("dir-a", "H7", "info", "x.md", n: 300);
        var report = StatsHintReportFile.Build(State(At, [item], [Seen(item, "warn")]))!;
        Assert.True(Assert.Single(report.Items).Seen);
    }

    [Fact]
    public void Build_GeseheneOhneMeldung_ProjektNameWieDieSeite()
    {
        var gone = new HintSeenOut(new HintSeenEntry("k9", "dir-b", null, "t", "z.md", null, "H4", "warn", new DateOnly(2026, 11, 30)), 1, false);
        var report = StatsHintReportFile.Build(State(At, [], [gone]))!;
        var only = Assert.Single(report.Items);
        Assert.True(only.Seen);
        Assert.Equal("dir-b", only.Project);   // nie null außer „Alle Projekte“
    }

    [Fact]
    public void Build_KeinInhalt_KanarienwertNurInNichtGemeldetenFeldern()
    {
        var report = StatsHintReportFile.Build(State(At, [Item("dir-a", "H4", "warn", "CLAUDE.md", n: 5)]))!;
        Assert.True(StatsHintReportFile.Write(File_, report, out _));
        Assert.DoesNotContain(Canary, File.ReadAllText(File_, Encoding.UTF8));
    }

    [Fact]
    public void Build_AusEchtenFakten_KeinInhaltDerDatei()
    {
        // Fakten mit Kanarienwert im Pfad der Datei nicht, im Stand (Inhalt der Anweisung) ja: der Bericht nennt nur den Gegenstand
        using var tmp = new TempDir();
        var facts = new HintFacts(new DateOnly(2026, 10, 1), [new HintProject("dir-a", tmp.Root)], [],
            [new HintStandFact("dir-a", "skills", "s1", At, new HintStandData("1", new HintStand("skills", [], 5, 2, [Canary, Canary + "2"], 0)).ToJson(), null, 0)]);
        var disk = new StatsHintDisk(() => false);
        var built = StatsHintBuilder.Build(facts, disk, [], tmp.Root, TimeZoneInfo.Utc);
        var feed = new StatsHintFeed(StatsHintSeen.Load(Path.Combine(_dir, "seen.json")));
        feed.Entered(1, facts.RecentFrom);
        Assert.NotNull(built);
        Assert.True(feed.Checked(1, built, [], false, At));
        var report = StatsHintReportFile.Build(feed.State())!;
        Assert.Contains(report.Items, i => i.Rule == "H6");   // sonst liefe der Kanarienwert-Test leer
        Assert.True(StatsHintReportFile.Write(File_, report, out _));
        Assert.DoesNotContain(Canary, File.ReadAllText(File_, Encoding.UTF8));
    }

    [Fact]
    public void Build_ZahlenWieDieSeite_TotalAtLeastFensterModellVorlaeufig()
    {
        var items = new[]
        {
            Item("dir-a", "H5", "warn", "", n: 16000, m: 4),
            Item("dir-a", "H6", "info", "", n: 3, m: 9),
            Item("dir-a", "H4", "warn", "CLAUDE.md", n: 64000, g: 40000, window: "big", model: "claude-x", disk: true),
        };
        var state = State(At, items) with { FirstPass = true };
        var report = StatsHintReportFile.Build(state)!;
        Assert.True(report.Preliminary);
        Assert.Equal((4L, false, null, null), (report.Items[0].Total, report.Items[0].AtLeast, report.Items[0].Window, report.Items[0].Model));
        Assert.Equal(9L, report.Items[1].Total);
        Assert.Equal((null, true, "big", "claude-x"), (report.Items[2].Total, report.Items[2].AtLeast, report.Items[2].Window, report.Items[2].Model));
        Assert.True(StatsHintReportFile.Write(File_, report, out _));
        var text = File.ReadAllText(File_, Encoding.UTF8);
        Assert.Contains("\"preliminary\":true", text);
        Assert.Contains("\"total\":9", text);
        Assert.Contains("\"atLeast\":true", text);
        Assert.Contains("\"window\":\"big\"", text);
        Assert.Equal(report.Items, StatsHintReportFile.Read(File_)!.Items);
        Assert.True(StatsHintReportFile.Read(File_)!.Preliminary);
    }

    [Fact]
    public void Write_OhneZusatzfelder_SchreibtSieNicht()
    {
        var report = StatsHintReportFile.Build(State(At, [Item("dir-a", "H1", "info", "a.md", n: 5)]))!;
        Assert.False(report.Preliminary);
        Assert.True(StatsHintReportFile.Write(File_, report, out _));
        var text = File.ReadAllText(File_, Encoding.UTF8);
        foreach (var field in new[] { "preliminary", "total", "atLeast", "window", "model" }) Assert.DoesNotContain("\"" + field + "\"", text);
    }

    [Fact]
    public void HinUndZurueck()
    {
        var report = new StatsHintReport(At.AddTicks(1234), [
            new("H4", "warn", @"C:\Work\A", "Pfad \"mit\" Zeichen\tä", "Name", 64000, 40000, "chars", false),
            new("H1", "info", null, "global", null, null, null, null, true),
        ]);
        Assert.True(StatsHintReportFile.Write(File_, report, out var failure));
        Assert.Null(failure);
        var read = StatsHintReportFile.Read(File_)!;
        Assert.Equal(report.CheckedAt, read.CheckedAt);
        Assert.Equal(report.Items, read.Items);
        Assert.Equal((byte)'{', File.ReadAllBytes(File_)[0]);   // kein BOM
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void Read_FehltKaputtUnbekannteVersion_Null()
    {
        Assert.Null(StatsHintReportFile.Read(File_));
        Directory.CreateDirectory(_dir);
        File.WriteAllText(File_, "{ kaputt");
        Assert.Null(StatsHintReportFile.Read(File_));
        File.WriteAllText(File_, "{\"version\":2,\"checkedAt\":\"2026-12-02T10:00:00Z\",\"items\":[]}");
        Assert.Null(StatsHintReportFile.Read(File_));
        File.WriteAllText(File_, "{\"version\":1,\"checkedAt\":\"2026-12-02T10:00:00Z\",\"items\":[{\"rule\":\"H1\",\"level\":\"info\",\"zusatz\":1},5,{}]}");
        var read = StatsHintReportFile.Read(File_)!;
        Assert.Single(read.Items);   // unbekannte Felder ignoriert, kaputte Einträge fallen weg
    }

    [Fact]
    public void Build_KuerztTextUndZahl()
    {
        var long_ = new string('x', 2000) + "\U0001F600";
        var items = Enumerable.Range(0, 1200).Select(i => Item("dir-a", "H1", "info", long_ + i)).ToList();
        var report = StatsHintReportFile.Build(State(At, items))!;
        Assert.Equal(StatsHintReportFile.MaxItems, report.Items.Count);
        Assert.All(report.Items, i => Assert.Equal(StatsHintReportFile.MaxText, i.Subject.Length));
        Assert.True(StatsHintReportFile.Write(File_, report, out _));
        Assert.True(new FileInfo(File_).Length < 1024 * 1024);
        Assert.NotNull(StatsHintReportFile.Read(File_));
    }

    [Fact]
    public void Write_UngueltigesUtf16_KeineAusnahme()
    {
        var report = new StatsHintReport(At, [new("H1", "info", null, "kaputt\uD800", null, null, null, null, false)]);
        // der Schreiber ersetzt ein einzelnes Surrogat durch U+FFFD (kein Fehler, nie eine halbe Datei)
        Assert.True(StatsHintReportFile.Write(File_, report, out var failure));
        Assert.Null(failure);
        Assert.Contains("kaputt", StatsHintReportFile.Read(File_)!.Items[0].Subject);
    }

    [Fact]
    public void Protokollzeile_FesterText()
    {
        Assert.Equal("Zentrale: Statistik: Bericht der Hinweise nicht geschrieben (IOException).", StatsLog.HintReportFailed("IOException"));
        Assert.Contains("(unbekannt)", StatsLog.HintReportFailed("Pfad C:\\geheim"));
    }
}
