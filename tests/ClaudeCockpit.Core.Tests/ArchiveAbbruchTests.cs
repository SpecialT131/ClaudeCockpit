// ArchiveAbbruchTests.cs – Abbruch mitten im Index einer Sitzung
// Stand: 2026-11-13
using System.Diagnostics;
using System.Text;
using ClaudeCockpit.Core.Archive;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveAbbruchTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    [Fact]
    public void Abbruch_mitten_in_der_Sitzung_rollt_sie_ganz_zurueck_und_der_naechste_Lauf_fuehrt_nach()
    {
        using var bed = new IndexBed();
        const string p = ArchiveTree.Project;
        bed.Tree.WriteBeside("s0.jsonl", ArchiveTree.User("Nullwort in der anderen Sitzung", "2026-11-01T08:00:00Z") + "\n");
        bed.Tree.Main([ArchiveTree.User("Hauptwort zum Auftakt", "2026-11-02T09:00:00Z"), .. Lines(40, 20_000, "Hauptzeile")]);
        bed.Tree.Agent("a1", """{"agentType":"helfer"}""", [ArchiveTree.User("Agentwort im Auftrag", "2026-11-02T09:01:00Z"), .. Lines(10, 20_000, "Agentzeile")]);
        bed.Tree.Write(@"tool-results\rtq1.txt", "Ausgabewort " + Words(50_000));
        bed.FillFiles();
        bed.Index.Update([$@"{p}\s0.jsonl"], CancellationToken.None);
        var before = (long)bed.Scalar("SELECT count(*) FROM ev;")!;
        var session = bed.Tree.Source.Files($@"{p}\{ArchiveTree.Session}").ToList();
        using var cts = new CancellationTokenSource();
        var reports = 0;

        Assert.ThrowsAny<OperationCanceledException>(() =>
            bed.Index.Update(session, cts.Token, new Progress(_ =>
            {
                if (++reports == 1) cts.Cancel();   // nach der ersten gelesenen Datei, mitten in der Transaktion
            })));

        // Nie eine halbe Sitzung: weder Zeilen noch Katalog, Agenten, Lesestand oder Verweise.
        Assert.Equal(before, bed.Scalar("SELECT count(*) FROM ev;"));
        Assert.Equal(0L, bed.Scalar($"SELECT count(*) FROM ev WHERE agent LIKE '{ArchiveTree.Session}/%';"));
        Assert.Equal(0L, bed.Scalar($"SELECT count(*) FROM sessions WHERE id = '{ArchiveTree.Session}';"));
        Assert.Equal(0L, bed.Scalar($"SELECT count(*) FROM agents WHERE session = '{ArchiveTree.Session}';"));
        Assert.Equal(0L, bed.Scalar($"SELECT count(*) FROM indexed WHERE file LIKE '%{ArchiveTree.Session}%';"));
        Assert.Equal(0L, bed.Scalar("SELECT count(*) FROM outputs;"));
        AssertHeil(bed);
        Assert.Empty(bed.Keys("Hauptwort"));
        Assert.Single(bed.Keys("Nullwort"));
        Assert.Contains(bed.Tree.MainRel, bed.Index.Unindexed());   // bleibt offen

        bed.Index.Update(session, CancellationToken.None);

        Assert.Single(bed.Keys("Hauptwort"));
        Assert.Single(bed.Keys("Hauptzeile40"));
        Assert.Single(bed.Keys("Agentzeile10"));
        Assert.NotEmpty(bed.Keys("Ausgabewort"));
        Assert.Equal(before + 1 + 40 + 1 + 10 + 1, bed.Scalar("SELECT count(*) FROM ev;"));
        Assert.Empty(bed.Index.Unindexed());
        Assert.Equal(1, bed.Index.Completeness);
        AssertHeil(bed);
    }

    // Eine laufende Anweisung bricht der Abbruch über sqlite3_interrupt ab (Prüfen je Zeile allein ließe sie zu Ende laufen).
    [Fact]
    public void Abbruch_bricht_die_laufende_Schreib_Anweisung_ab()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(ArchiveTree.User("Kleinwort zuerst", "2026-11-02T09:00:00Z"),
            ArchiveTree.Text("Riesenwort " + Words(6_000_000), "2026-11-02T09:01:00Z"));
        bed.FillFiles();
        using var cts = new CancellationTokenSource();
        var started = false;
        var finished = false;
        var inBig = false;
        var ranWhenCancelled = false;
        var handle = bed.Store.Connection.Handle!;
        // Der Abbruch geschieht nur über das Token (cts.Cancel → die Registrierung in ArchiveIndex.Interruptible →
        // sqlite3_interrupt, der Weg des Betriebs), aber erst, wenn die Anweisung nachweislich läuft: Der Fortschritts-
        // Rückruf von SQLite (alle 1 VM-Befehle) wird nur aus einer laufenden Anweisung aufgerufen, auf deren Thread; sein
        // erster Aufruf während der großen Zeile bricht das Token ab. Kein Thread, kein Schlafen, kein Wettlauf.
        // Die Gegenprobe (Registrierung in Interruptible entfernt) macht den Test rot.
        SQLitePCL.delegate_progress progress = _ =>
        {
            if (inBig && !ranWhenCancelled)
            {
                ranWhenCancelled = true;
                cts.Cancel();
            }
            return 0;   // weiterlaufen
        };
        bed.Index.TextInsertHook = (length, done) =>
        {
            if (length < 1_000_000) return;
            if (done) finished = true;
            else { started = true; inBig = true; }
        };

        try
        {
            SQLitePCL.raw.sqlite3_progress_handler(handle, 1, progress, null);
            Assert.ThrowsAny<OperationCanceledException>(() => bed.Index.Update(bed.Tree.Source.Files("").ToList(), cts.Token));
        }
        finally
        {
            SQLitePCL.raw.sqlite3_progress_handler(handle, 0, null, null);
            GC.KeepAlive(progress);
        }

        Assert.True(ranWhenCancelled, "Anweisung lief nie");
        Assert.True(started);
        Assert.False(finished);   // die Anweisung für die große Zeile kam nicht zu Ende
        Assert.Equal(0L, bed.Scalar("SELECT count(*) FROM ev;"));
        Assert.Equal(0L, bed.Scalar("SELECT count(*) FROM sessions;"));
        AssertHeil(bed);
        bed.Index.TextInsertHook = null;
        bed.Index.Update([bed.Tree.MainRel], CancellationToken.None);   // Verbindung benutzbar, der nächste Lauf führt nach
        Assert.Single(bed.Keys("Riesenwort"));
        AssertHeil(bed);
    }

    // Stop mitten im Index einer großen Sitzung endet schnell; der nächste Start führt nach.
    [Fact]
    public void Stop_mitten_im_Index_endet_schnell_und_der_naechste_Start_fuehrt_nach()
    {
        using var bed = new WorkerBed();
        var main = Path.Combine(bed.Projects, "C--P", "gross.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(main)!);
        File.WriteAllText(main, string.Join("\n", [ArchiveTree.User("Grosser Auftakt", "2026-11-02T09:00:00Z"),
            .. Lines(250, 63_000, "Abschnitt"), ArchiveTree.Text("Grossfisch am Ende", "2026-11-02T10:00:00Z")]) + "\n");
        Stopwatch? sinceStop = null;
        Thread? stopper = null;
        bed.Worker.ProgressHook = p =>
        {
            if (p.Phase != ArchiveIndex.IndexPhase || stopper is not null) return;
            // Eigener Thread statt Thread-Pool: keine Wartezeit auf den Pool unter Last.
            stopper = new Thread(() =>
            {
                Thread.Sleep(300);
                sinceStop = Stopwatch.StartNew();
                bed.Worker.Stop();
            }) { IsBackground = true, Name = "Stop-Test" };
            stopper.Start();
        };
        bed.Start();

        bed.Worker.RequestSync();

        Assert.True(bed.Thread!.Join(Patience), "Run endet nicht");
        Assert.NotNull(sinceStop);
        var elapsed = sinceStop!.Elapsed;
        Assert.True(elapsed <= TimeSpan.FromSeconds(1), $"Run endete {elapsed.TotalMilliseconds:0} ms nach Stop | {string.Join(" | ", bed.Log)}");
        Assert.DoesNotContain(bed.Log, l => l.Contains("gescheitert", StringComparison.Ordinal)
                                            || l.Contains("angehalten", StringComparison.Ordinal)
                                            || l.Contains("nicht nachgeführt", StringComparison.Ordinal));
        Assert.Contains(bed.Log, l => l.Contains("Index beim Beenden unterbrochen", StringComparison.Ordinal));
        using (var store = ArchiveStore.Open(bed.Folder))
        {
            Assert.Equal(0L, Scalar(store.Connection, "SELECT count(*) FROM sessions WHERE id = 'gross';"));   // keine halbe Sitzung
            Assert.Equal(0L, Scalar(store.Connection, "SELECT count(*) FROM ev WHERE agent LIKE 'gross/%';"));
            AssertHeil(store.Connection);
        }

        using var again = bed.Reuse(bed.Config);
        again.Start();
        again.TickUntil(() => again.Hits("Grossfisch") == 1);
        Assert.Equal(1, again.Hits("Abschnitt250"));
        Assert.Equal(1, again.Worker.Status.Completeness);
    }

    // Neuaufbau, Abbruch mitten im ersten Stapel → der Stapel rollt ganz zurück, der Index ist heil,
    // keine halbe Sitzung; ein neuer Lauf (Update) führt alles nach, ebenso ein erneuter Neuaufbau.
    [Fact]
    public void Abbruch_mitten_im_Neuaufbau_laesst_den_Index_heil_und_der_naechste_Lauf_fuehrt_nach()
    {
        using var bed = new IndexBed();
        bed.Tree.Main([ArchiveTree.User("Hauptwort zum Auftakt", "2026-11-02T09:00:00Z"), .. Lines(40, 20_000, "Hauptzeile")]);
        bed.Tree.Agent("a1", """{"agentType":"helfer"}""", [ArchiveTree.User("Agentwort im Auftrag", "2026-11-02T09:01:00Z"), .. Lines(10, 20_000, "Agentzeile")]);
        bed.Tree.Write(@"tool-results\rtq1.txt", "Ausgabewort " + Words(50_000));
        bed.FillFiles();
        bed.UpdateAll();
        var full = (long)bed.Scalar("SELECT count(*) FROM ev;")!;
        Assert.Equal(1, bed.Index.Completeness);
        using var cts = new CancellationTokenSource();
        var reports = 0;

        Assert.ThrowsAny<OperationCanceledException>(() =>
            bed.Index.Rebuild(cts.Token, new Progress(_ =>
            {
                if (++reports == 1) cts.Cancel();   // nach der ersten Datei der (einzigen) Sitzung, mitten im Stapel
            })));

        // Der erste Schritt (alles löschen) ist bestätigt, der Stapel mit allen Sitzungen ganz zurückgerollt.
        Assert.Equal(0L, bed.Scalar("SELECT count(*) FROM ev;"));
        Assert.Equal(0L, bed.Scalar("SELECT count(*) FROM sessions;"));
        Assert.Equal(0L, bed.Scalar("SELECT count(*) FROM agents;"));
        Assert.Equal(0L, bed.Scalar("SELECT count(*) FROM indexed;"));
        Assert.Equal(0L, bed.Scalar("SELECT count(*) FROM outputs;"));
        AssertHeil(bed);
        Assert.True(bed.Index.Completeness < 1);
        Assert.Contains(bed.Tree.MainRel, bed.Index.Unindexed());
        Assert.Empty(bed.Keys("Hauptwort"));

        bed.Index.Update(bed.Tree.Source.Files("").ToList(), CancellationToken.None);   // der nächste Lauf

        Assert.Equal(full, bed.Scalar("SELECT count(*) FROM ev;"));
        Assert.Equal(1, bed.Index.Completeness);
        Assert.Empty(bed.Index.Unindexed());
        AssertHeil(bed);

        bed.Index.Rebuild(CancellationToken.None);   // und ein erneuter Neuaufbau

        Assert.Equal(full, bed.Scalar("SELECT count(*) FROM ev;"));
        Assert.Single(bed.Keys("Agentzeile10"));
        Assert.Equal(1, bed.Index.Completeness);
        AssertHeil(bed);
    }

    // Abbruch des Aufrufers mitten im Index eines gepackten Archivs → Archiv verworfen (frei, Index heil, keine
    // halbe Sitzung); das nächste Öffnen baut ihn vollständig auf.
    [Fact]
    public async Task Abbruch_mitten_im_Index_eines_gepackten_Archivs_laesst_ihn_heil_und_das_naechste_Oeffnen_baut_neu()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch", old: true);
        var stamp = WorkerBed.OldDay.ToString("yyyy-MM-dd") + "T12:00:00Z";
        var agent = Path.Combine(bed.Projects, "C--P", "s1", "subagents", "agent-a1.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(agent)!);
        File.WriteAllText(agent, ArchiveTree.User("Agentfisch im Auftrag", stamp) + "\n");
        File.WriteAllText(Path.ChangeExtension(agent, ".meta.json"), """{"agentType":"helfer"}""");
        File.SetLastWriteTimeUtc(agent, DateTime.UtcNow.AddDays(-2));
        bed.Start();
        bed.TickUntil(() => bed.Hits("Erstfisch") == 1 && bed.Hits("Agentfisch") == 1 && bed.Worker.Status.Completeness >= 1);
        var zip = Assert.Single(await bed.Worker.PackAsync(WorkerBed.OldDay, WorkerBed.OldDay)).ZipPath;
        using var cancel = new CancellationTokenSource();
        var fired = false;
        bed.Worker.ProgressHook = p =>
        {
            if (p.Phase != ArchiveStatus.PackedIndexPhase || fired) return;
            fired = true;
            cancel.Cancel();   // nach der ersten Datei, mitten in der Transaktion der Sitzung
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => bed.Worker.OpenPackedAsync(zip, cancel.Token));

        bed.Worker.ProgressHook = null;
        Assert.True(fired);
        var dbPath = zip + PackedArchive.IndexSuffix;
        Assert.True(File.Exists(dbPath));
        using (var db = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            db.Open();
            AssertHeil(db);
            Assert.Equal(0L, Scalar(db, "SELECT count(*) FROM sessions;"));   // keine halbe Sitzung
            Assert.Equal(0L, Scalar(db, "SELECT count(*) FROM ev;"));
        }

        using var packed = await bed.Worker.OpenPackedAsync(zip);   // das nächste Öffnen baut vollständig auf
        Assert.Equal(1, packed.Index.Completeness);
        Assert.Single(packed.Index.Search(ArchiveQuery.Parse("Erstfisch"), new ArchiveFilter(null, null, null), null).Hits);
        Assert.Single(packed.Index.Search(ArchiveQuery.Parse("Agentfisch"), new ArchiveFilter(null, null, null), null).Hits);
    }

    // ── Hilfen ──────────────────────────────────────────────────────────────────────────────────────────────

    private static void AssertHeil(IndexBed bed) => AssertHeil(bed.Store.Connection);

    private static void AssertHeil(SqliteConnection db)
    {
        Assert.Equal("ok", Scalar(db, "PRAGMA integrity_check;"));
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO fts(fts, rank) VALUES('integrity-check', 0);";
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    // Zeilen „‹wort›‹n› …“ mit festen Zufallswörtern (wie die große Quelle des Rauchtests), je etwa chars Zeichen.
    private static IEnumerable<string> Lines(int count, int chars, string word)
    {
        var body = Words(chars);
        for (var i = 1; i <= count; i++) yield return ArchiveTree.Text($"{word}{i} {body}", "2026-11-02T09:30:00Z");
    }

    private static string Words(int chars)
    {
        var rand = new Random(4711);
        var vocab = Enumerable.Range(0, 400)
            .Select(_ => new string(Enumerable.Range(0, 6 + rand.Next(5)).Select(_ => (char)('a' + rand.Next(26))).ToArray()))
            .ToArray();
        var sb = new StringBuilder(chars + 16);
        while (sb.Length < chars) sb.Append(vocab[rand.Next(vocab.Length)]).Append(' ');
        return sb.ToString();
    }

    private sealed class Progress(Action<ArchiveProgress> report) : IProgress<ArchiveProgress>
    {
        public void Report(ArchiveProgress value) => report(value);
    }
}
