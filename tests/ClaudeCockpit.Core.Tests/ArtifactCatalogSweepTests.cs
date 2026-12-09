// ArtifactCatalogSweepTests.cs – Durchgang des Artefakt-Verzeichnisses über mehrere Projekte
// Zweck: Candidates (Unterordner von Claudes projects, von ‹ort›\sessions jedes Ablageorts und die bekannten Namen; nur gültige
//        Namen, ohne Doppel, Groß/Klein egal; Änderungszeit = die jüngste über alle Wurzeln), Order (jüngste zuerst, ohne Zeit
//        zuletzt, Gleichstand nach Name) und Run (je Projekt ScanProject, Fortschritt Done von Total mit monotonem Anteil, Abbruch
//        vor dem nächsten Projekt und in der Pause, nur Neues im zweiten Lauf, Drossel über wait, belegtes Verzeichnis wirft).
//        Claudes Ordner liegt unter ‹tmp›\claude, die Ablage daneben; Zeilen wie ArtifactCatalogScannerTests (publish mit
//        toolUseResult). Uhren der Drossel künstlich, keine echte Wartezeit (außer der Schreibfrist von SQLite im letzten Fall).
//        keine Pause nach dem letzten Projekt (Klein 2), fehlendes oder verschwundenes Projekt zählt
//        als fertig (Klein 5), CatalogScope kopiert die Listen (Klein 4).
// Stand: 2026-12-09
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactCatalogSweepTests : IDisposable
{
    private const string Alpha = "C--Alpha";
    private const string Beta = "C--Beta";
    private const string Gamma = "C--Gamma";
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly DateTime T0 = new(2026, 11, 23, 10, 0, 0, DateTimeKind.Utc);

    private readonly TempDir _tmp = new();
    private readonly ArtifactCatalogStore _store;
    private readonly List<string> _odd = [];   // Ordner, die sich nur über \\?\ anlegen und löschen lassen

    public ArtifactCatalogSweepTests() =>
        _store = ArtifactCatalogStore.Open(ArtifactCatalogPaths.ForTesting(_tmp.Combine("katalog")), out _);

    public void Dispose()
    {
        _store.Dispose();
        foreach (var odd in _odd)
        {
            try { Directory.Delete(@"\\?\" + odd, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        SqliteConnection.ClearAllPools();
        _tmp.Dispose();
    }

    private string Projects => _tmp.Combine("claude", "projects");
    private string Ablage => _tmp.Combine("ablage");
    private string Claude(params string[] parts) => Path.Combine([Projects, .. parts]);
    private string Copy(params string[] parts) => Path.Combine([Ablage, "sessions", .. parts]);

    private static string Link(string art) => "https://claude.ai/artifact/" + art;

    private static string Json(object o) => JsonSerializer.Serialize(o);

    /// <summary>publish eines neuen Artefakts: tool_use und tool_result mit toolUseResult (wie ArtifactCatalogScannerTests).</summary>
    private static string Publish(string toolId, string art, string session) =>
        Json(new
        {
            type = "assistant", sessionId = session, cwd = @"C:\Projekt", timestamp = "2026-11-23T09:00:00.000Z",
            message = new { role = "assistant", content = new object[] { new { type = "tool_use", id = toolId, name = "Artifact", input = new { file_path = @"C:\x\" + art + ".html" } } } },
        }) + "\n" + Json(new
        {
            type = "user", sessionId = session, cwd = @"C:\Projekt", timestamp = "2026-11-23T09:00:00.000Z",
            message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = toolId, content = $"Published C:\\x\\{art}.html at {Link(art)} (Version 1, version id x)" } } },
            toolUseResult = new { url = Link(art), path = @"C:\x\" + art + ".html", artifact_id = art, title = "Titel " + art, updated = false, seq = 1 },
        });

    private static void Write(string path, params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\n", lines) + "\n", Utf8);
    }

    private static void Append(string path, params string[] lines) =>
        File.AppendAllText(path, string.Join("\n", lines) + "\n", Utf8);

    /// <summary>Drei Projekte: Alpha und Beta bei Claude, Gamma nur als Rohkopie im Archiv; je ein Artefakt.</summary>
    private void ThreeProjects()
    {
        Write(Claude(Alpha, "S1.jsonl"), Publish("t1", "ArtA", "S1"));
        Write(Claude(Beta, "S2.jsonl"), Publish("t2", "ArtB", "S2"));
        Write(Copy(Gamma, "S3.jsonl"), Publish("t3", "ArtC", "S3"));
    }

    private HashSet<string> Keys(string project, ArtifactCatalogStore? store = null) =>
        (store ?? _store).Project(project).Select(e => e.Key).ToHashSet();

    private CatalogSweepSummary Run(IReadOnlyList<string> dirs, Action<CatalogSweepProgress>? progress = null,
        ArtifactCatalogStore? store = null, CatalogThrottle? throttle = null, Func<TimeSpan, CancellationToken, bool>? wait = null,
        CancellationToken ct = default) =>
        ArtifactCatalogSweep.Run(store ?? _store, Projects, dirs, [Ablage], progress ?? (_ => { }), throttle, wait ?? ((_, _) => true), ct);

    private ArtifactCatalogStore SecondStore(string name) =>
        ArtifactCatalogStore.Open(ArtifactCatalogPaths.ForTesting(_tmp.Combine(name)), out _);

    /// <summary>Drossel, die bei jedem Aufruf 100 ms CPU sieht und deren Wanduhr nur die Pausen vorrücken: jede Pause 200 ms.</summary>
    private static (CatalogThrottle Throttle, Action<TimeSpan> Waited) Hungry()
    {
        var cpu = TimeSpan.Zero;
        var wall = TimeSpan.Zero;
        var throttle = new CatalogThrottle(CatalogThrottle.DefaultMaxCores, () => cpu += TimeSpan.FromMilliseconds(100), () => wall);
        return (throttle, pause => wall += pause);
    }

    // ------------------------------------------------------------------ Candidates und Order

    [Fact]
    public void Candidates_aus_projects_sessions_und_bekannten_ohne_ungueltige_Namen()
    {
        Directory.CreateDirectory(Claude(Alpha));
        Directory.CreateDirectory(Claude(Beta));
        Write(Claude("lose.jsonl"), "");                     // eine Datei unter projects ist kein Projekt
        Directory.CreateDirectory(Copy(Gamma));              // nur im Archiv
        Directory.CreateDirectory(Copy(Alpha));              // auch im Archiv: einmal, mit der jüngeren Zeit
        var dot = Claude("C--Punkt.");                       // Punkt am Ende: nur über \\?\ anlegbar, kein gültiger Name
        Directory.CreateDirectory(@"\\?\" + dot);
        _odd.Add(dot);
        var inside = _tmp.Combine("claude", "ablage-drin");  // ein Ablageort in Claudes Ordner zählt nicht (wie der Scanner)
        Directory.CreateDirectory(Path.Combine(inside, "sessions", "C--Drin"));
        var missing = _tmp.Combine("fehlt");                 // ein Ablageort, den es nicht gibt
        Directory.SetLastWriteTimeUtc(Claude(Alpha), T0.AddHours(-2));
        Directory.SetLastWriteTimeUtc(Copy(Alpha), T0.AddHours(-1));
        Directory.SetLastWriteTimeUtc(Claude(Beta), T0.AddHours(-3));
        Directory.SetLastWriteTimeUtc(Copy(Gamma), T0.AddMinutes(-30));
        string[] known = ["C--Delta", "..", ".", @"a\b", "a/b", "C:x", "", "  ", " C--Rand", "C--Rand ", "C--Ende.", "a*b", null!];

        var list = ArtifactCatalogSweep.Candidates(Projects, [missing, inside, Ablage], known);

        Assert.Equal(new (string, DateTimeOffset?)[]
        {
            (Alpha, new DateTimeOffset(T0.AddHours(-1))),
            (Beta, new DateTimeOffset(T0.AddHours(-3))),
            ("C--Delta", null),                              // bekannt, aber ohne Ordner: ohne Zeit
            (Gamma, new DateTimeOffset(T0.AddMinutes(-30))),
        }, list.OrderBy(c => c.Name, StringComparer.Ordinal).ToArray());

        // ohne Claudes Ordner (fehlt oder ungültig) und ohne Ablageorte bleiben nur die bekannten Namen
        Assert.Equal(new (string, DateTimeOffset?)[] { ("C--Delta", null) },
            ArtifactCatalogSweep.Candidates(_tmp.Combine("gibt-es-nicht"), [], ["C--Delta", ".."]).ToArray());
        Assert.Equal(new (string, DateTimeOffset?)[] { ("C--Delta", null) },
            ArtifactCatalogSweep.Candidates(null, [], ["C--Delta"]).ToArray());
        Assert.Empty(ArtifactCatalogSweep.Candidates("relativ", [], []));
    }

    [Fact]
    public void Candidates_ohne_Doppel_Gross_Klein_egal()
    {
        Directory.CreateDirectory(Claude(Alpha));
        Directory.CreateDirectory(Copy("c--alpha"));
        Directory.SetLastWriteTimeUtc(Claude(Alpha), T0.AddHours(-5));
        Directory.SetLastWriteTimeUtc(Copy("c--alpha"), T0.AddHours(-4));

        var list = ArtifactCatalogSweep.Candidates(Projects, [Ablage, Ablage.ToUpperInvariant()], ["C--ALPHA", "c--alpha", "C--Neu", "c--NEU"]);

        // die Schreibweise des ersten Fundes (Claudes Ordner), die jüngste Zeit über alle Wurzeln
        Assert.Equal(new (string, DateTimeOffset?)[] { (Alpha, new DateTimeOffset(T0.AddHours(-4))), ("C--Neu", null) }, list.ToArray());
    }

    [Fact]
    public void Order_juengste_zuerst_ohne_Zeit_zuletzt_Gleichstand_nach_Name()
    {
        var t = new DateTimeOffset(T0);
        var order = ArtifactCatalogSweep.Order(
        [
            ("b-gleich", t), ("ohne-b", null), ("A-gleich", t), ("neu", t.AddHours(1)), ("ohne-A", null), ("alt", t.AddHours(-1)),
            ("NEU", t.AddHours(-9)),   // Doppel (Groß/Klein egal): einmal, mit der jüngsten Zeit
        ]);

        Assert.Equal(["neu", "A-gleich", "b-gleich", "alt", "ohne-A", "ohne-b"], order);
        Assert.Empty(ArtifactCatalogSweep.Order([]));
    }

    // ------------------------------------------------------------------ Run

    [Fact]
    public void Run_liest_alle_Projekte_und_meldet_Done_von_Total()
    {
        ThreeProjects();
        var reports = new List<CatalogSweepProgress>();

        // Doppel und ungültige Namen zählen nicht; die Reihenfolge bleibt die des Aufrufers
        var r = Run([Alpha, "c--alpha", "..", Beta, Gamma], reports.Add);

        Assert.Equal(new CatalogSweepSummary(3, 3, 3, r.Bytes, TimeSpan.Zero, false), r);
        Assert.True(r.Bytes > 0);
        Assert.Equal(new HashSet<string> { "ArtA" }, Keys(Alpha));
        Assert.Equal(new HashSet<string> { "ArtB" }, Keys(Beta));
        Assert.Equal(new HashSet<string> { "ArtC" }, Keys(Gamma));   // nur im Archiv

        Assert.All(reports, p => Assert.Equal(3, p.Total));
        Assert.Equal(new CatalogSweepProgress(0, 3, 0, 0, 0), reports[0]);
        Assert.Equal([0, 1, 2, 3], reports.Select(p => p.Done).Distinct());
        Assert.Equal(new CatalogSweepProgress(3, 3, 100, 3, r.Bytes), reports[^1]);
        // nach jedem Projekt eine Meldung mit Done = k (die erste dieses Werts), mit den Bezügen bis dahin
        Assert.Equal([1, 2, 3], reports.Where(p => p.Done > 0).GroupBy(p => p.Done).Select(g => g.First().NewRefs));

        // ohne Projekt: nichts zu tun, keine Meldung
        reports.Clear();
        Assert.Equal(new CatalogSweepSummary(0, 0, 0, 0, TimeSpan.Zero, false), Run(["..", ""], reports.Add));
        Assert.Empty(reports);
    }

    [Fact]
    public void Run_Prozent_monoton_ueber_Projekte()
    {
        // Alpha mit einer großen und einer kleinen Sitzung, Beta und Gamma klein
        var big = Claude(Alpha, "S_neu.jsonl");
        var small = Claude(Alpha, "S_alt.jsonl");
        Write(big, Publish("t1", "ArtGross", "S_neu"), new string('x', 20_000));
        Write(small, Publish("t2", "ArtKlein", "S_alt"));
        File.SetLastWriteTimeUtc(big, T0.AddMinutes(-1));
        File.SetLastWriteTimeUtc(small, T0.AddHours(-1));
        Write(Claude(Beta, "S2.jsonl"), Publish("t3", "ArtB", "S2"));
        Write(Copy(Gamma, "S3.jsonl"), Publish("t4", "ArtC", "S3"));
        var reports = new List<CatalogSweepProgress>();
        var grown = false;

        var r = Run([Alpha, Beta, Gamma], p =>
        {
            reports.Add(p);
            if (grown || p.Done != 0 || p.BytesDone == 0) return;
            // nach der großen Datei wächst die kleine: der Scanner erhöht BytesTotal mitten im Projekt
            grown = true;
            Append(small, new string('y', 50_000));
        });

        Assert.True(grown);
        Assert.Equal(3, r.Projects);
        var percents = reports.Select(p => p.Percent).ToList();
        Assert.Equal(0, percents[0]);
        Assert.Equal(100, percents[^1]);
        Assert.All(percents, p => Assert.InRange(p, 0, 100));
        for (var i = 1; i < percents.Count; i++)
            Assert.True(percents[i] >= percents[i - 1], $"Anteil fällt: {string.Join(", ", percents)}");
        // im ersten Projekt steigt der Anteil schon vor seinem Ende (Bytes des laufenden Projekts), bleibt aber unter einem Drittel
        Assert.Contains(reports, p => p.Done == 0 && p.Percent is > 0 and < 34);
        Assert.All(reports.Where(p => p.Done < p.Total), p => Assert.True(p.Percent < 100, "100 % vor dem Ende"));
        // BytesDone wächst über die Projekte (fertige plus das laufende)
        var bytes = reports.Select(p => p.BytesDone).ToList();
        for (var i = 1; i < bytes.Count; i++) Assert.True(bytes[i] >= bytes[i - 1]);
    }

    [Fact]
    public void Run_Abbruch_vor_dem_naechsten_Projekt_und_in_der_Pause()
    {
        ThreeProjects();

        // (a) nach dem ersten Projekt: das nächste beginnt nicht mehr
        using (var cts = new CancellationTokenSource())
        {
            var r = Run([Alpha, Beta, Gamma], p =>
            {
                if (p.Done == 1) cts.Cancel();
            }, ct: cts.Token);
            Assert.True(r.Cancelled);
            Assert.Equal(1, r.Projects);
            Assert.Equal(new HashSet<string> { "ArtA" }, Keys(Alpha));
            Assert.Empty(Keys(Beta));
            Assert.Empty(Keys(Gamma));
        }

        // (b) in der Pause: wait meldet den Abbruch (das Token der Sichtbarkeit fiel), danach liest nichts mehr
        using (var store = SecondStore("katalog-b"))
        using (var cts = new CancellationTokenSource())
        {
            var (throttle, waited) = Hungry();
            var waits = new List<TimeSpan>();
            var r = Run([Alpha, Beta, Gamma], store: store, throttle: throttle, wait: (pause, token) =>
            {
                waits.Add(pause);
                waited(pause);
                cts.Cancel();
                return !token.IsCancellationRequested;
            }, ct: cts.Token);
            Assert.True(r.Cancelled);
            Assert.Single(waits);                              // die erste Pause kam vor der ersten Datei
            Assert.Equal(TimeSpan.FromMilliseconds(200), r.Paused);
            Assert.Equal(0, r.Projects);
            Assert.Equal(0, r.Files);
            Assert.Empty(Keys(Alpha, store));
            Assert.Empty(Keys(Beta, store));
        }

        // (c) wait meldet false, ohne dass das Token des Aufrufers fiel: auch dann endet der Durchgang
        using (var store = SecondStore("katalog-c"))
        {
            var (throttle, _) = Hungry();
            var calls = 0;
            var r = Run([Alpha, Beta, Gamma], store: store, throttle: throttle, wait: (_, _) => ++calls > 1 ? throw new InvalidOperationException("nach dem Abbruch gewartet") : false);
            Assert.True(r.Cancelled);
            Assert.Equal(1, calls);
            Assert.Empty(Keys(Beta, store));
            Assert.Empty(Keys(Gamma, store));
        }

        // (d) schon abgebrochen: keine Meldung, kein Lesen
        using (var store = SecondStore("katalog-d"))
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            var reports = new List<CatalogSweepProgress>();
            var r = Run([Alpha, Beta], reports.Add, store: store, ct: cts.Token);
            Assert.True(r.Cancelled);
            Assert.Equal(0, r.Projects);
            Assert.DoesNotContain(reports, p => p.Done > 0);
            Assert.Empty(Keys(Alpha, store));
        }
    }

    [Fact]
    public void Run_zweiter_Lauf_liest_nur_Neues()
    {
        ThreeProjects();
        var first = Run([Alpha, Beta, Gamma]);
        Assert.Equal(3, first.Files);
        var reports = new List<CatalogSweepProgress>();

        var second = Run([Alpha, Beta, Gamma], reports.Add);

        Assert.Equal(new CatalogSweepSummary(3, 0, 0, 0, TimeSpan.Zero, false), second);
        Assert.Equal(new CatalogSweepProgress(3, 3, 100, 0, 0), reports[^1]);

        Append(Claude(Beta, "S2.jsonl"), Publish("t9", "ArtNeu", "S2"));
        var third = Run([Alpha, Beta, Gamma]);
        Assert.Equal(1, third.Files);
        Assert.Equal(1, third.NewRefs);
        Assert.True(third.Bytes > 0 && third.Bytes < new FileInfo(Claude(Beta, "S2.jsonl")).Length);   // nur das Angehängte
        Assert.Equal(new HashSet<string> { "ArtB", "ArtNeu" }, Keys(Beta));
    }

    [Fact]
    public void Run_mit_Drossel_ruft_wait_mit_der_Pause()
    {
        ThreeProjects();
        var (throttle, waited) = Hungry();
        var waits = new List<TimeSpan>();
        var tokens = new List<CancellationToken>();

        var r = Run([Alpha, Beta, Gamma], throttle: throttle, wait: (pause, token) =>
        {
            waits.Add(pause);
            tokens.Add(token);
            waited(pause);
            return true;
        });

        Assert.False(r.Cancelled);
        Assert.Equal(3, r.Projects);
        Assert.Equal(new HashSet<string> { "ArtC" }, Keys(Gamma));
        // je Datei (Rückruf des Scanners) und nach jedem Projekt eine Pause; jede genau so lang, wie die Drossel sagt
        Assert.True(waits.Count >= 6, $"nur {waits.Count} Pausen");
        Assert.All(waits, p => Assert.Equal(TimeSpan.FromMilliseconds(200), p));
        Assert.Equal(TimeSpan.FromTicks(waits.Sum(p => p.Ticks)), r.Paused);
        Assert.All(tokens, t => Assert.True(t.CanBeCanceled));   // abbrechbar während der Pause

        // ohne Drossel: nie gewartet
        using var store = SecondStore("katalog-ohne");
        var none = Run([Alpha, Beta, Gamma], store: store, wait: (_, _) => throw new InvalidOperationException("ohne Drossel gewartet"));
        Assert.Equal(TimeSpan.Zero, none.Paused);
        Assert.Equal(3, none.Projects);
    }

    [Fact]
    public void Run_belegtes_Verzeichnis_wirft_SqliteException()
    {
        ThreeProjects();
        using var other = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _store.DatabasePath, Pooling = false }.ToString());
        other.Open();
        using (var hold = other.CreateCommand())
        {
            hold.CommandText = "BEGIN IMMEDIATE;";   // ein anderes Cockpit schreibt gerade – dauerhaft
            hold.ExecuteNonQuery();
        }
        var reports = new List<CatalogSweepProgress>();

        // drei Versuche zu je ≈ 2 s im ersten Projekt, dann der Fehler an den Aufrufer (wie ScanProject)
        var e = Assert.Throws<SqliteException>(() => Run([Alpha, Beta, Gamma], reports.Add));
        Assert.Equal(5, e.SqliteErrorCode & 0xFF);   // SQLITE_BUSY
        Assert.DoesNotContain(reports, p => p.Done > 0);   // das nächste Projekt begann nicht

        using (var release = other.CreateCommand())
        {
            release.CommandText = "ROLLBACK;";
            release.ExecuteNonQuery();
        }
        Assert.Null(_store.FileState(@"claude:C--Beta\S2.jsonl"));
        Assert.Equal(3, Run([Alpha, Beta, Gamma]).NewRefs);   // nichts ging still verloren
    }

    [Fact]
    public void Run_prueft_Argumente()
    {
        Assert.Throws<ArgumentNullException>(() => ArtifactCatalogSweep.Run(null!, Projects, [], [], _ => { }, null, (_, _) => true, default));
        Assert.Throws<ArgumentNullException>(() => ArtifactCatalogSweep.Run(_store, Projects, null!, [], _ => { }, null, (_, _) => true, default));
        Assert.Throws<ArgumentNullException>(() => ArtifactCatalogSweep.Run(_store, Projects, [], [], null!, null, (_, _) => true, default));
        Assert.Throws<ArgumentNullException>(() => ArtifactCatalogSweep.Run(_store, Projects, [], [], _ => { }, null, null!, default));
        Assert.Throws<ArgumentNullException>(() => ArtifactCatalogSweep.Candidates(Projects, null!, []));
        Assert.Throws<ArgumentNullException>(() => ArtifactCatalogSweep.Candidates(Projects, [], null!));
        Assert.Throws<ArgumentNullException>(() => ArtifactCatalogSweep.Order(null!));
    }


    [Fact]
    public void Run_ohne_Pause_nach_dem_letzten_Projekt()
    {
        // Nach der letzten Datei des letzten Projekts kommt keine Arbeit mehr – keine Pause dort, nach seinem
        // letzten Commit und nach dem Ende; die Schuld zahlt der nächste Lauf derselben Drossel.
        ThreeProjects();
        var (throttle, waited) = Hungry();
        var events = new List<(CatalogSweepProgress? Progress, TimeSpan? Pause)>();

        var r = Run([Alpha, Beta, Gamma], p => events.Add((p, null)), throttle: throttle, wait: (pause, _) =>
        {
            events.Add((null, pause));
            waited(pause);
            return true;
        });

        Assert.Equal(3, r.Projects);
        var lastWait = events.FindLastIndex(e => e.Pause is not null);
        // die Meldung nach der letzten Datei des letzten Projekts: Done = 2, alle Bytes des Durchgangs verarbeitet
        var afterLastFile = events.FindIndex(e => e.Progress is { Done: 2 } p && p.BytesDone == events[^1].Progress!.BytesDone);
        Assert.True(afterLastFile > 0, "keine Meldung nach der letzten Datei");
        Assert.True(lastWait < afterLastFile, $"Pause nach der letzten Datei (Pause bei {lastWait}, Datei bei {afterLastFile})");
        Assert.Equal(3, events[^1].Progress!.Done);
        // vor der ersten Datei des letzten Projekts wird weiter gedrosselt (die Schuld aus Alpha und Beta)
        Assert.Contains(events.Take(afterLastFile), e => e.Pause is not null);
        // und zwischen zwei Projekten: nach Alpha und nach Beta je eine Pause
        var afterAlpha = events.FindIndex(e => e.Progress is { Done: 1 });
        Assert.NotNull(events[afterAlpha + 1].Pause);

        // ein einzelnes Projekt: nur vor seiner ersten Datei
        using var store = SecondStore("katalog-eins");
        var (single, singleWaited) = Hungry();
        var waits = 0;
        Run([Alpha], store: store, throttle: single, wait: (pause, _) =>
        {
            waits++;
            singleWaited(pause);
            return true;
        });
        Assert.Equal(1, waits);
    }

    [Fact]
    public void Run_fehlendes_oder_verschwundenes_Projekt_zaehlt_als_fertig()
    {
        // ein Projekt ohne Ordner (nur aus der Liste der Zentrale bekannt) und eines, das zwischen Candidates
        // und Run verschwand, zählen als fertig – der Lesestand bleibt nie bei „3 von 4“ stehen.
        ThreeProjects();
        var dirs = ArtifactCatalogSweep.Order(ArtifactCatalogSweep.Candidates(Projects, [Ablage], ["C--Weg"]));
        Assert.Equal(4, dirs.Count);
        Directory.Delete(Claude(Beta), recursive: true);
        var reports = new List<CatalogSweepProgress>();

        var r = Run(dirs, reports.Add);

        Assert.Equal(new CatalogSweepSummary(4, 2, 2, r.Bytes, TimeSpan.Zero, false), r);
        Assert.Equal(new CatalogSweepProgress(4, 4, 100, 2, r.Bytes), reports[^1]);
        Assert.All(reports, p => Assert.Equal(4, p.Total));
        Assert.Empty(Keys(Beta));
    }

    [Fact]
    public void Scope_kopiert_die_Listen()
    {
        // CatalogScope ist unveränderlich – auch wenn der Aufrufer seine Liste danach ändert (UI-Thread) und der
        // Thread des Verzeichnisses sie liest; ebenso nach „with“.
        var dirs = new List<string> { Alpha };
        var known = new List<string> { "C--Bekannt" };
        var scope = new CatalogScope(dirs, false, known);
        var hash = scope.GetHashCode();
        dirs.Add(Beta);
        known.Add("C--Neu");
        Assert.Equal([Alpha], scope.ProjectDirs);
        Assert.Equal(["C--Bekannt"], scope.Known);
        Assert.Equal(new CatalogScope([Alpha], false, []), scope);
        Assert.Equal(hash, scope.GetHashCode());
        Assert.False(scope.ProjectDirs is List<string>);   // keine veränderliche Liste nach außen

        var copy = scope with { ProjectDirs = dirs, Known = known };
        dirs.Add(Gamma);
        known.Clear();
        Assert.Equal([Alpha, Beta], copy.ProjectDirs);
        Assert.Equal(["C--Bekannt", "C--Neu"], copy.Known);
        Assert.Throws<ArgumentNullException>(() => scope with { ProjectDirs = null! });
        Assert.Throws<ArgumentNullException>(() => scope with { Known = null! });
    }

    // ------------------------------------------------------------------ Umfang und Name des Projekts

    [Fact]
    public void Scope_gleich_nach_Inhalt_ohne_Bekannte()
    {
        var a = new CatalogScope([Alpha, Beta], false, ["x"]);
        var b = new CatalogScope(["c--beta", "C--ALPHA"], false, ["y", "z"]);   // andere Listen, andere Reihenfolge, Groß/Klein
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, a with { AllProjects = true });
        Assert.NotEqual(a, new CatalogScope([Alpha], false, ["x"]));
        Assert.Equal(new CatalogScope([Alpha, "c--alpha"], false, []), new CatalogScope([Alpha], false, []));   // Doppel zählen nicht
        Assert.Equal([Beta, Alpha], new CatalogScope([Beta, Alpha], false, []).ProjectDirs);   // die Reihenfolge bleibt erhalten

        Assert.True(CatalogScope.None.IsEmpty);
        Assert.Equal(CatalogScope.None, new CatalogScope([], false, ["x"]));
        Assert.False(new CatalogScope([], true, []).IsEmpty);
        Assert.False(a.IsEmpty);
        Assert.Throws<ArgumentNullException>(() => new CatalogScope(null!, false, []));
        Assert.Throws<ArgumentNullException>(() => new CatalogScope([], false, null!));
        // nichts aus Claudes Daten im Text (Projektordner tragen den Arbeitsordner)
        Assert.DoesNotContain(Alpha, a.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Quelle_ohne_Durchgang_ist_der_Standard()
    {
        IArtifactCatalogSource source = new OnlyProject();
        Assert.Null(source.Sweep);
    }

    private sealed class OnlyProject : IArtifactCatalogSource
    {
        public string? ProjectDir => Alpha;
        public IReadOnlyList<Agents.LiveCatalogRef> TakeRefs() => [];
    }

    [Theory]
    [InlineData("C--Projekt", true)]
    [InlineData("F--Meine-Projekte-Mein-Projekt", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData(@"a\b", false)]
    [InlineData("a/b", false)]
    [InlineData("C:x", false)]
    [InlineData(" x", false)]
    [InlineData("x ", false)]
    [InlineData("x.", false)]
    public void IsProjectName_gleiche_Regel_wie_bisher(string? name, bool valid)
    {
        Assert.Equal(valid, ArtifactCatalogScanner.IsProjectName(name));
        Assert.False(ArtifactCatalogScanner.IsProjectName(new string('a', 256)));
        Assert.True(ArtifactCatalogScanner.IsProjectName(new string('a', 255)));
    }
}
