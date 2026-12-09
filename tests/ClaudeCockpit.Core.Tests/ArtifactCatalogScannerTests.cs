// ArtifactCatalogScannerTests.cs – Projekt nachführen aus Claudes Protokollen und den Kopien des Archivs
// Stand: 2026-12-03
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactCatalogScannerTests : IDisposable
{
    private const string Proj = "C--Projekt";
    private const string Other = "C--Anderes";
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly DateTime Now = DateTime.UtcNow;

    private readonly TempDir _tmp = new();
    private readonly ArtifactCatalogStore _store;
    private readonly List<string> _junctions = [];

    public ArtifactCatalogScannerTests() =>
        _store = ArtifactCatalogStore.Open(ArtifactCatalogPaths.ForTesting(_tmp.Combine("katalog")), out _);

    public void Dispose()
    {
        _store.Dispose();
        // Ein Ordner mit einer Junction lässt sich nicht rekursiv löschen (FolderWalkTests); die Junction selbst schon.
        foreach (var junction in _junctions)
        {
            try { Directory.Delete(junction); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        _tmp.Dispose();
    }

    /// <summary>Junction über <c>mklink /J</c> (braucht keine Rechte, Muster aus FolderWalkTests).</summary>
    private void Junction(string link, string target)
    {
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        _junctions.Add(link);
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var arg in new[] { "/c", "mklink", "/J", link, target }) psi.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(psi)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0 && Directory.Exists(link), $"Junction nicht angelegt (Exit {process.ExitCode}).");
        Assert.True(new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint));
    }

    private string Projects => _tmp.Combine("claude", "projects");
    private string Ablage => _tmp.Combine("ablage");
    private string Claude(params string[] parts) => Path.Combine([Projects, .. parts]);
    private string Copy(params string[] parts) => Path.Combine([Ablage, "sessions", .. parts]);
    private string Zip(string name) => Path.Combine(Ablage, "gepackt", name);

    private static string ClaudeKey(string rel) => "claude:" + rel;

    private static string Link(string art) => "https://claude.ai/artifact/" + art;

    private static string Json(object o) => JsonSerializer.Serialize(o);

    /// <summary>publish eines neuen Artefakts: tool_use und tool_result mit toolUseResult (zwei Zeilen, ohne „\n“ am Ende).</summary>
    private static string Publish(string toolId, string art, string session = "S1", string time = "2026-11-19T10:00:00.000Z") =>
        Use(toolId, art, session, time) + "\n" + Result(toolId, art, session, time);

    private static string Use(string toolId, string art, string session = "S1", string time = "2026-11-19T10:00:00.000Z") =>
        Json(new
        {
            type = "assistant", sessionId = session, cwd = @"C:\Projekt", timestamp = time,
            message = new { role = "assistant", content = new object[] { new { type = "tool_use", id = toolId, name = "Artifact", input = new { file_path = @"C:\x\" + art + ".html" } } } },
        });

    private static string Result(string toolId, string art, string session = "S1", string time = "2026-11-19T10:00:00.000Z") =>
        Json(new
        {
            type = "user", sessionId = session, cwd = @"C:\Projekt", timestamp = time,
            message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = toolId, content = $"Published C:\\x\\{art}.html at {Link(art)} (Version 1, version id x)" } } },
            toolUseResult = new { url = Link(art), path = @"C:\x\" + art + ".html", artifact_id = art, title = "Titel " + art, updated = false, seq = 1 },
        });

    private static string Prompt(string text, string session = "S1", string time = "2026-11-19T09:59:00.000Z") =>
        Json(new { type = "user", sessionId = session, cwd = @"C:\Projekt", timestamp = time, message = new { role = "user", content = text } });

    private static void Write(string path, params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\n", lines) + "\n", Utf8);
    }

    private static long Bytes(string s) => Utf8.GetByteCount(s);

    private CatalogScanSummary Scan(string project = Proj, string[]? archives = null, Action<CatalogProgress>? progress = null,
        CancellationToken ct = default, TimeSpan? every = null, Action<string>? zipOpened = null, Func<string, Stream, Stream>? wrap = null) =>
        ArtifactCatalogScanner.ScanProject(_store, Projects, project, archives ?? [Ablage], progress ?? (_ => { }), ct, every,
            new ArtifactCatalogScanner.ScanProbe { ZipOpened = zipOpened, Wrap = wrap });

    private string MarkKey(string zip) => "zip:" + zip + @"|C--Projekt\";

    /// <summary>Macht einen Eintrag unlesbar: Verfahren 99 im lokalen und im zentralen Kopf (ZipArchive lehnt es beim Öffnen
    /// mit InvalidDataException ab, ZipSource meldet ArchiveEntryDamagedException); Länge und Liste bleiben. Auch für
    /// StatsScannerTests (derselbe Weg über TranscriptFileScan).</summary>
    internal static void Damage(string zipPath, string entry)
    {
        var bytes = File.ReadAllBytes(zipPath);
        var name = Utf8.GetBytes(entry);
        var patched = 0;
        for (var i = 0; i + 46 < bytes.Length; i++)
        {
            if (bytes[i] != 0x50 || bytes[i + 1] != 0x4B) continue;
            int methodAt, lengthAt, nameAt;
            if (bytes[i + 2] == 3 && bytes[i + 3] == 4) (methodAt, lengthAt, nameAt) = (i + 8, i + 26, i + 30);         // lokaler Kopf
            else if (bytes[i + 2] == 1 && bytes[i + 3] == 2) (methodAt, lengthAt, nameAt) = (i + 10, i + 28, i + 46);   // zentraler Kopf
            else continue;
            var nameLength = bytes[lengthAt] | (bytes[lengthAt + 1] << 8);
            if (nameLength != name.Length || nameAt + nameLength > bytes.Length || !bytes.AsSpan(nameAt, nameLength).SequenceEqual(name)) continue;
            bytes[methodAt] = 99;
            bytes[methodAt + 1] = 0;
            patched++;
        }
        Assert.Equal(2, patched);
        File.WriteAllBytes(zipPath, bytes);
    }

    /// <summary>Bricht ab, sobald mehr als <paramref name="limit"/> Bytes gelesen sind (Abbruch mitten in einer Datei).</summary>
    private sealed class CancelAfter(Stream inner, long limit, CancellationTokenSource cts) : Stream
    {
        private long _read;
        public override bool CanRead => true;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            _read += n;
            if (_read > limit) cts.Cancel();
            return n;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    private static string Filler(int i) =>
        Json(new { type = "assistant", sessionId = "S_alt", timestamp = "2026-11-19T10:00:00.000Z", message = new { role = "assistant", content = new object[] { new { type = "text", text = "Zeile " + i + new string('x', 150) } } } });

    private HashSet<string> Keys(string project = Proj) => _store.Project(project).Select(e => e.Key).ToHashSet();

    private List<string?> Column(string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _store.DatabasePath, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<string?>();
        while (r.Read()) list.Add(r.IsDBNull(0) ? null : Convert.ToString(r.GetValue(0), System.Globalization.CultureInfo.InvariantCulture));
        return list;
    }

    private static void MakeZip(string path, params (string Entry, string Content)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, content) in entries)
        {
            using var s = z.CreateEntry(entry, CompressionLevel.Optimal).Open();
            s.Write(Utf8.GetBytes(content));
        }
    }

    [Fact]
    public void Liest_Haupt_und_Agentenprotokolle()
    {
        Write(Claude(Proj, "S1.jsonl"), Prompt("Hallo Haupt"), Publish("t1", "ArtMain"));
        Write(Claude(Proj, "S1", "subagents", "agent-a1.jsonl"), Prompt("Auftrag an den Agenten"), Publish("t2", "ArtAgent"));
        Write(Claude(Proj, "S1", "subagents", "workflows", "wf_x", "agent-a2.jsonl"), Publish("t3", "ArtWorkflow"));
        // Sitzung nur mit Agentenprotokoll (kein Hauptprotokoll bei Claude): Bezüge ja, Fakten nein
        Write(Claude(Proj, "S5", "subagents", "agent-q.jsonl"), Prompt("Auftrag ohne Haupt", "S5"), Publish("t5", "ArtWaise", "S5"));

        var r = Scan();

        Assert.Equal(4, r.Files);
        Assert.Equal(4, r.NewRefs);
        Assert.False(r.Cancelled);
        Assert.Equal(new HashSet<string> { "ArtMain", "ArtAgent", "ArtWorkflow", "ArtWaise" }, Keys());
        Assert.Equal(["a1", "a2", "q", null], Column("SELECT agent FROM refs ORDER BY agent IS NULL, agent;"));
        // Titel des Gesprächs aus dem Hauptprotokoll; der Auftrag an einen Agenten wird nie zum Titel
        Assert.Equal(["S1"], Column("SELECT id FROM sessions;"));
        Assert.Equal(["Hallo Haupt"], Column("SELECT first_prompt FROM sessions;"));
        Assert.Equal("Hallo Haupt", _store.Project(Proj).Single(e => e.Key == "ArtAgent").SessionTitle);
        Assert.Null(_store.Project(Proj).Single(e => e.Key == "ArtWaise").SessionTitle);
        Assert.NotNull(_store.FileState(ClaudeKey(@"C--Projekt\S1.jsonl")));
        Assert.NotNull(_store.FileState(ClaudeKey(@"C--Projekt\S1\subagents\workflows\wf_x\agent-a2.jsonl")));
    }

    private static string ReadLines(string toolId, string art, string title, string session = "S1") =>
        Json(new
        {
            type = "assistant", sessionId = session, cwd = @"C:\Projekt", timestamp = "2026-11-19T10:00:00.000Z",
            message = new { role = "assistant", content = new object[] { new { type = "tool_use", id = toolId, name = "Artifact", input = new { action = "read", url = Link(art) } } } },
        }) + "\n" + Json(new
        {
            type = "user", sessionId = session, cwd = @"C:\Projekt", timestamp = "2026-11-19T10:00:01.000Z",
            message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = toolId, content = "Read project/Main.html" } } },
            toolUseResult = new { file_read = new { url = Link(art), title, size_bytes = 1, foreign = true } },
        });

    private static void Exec(string dbPath, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static object? Value(string dbPath, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    /// <summary>Ein Protokoll mit einem read und file_read.title
    /// wird gelesen; ein Verzeichnis der Fassung 1 (älteres Cockpit, Eintrag ohne Titel) stuft beim Öffnen hoch und vergisst den
    /// Lesestand; das Neulesen trägt den Titel am bekannten Eintrag nach, ohne einen neuen Bezug zu zählen.</summary>
    [Fact]
    public void Gelesener_Titel_kommt_nach_dem_Hochstufen_ueber_den_Scan_an_den_Eintrag()
    {
        Write(Claude(Proj, "S1.jsonl"), Prompt("Hallo"), ReadLines("t1", "ArtGeteilt", "Quartalsbericht Q3"));
        var dir = ArtifactCatalogPaths.ForTesting(_tmp.Combine("katalog-hoch"));
        string path;
        using (var first = ArtifactCatalogStore.Open(dir, out _))
        {
            path = first.DatabasePath;
            Assert.Equal(1, ArtifactCatalogScanner.ScanProject(first, Projects, Proj, [Ablage], _ => { }, default, null,
                new ArtifactCatalogScanner.ScanProbe()).NewRefs);
            Assert.Equal("Quartalsbericht Q3", Assert.Single(first.Project(Proj)).Title);
        }
        // Zustand eines älteren Cockpits: Eintrag ohne Titel, Datei der Fassung 1, Lesestand der Datei bleibt stehen
        Exec(path, "UPDATE artifacts SET title = NULL, title_at = NULL; PRAGMA user_version=1;");
        Assert.Equal(1L, Value(path, "SELECT count(*) FROM files;"));

        using var store = ArtifactCatalogStore.Open(dir, out _);   // Hochstufen vergisst den Lesestand
        Assert.Equal((long)ArtifactCatalogStore.SchemaVersion, Value(path, "PRAGMA user_version;"));
        Assert.Equal(0L, Value(path, "SELECT count(*) FROM files;"));
        Assert.Null(Assert.Single(store.Project(Proj)).Title);

        var again = ArtifactCatalogScanner.ScanProject(store, Projects, Proj, [Ablage], _ => { }, default, null,
            new ArtifactCatalogScanner.ScanProbe());

        Assert.Equal(1, again.Files);
        Assert.Equal(0, again.NewRefs);   // kein neuer Bezug
        Assert.Equal("Quartalsbericht Q3", Assert.Single(store.Project(Proj)).Title);
        Assert.Equal(1L, Value(path, "SELECT count(*) FROM refs;"));

        // Gegenprobe: ohne Hochstufen gilt der Lesestand, der zweite Scan liest nichts und bringt den Titel nicht
        Exec(path, "UPDATE artifacts SET title = NULL, title_at = NULL;");
        var third = ArtifactCatalogScanner.ScanProject(store, Projects, Proj, [Ablage], _ => { }, default, null,
            new ArtifactCatalogScanner.ScanProbe());
        Assert.Equal(0, third.Files);
        Assert.Null(Assert.Single(store.Project(Proj)).Title);
    }

    /// <summary>Claudes Schlussantwort einer Runde (stop_reason end_turn) mit <paramref name="text"/>.</summary>
    private static string AnswerLine(string text, string session = "S1", string time = "2026-11-19T10:05:00.000Z") =>
        Json(new
        {
            type = "assistant", sessionId = session, cwd = @"C:\Projekt", timestamp = time,
            message = new { role = "assistant", stop_reason = "end_turn", content = new object[] { new { type = "text", text } } },
        });

    private CatalogScanSummary ScanWith(ArtifactCatalogStore store) =>
        ArtifactCatalogScanner.ScanProject(store, Projects, Proj, [Ablage], _ => { }, default, null, new ArtifactCatalogScanner.ScanProbe());

    [Fact]
    public void Nennung_kommt_nach_dem_Hochstufen_ueber_den_Scan_genau_einmal()
    {
        Write(Claude(Proj, "S1.jsonl"), Prompt("Hallo"), AnswerLine("Fertig: [Name](" + Link("ArtGenannt") + ")"));
        var dir = ArtifactCatalogPaths.ForTesting(_tmp.Combine("katalog-genannt"));
        string path;
        using (var first = ArtifactCatalogStore.Open(dir, out _))
        {
            path = first.DatabasePath;
            Assert.Equal(1, ScanWith(first).NewRefs);
            var e = Assert.Single(first.Project(Proj));
            Assert.Equal(("Name", ArtifactChange.Mentioned, "S1"), (e.Title, e.LastChange, e.SessionId));
        }
        // so sah eine Datei der Fassung 2 aus, die Nennungen nicht kannte: ohne den Bezug, ohne Titel, mit Lesestand
        Exec(path, "DELETE FROM refs WHERE id LIKE 'mentioned:%'; UPDATE artifacts SET title = NULL, title_at = NULL; PRAGMA user_version=2;");
        Assert.Equal(0L, Value(path, "SELECT count(*) FROM refs;"));
        Assert.Equal(1L, Value(path, "SELECT count(*) FROM files;"));

        using var store = ArtifactCatalogStore.Open(dir, out _);   // Hochstufen auf 3 vergisst den Lesestand
        Assert.Equal(3L, Value(path, "PRAGMA user_version;"));
        Assert.Equal(0L, Value(path, "SELECT count(*) FROM files;"));

        var again = ScanWith(store);
        Assert.Equal(1, again.Files);
        Assert.Equal(1, again.NewRefs);
        var o = Assert.Single(store.Overview().Entries);
        Assert.Equal(1, o.RefCount);
        Assert.Equal("Name", o.Title);
        Assert.Equal(ArtifactChange.Mentioned, o.Refs[0].Change);

        var third = ScanWith(store);   // ohne Änderung: nichts Neues
        Assert.Equal(0, third.NewRefs);
        Assert.Equal(0, third.Files);
        Assert.Equal(1L, Value(path, "SELECT count(*) FROM refs;"));

        // Gegenprobe Neulesen ohne Hochstufen (Lesestand von Hand geleert): dieselbe Kennung, kein zweiter Bezug
        Exec(path, "DELETE FROM files;");
        Assert.Equal(0, ScanWith(store).NewRefs);
        Assert.Equal(1L, Value(path, "SELECT count(*) FROM refs;"));
    }

    /// <summary>Die Schlussantwort nennt ein Artefakt, das ein Agent eine Minute vorher
    /// veröffentlichte – „neu“ bleibt der letzte Bezug (der Scan liest Haupt- und Agentenprotokoll in beliebiger Reihenfolge).
    /// Eine Nennung 11 Minuten nach dem Veröffentlichen ist „von Claude genannt“.</summary>
    [Fact]
    public void Schlussantwort_kurz_nach_Veroeffentlichen_bleibt_neu()
    {
        Write(Claude(Proj, "S1", "subagents", "agent-a1.jsonl"), Prompt("Auftrag"), Publish("t1", "ArtFrisch"));
        Write(Claude(Proj, "S1.jsonl"), Prompt("Hallo"), Publish("t2", "ArtAlt"),
            AnswerLine("Fertig: [hier](" + Link("ArtFrisch") + ")", time: "2026-11-19T10:01:00.000Z"),
            AnswerLine("Später noch einmal " + Link("ArtAlt"), time: "2026-11-19T10:11:00.000Z"));
        Assert.Equal(4, Scan().NewRefs);
        var entries = _store.Project(Proj).ToDictionary(e => e.Key);
        Assert.Equal((ArtifactChange.Created, "Titel ArtFrisch"), (entries["ArtFrisch"].LastChange, entries["ArtFrisch"].Title));
        Assert.Equal(ArtifactChange.Mentioned, entries["ArtAlt"].LastChange);
        var overview = _store.Overview().Entries.ToDictionary(e => e.Key);
        Assert.Equal([ArtifactChange.Created], overview["ArtFrisch"].Refs.Select(r => r.Change));
    }

    [Fact]
    public void Anderes_Projekt_bleibt_draussen()
    {
        Write(Claude(Proj, "S1.jsonl"), Publish("t1", "ArtHier"));
        Write(Claude(Other, "S2.jsonl"), Publish("t2", "ArtDort", "S2"));
        Write(Copy(Other, "S3.jsonl"), Publish("t3", "ArtDortKopie", "S3"));
        MakeZip(Zip("archiv-2026-11-01_2026-11-02.zip"), ("C--Anderes/S4.jsonl", Publish("t4", "ArtDortGepackt", "S4") + "\n"));

        var r = Scan();

        Assert.Equal(1, r.Files);
        Assert.Equal(new HashSet<string> { "ArtHier" }, Keys());
        Assert.Empty(_store.Project(Other));
        Assert.Null(_store.FileState(ClaudeKey(@"C--Anderes\S2.jsonl")));
    }

    [Fact]
    public void Juengste_Sitzung_zuerst()
    {
        foreach (var (id, hours) in new[] { ("S_alt", 3), ("S_neu", 1), ("S_mitte", 2) })
        {
            var path = Claude(Proj, id + ".jsonl");
            Write(path, Publish("t_" + id, "Art" + id.Replace("_", ""), id));
            File.SetLastWriteTimeUtc(path, Now.AddHours(-hours));
        }
        // Agentendatei der ältesten Sitzung ist die jüngste Datei: zählt nicht für die Reihenfolge
        var agent = Claude(Proj, "S_alt", "subagents", "agent-x.jsonl");
        Write(agent, Publish("t_x", "ArtX", "S_alt"));
        File.SetLastWriteTimeUtc(agent, Now);

        var order = new List<string>();
        var keys = new[] { @"C--Projekt\S_neu.jsonl", @"C--Projekt\S_mitte.jsonl", @"C--Projekt\S_alt.jsonl", @"C--Projekt\S_alt\subagents\agent-x.jsonl" };
        var r = Scan(every: TimeSpan.Zero, progress: _ =>
        {
            foreach (var k in keys)
                if (!order.Contains(k) && _store.FileState(ClaudeKey(k)) is not null) order.Add(k);
        });

        Assert.Equal(4, r.Files);
        Assert.Equal(keys, order);
    }

    [Fact]
    public void Wachsende_Datei_liest_nur_Neues()
    {
        var path = Claude(Proj, "S1.jsonl");
        Write(path, Prompt("Hallo"), Publish("t1", "ArtA"));
        var first = new List<CatalogProgress>();
        var r1 = Scan(progress: first.Add);
        Assert.Equal(1, r1.NewRefs);
        Assert.Equal(new FileInfo(path).Length, r1.Bytes);
        Assert.Equal(new CatalogProgress(0, r1.Bytes, 0), first[0]);
        Assert.Equal(r1.Bytes, first[^1].BytesDone);
        Assert.Equal(r1.Bytes, first[^1].BytesTotal);

        // unverändert: nichts zu lesen
        var r2 = Scan();
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), r2);

        // Claude schreibt weiter: ein neuer Aufruf und eine halbe Zeile (das tool_use des nächsten)
        var use = Use("t3", "ArtC");
        var half = use[..40];
        var grown = Publish("t2", "ArtB") + "\n" + half;
        File.AppendAllText(path, grown, Utf8);
        var growth = new List<CatalogProgress>();
        var r3 = Scan(progress: growth.Add);
        Assert.Equal(1, r3.Files);
        Assert.Equal(1, r3.NewRefs);
        Assert.Equal(Bytes(grown), r3.Bytes);
        Assert.Equal(Bytes(grown), growth[0].BytesTotal);   // zu lesen = nur der Zuwachs
        var state = _store.FileState(ClaudeKey(@"C--Projekt\S1.jsonl"))!;
        Assert.Equal(new FileInfo(path).Length - Bytes(half), state.Offset);   // nicht über die halbe Zeile hinaus

        // Claude schreibt die Zeile fertig samt Ergebnis: der Aufruf geht nicht verloren
        var rest = use[40..] + "\n" + Result("t3", "ArtC") + "\n";
        File.AppendAllText(path, rest, Utf8);
        var r4 = Scan();
        Assert.Equal(1, r4.NewRefs);
        Assert.Equal(Bytes(half) + Bytes(rest), r4.Bytes);
        Assert.Equal(new HashSet<string> { "ArtA", "ArtB", "ArtC" }, Keys());
    }

    [Fact]
    public void Geschrumpfte_Datei_von_vorn()
    {
        var path = Claude(Proj, "S1.jsonl");
        Write(path, Publish("t1", "ArtA"), Publish("t2", "ArtB"));
        Assert.Equal(2, Scan().NewRefs);

        // kürzer als beim letzten Lauf: von vorn, ohne doppelte Bezüge
        Write(path, Publish("t1", "ArtA"));
        var shorter = Scan();
        Assert.Equal(0, shorter.NewRefs);
        Assert.Equal(new FileInfo(path).Length, shorter.Bytes);

        // länger, aber mit anderem Anfang: auch von vorn (ab dem alten Stand fände es den neuen Aufruf nicht vollständig)
        Write(path, Prompt("Ganz anders"), Publish("t1", "ArtA"), Publish("t2", "ArtB"), Publish("t3", "ArtC"));
        var changed = Scan();
        Assert.Equal(1, changed.NewRefs);
        Assert.Equal(new FileInfo(path).Length, changed.Bytes);

        Assert.Equal(3, _store.Project(Proj).Count);
        Assert.Equal(["t1", "t2", "t3"], Column("SELECT id FROM refs ORDER BY id;"));
    }

    [Fact]
    public void Archivkopie_nur_ohne_Original()
    {
        Write(Claude(Proj, "S1.jsonl"), Publish("t1", "ArtClaude"));
        Write(Copy(Proj, "S1.jsonl"), Publish("t1b", "ArtKopieS1"));
        Write(Copy(Proj, "S1", "subagents", "agent-x.jsonl"), Publish("t1x", "ArtKopieS1Agent"));
        Write(Copy(Proj, "S2.jsonl"), Publish("t2", "ArtKopieS2", "S2"));
        Write(Copy(Proj, "S2", "subagents", "agent-y.jsonl"), Publish("t2y", "ArtKopieS2Agent", "S2"));
        var second = _tmp.Combine("ablage2");
        Write(Path.Combine(second, "sessions", Proj, "S2.jsonl"), Publish("t2z", "ArtZweiterOrtS2", "S2"));
        Write(Path.Combine(second, "sessions", Proj, "S6.jsonl"), Publish("t6", "ArtZweiterOrtS6", "S6"));
        // ein Ort in Claudes Ordner zählt nicht
        var inClaude = _tmp.Combine("claude", "ablage");
        Write(Path.Combine(inClaude, "sessions", Proj, "S7.jsonl"), Publish("t7", "ArtInClaude", "S7"));

        var r = Scan(archives: [Ablage, second, inClaude]);

        Assert.Equal(new HashSet<string> { "ArtClaude", "ArtKopieS2", "ArtKopieS2Agent", "ArtZweiterOrtS6" }, Keys());
        Assert.Equal(4, r.Files);
        var archiveKey = "archive:" + Ablage + @"|C--Projekt\S2.jsonl";
        Assert.NotNull(_store.FileState(archiveKey));
        Assert.Equal(0, Scan(archives: [Ablage, second, inClaude]).Files);   // zweiter Lauf: alles unverändert
    }

    [Fact]
    public void Gepackte_Sitzung_wird_gelesen()
    {
        Write(Claude(Proj, "S1.jsonl"), Publish("t1", "ArtClaude"));
        var zip = Zip("archiv-2026-11-01_2026-11-02.zip");
        MakeZip(zip,
            ("C--Projekt/S3.jsonl", Prompt("Gepackt", "S3") + "\n" + Publish("t3", "ArtGepackt", "S3") + "\n"),
            ("C--Projekt/S3/subagents/agent-z.jsonl", Publish("t3z", "ArtGepacktAgent", "S3") + "\n"),
            ("C--Projekt/S3.fassung-20261101-101010.jsonl", Publish("t3f", "ArtFassung", "S3") + "\n"),
            ("C--Projekt/S1.jsonl", Publish("t1z", "ArtGepacktS1", "S1") + "\n"),   // bei Claude vorhanden
            ("C--Anderes/S9.jsonl", Publish("t9", "ArtAnderes", "S9") + "\n"));
        var opened = new List<string>();

        var r1 = Scan(zipOpened: opened.Add);

        Assert.Equal(new HashSet<string> { "ArtClaude", "ArtGepackt", "ArtGepacktAgent" }, Keys());
        Assert.Equal(3, r1.Files);
        Assert.NotEmpty(opened);
        Assert.All(opened, p => Assert.Equal(zip, p));
        Assert.NotNull(_store.FileState("zip:" + zip + @"|C--Projekt\S3.jsonl"));
        Assert.Equal("Gepackt", _store.Project(Proj).Single(e => e.Key == "ArtGepackt").SessionTitle);

        // zweiter Lauf: das Zip wird nicht mehr geöffnet und nichts gelesen
        opened.Clear();
        var r2 = Scan(zipOpened: opened.Add);
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), r2);
        Assert.Empty(opened);

        // ein neues Zip kommt dazu: nur dieses wird geöffnet
        var zip2 = Zip("archiv-2026-11-03_2026-11-03.zip");
        MakeZip(zip2, ("C--Projekt/S8.jsonl", Publish("t8", "ArtGepackt2", "S8") + "\n"));
        var r3 = Scan(zipOpened: opened.Add);
        Assert.Equal(1, r3.NewRefs);
        Assert.All(opened, p => Assert.Equal(zip2, p));
    }

    [Fact]
    public void Fassungen_und_halbe_Kopien_zaehlen_nicht()
    {
        Write(Copy(Proj, "S2.jsonl"), Publish("tp", "ArtAktuell", "S2"));
        Write(Copy(Proj, "S2.fassung-20261101-101010.jsonl"), Publish("tq", "ArtFassung", "S2"));
        Write(Copy(Proj, "S2.jsonl.cockpit-part"), Publish("tr", "ArtHalb", "S2"));
        Write(Copy(Proj, "S2", "subagents", "agent-b.jsonl"), Publish("tv", "ArtAgent", "S2"));
        Write(Copy(Proj, "S2", "subagents", "agent-b.fassung-20261101-101010.jsonl"), Publish("tt", "ArtAgentFassung", "S2"));
        Write(Copy(Proj, "S2", "subagents", "agent-b.jsonl.cockpit-part"), Publish("tu", "ArtAgentHalb", "S2"));
        Write(Copy(Proj, "S4.fassung-20261101-101010.jsonl"), Publish("tw", "ArtNurFassung", "S4"));

        var r = Scan();

        Assert.Equal(new HashSet<string> { "ArtAktuell", "ArtAgent" }, Keys());
        Assert.Equal(2, r.Files);
    }

    [Fact]
    public void Stuecke_kommen_vor_dem_Ende()
    {
        var newer = Claude(Proj, "S_neu.jsonl");
        var older = Claude(Proj, "S_alt.jsonl");
        Write(newer, Publish("t1", "ArtNeu", "S_neu"));
        Write(older, Publish("t2", "ArtAlt", "S_alt"));
        File.SetLastWriteTimeUtc(newer, Now.AddMinutes(-1));
        File.SetLastWriteTimeUtc(older, Now.AddHours(-1));
        var seen = new List<(int Entries, bool SecondRead, CatalogProgress P)>();

        var r = Scan(every: TimeSpan.Zero, progress: p =>
        {
            if (p.BytesDone > 0)
                seen.Add((_store.Project(Proj).Count, _store.FileState(ClaudeKey(@"C--Projekt\S_alt.jsonl")) is not null, p));
        });

        Assert.Equal(2, r.NewRefs);
        Assert.Equal(2, seen.Count);
        Assert.Equal(1, seen[0].Entries);   // nach der ersten Datei steht ihr Eintrag schon in der Datei …
        Assert.False(seen[0].SecondRead);   // … bevor die zweite gelesen ist
        Assert.Equal(1, seen[0].P.NewRefs);
        Assert.True(seen[0].P.BytesDone < seen[0].P.BytesTotal);
        Assert.Equal(2, seen[1].Entries);
    }

    [Fact]
    public void Abbruch_behaelt_Geschriebenes()
    {
        var newer = Claude(Proj, "S_neu.jsonl");
        var older = Claude(Proj, "S_alt.jsonl");
        Write(newer, Publish("t1", "ArtNeu", "S_neu"));
        Write(older, Publish("t2", "ArtAlt", "S_alt"));
        File.SetLastWriteTimeUtc(newer, Now.AddMinutes(-1));
        File.SetLastWriteTimeUtc(older, Now.AddHours(-1));
        using var cts = new CancellationTokenSource();

        // Standardtakt (2 s): das Stück der ersten Datei geht erst beim Abbruch in die Datei
        var r = Scan(ct: cts.Token, progress: p =>
        {
            if (p.BytesDone > 0) cts.Cancel();
        });

        Assert.True(r.Cancelled);
        Assert.Equal(1, r.Files);
        Assert.Equal(1, r.NewRefs);
        Assert.Equal(new HashSet<string> { "ArtNeu" }, Keys());
        var state = _store.FileState(ClaudeKey(@"C--Projekt\S_neu.jsonl"))!;
        Assert.Equal(new FileInfo(newer).Length, state.Offset);
        Assert.Null(_store.FileState(ClaudeKey(@"C--Projekt\S_alt.jsonl")));

        // der nächste Lauf liest nur den Rest
        var next = Scan();
        Assert.Equal(1, next.Files);
        Assert.Equal(1, next.NewRefs);
        Assert.False(next.Cancelled);

        // schon vor dem Start abgebrochen: nichts gelesen
        Write(Claude(Proj, "S_spaet.jsonl"), Publish("t3", "ArtSpaet", "S_spaet"));
        using var early = new CancellationTokenSource();
        early.Cancel();
        var none = Scan(ct: early.Token);
        Assert.True(none.Cancelled);
        Assert.Equal(0, none.Files);
    }

    [Fact]
    public void Gesperrter_Pfad_wird_uebersprungen()
    {
        Write(Claude(Proj, "S1.jsonl"), Publish("t1", "ArtGut"));
        Write(Claude(Proj, "bad.name.jsonl"), Publish("t2", "ArtPunkt", "bad.name"));
        Write(Claude(Proj, "bad.name", "subagents", "agent-x.jsonl"), Publish("t3", "ArtPunktAgent", "bad.name"));
        Write(Claude(Proj, "böse", "subagents", "agent-y.jsonl"), Publish("t4", "ArtUmlaut", "böse"));
        Write(Claude(Proj, new string('a', 129) + ".jsonl"), Publish("t5", "ArtLang", "lang"));
        Write(Copy(Proj, "mit leer.jsonl"), Publish("t6", "ArtLeer", "mit leer"));

        var r = Scan();

        Assert.Equal(1, r.Files);
        Assert.Equal(new HashSet<string> { "ArtGut" }, Keys());

        // Projektname, der kein einzelner Ordnername ist
        foreach (var bad in new[] { "", " ", ".", "..", @"C--Projekt\..\C--Anderes", "C--Projekt/x", "C:", "C--Projekt." })
            Assert.Equal(new CatalogScanSummary(0, 0, 0, false), Scan(project: bad));
    }

    [Fact]
    public void Gesperrte_Datei_wird_spaeter_gelesen()
    {
        var locked = Claude(Proj, "S_alt.jsonl");
        Write(Claude(Proj, "S_neu.jsonl"), Publish("t1", "ArtNeu", "S_neu"));
        Write(locked, Publish("t2", "ArtAlt", "S_alt"));

        CatalogScanSummary r;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = Scan();

        Assert.Equal(1, r.Files);
        Assert.False(r.Cancelled);
        Assert.Null(_store.FileState(ClaudeKey(@"C--Projekt\S_alt.jsonl")));
        var next = Scan();
        Assert.Equal(1, next.Files);
        Assert.Equal(1, next.NewRefs);
        Assert.Equal(new HashSet<string> { "ArtNeu", "ArtAlt" }, Keys());
    }

    [Fact]
    public void Fehlende_Ordner_liefern_nichts()
    {
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), Scan());
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false),
            ArtifactCatalogScanner.ScanProject(_store, null!, Proj, [_tmp.Combine("fehlt"), "relativ", ""], _ => { }, CancellationToken.None));
        Write(Copy(Proj, "S2.jsonl"), Publish("t2", "ArtKopie", "S2"));
        // ohne Claudes Ordner: die Kopien zählen trotzdem
        Assert.Equal(1, ArtifactCatalogScanner.ScanProject(_store, "", Proj, [Ablage], _ => { }, CancellationToken.None).NewRefs);
    }

    [Fact]
    public void Archivkopie_nach_Claudes_Aufraeumen_liest_nur_Neues()
    {
        var original = Claude(Proj, "S1.jsonl");
        var start = Prompt("Hallo") + "\n" + Publish("t1", "ArtA") + "\n";
        Directory.CreateDirectory(Path.GetDirectoryName(original)!);
        File.WriteAllText(original, start, Utf8);
        var original2 = Claude(Proj, "S2.jsonl");
        File.WriteAllText(original2, Prompt("Original", "S2") + "\n" + Publish("t3", "ArtC", "S2") + "\n", Utf8);
        Assert.Equal(2, Scan().NewRefs);

        // die Kopie im Archiv ist weiter (Claude schrieb noch, das Archiv kopierte), dann räumt Claude auf:
        // sie erbt den Stand von Claudes Datei und liest nur das Neue
        var tail = Publish("t2", "ArtB") + "\n";
        Directory.CreateDirectory(Path.GetDirectoryName(Copy(Proj, "S1.jsonl"))!);
        File.WriteAllText(Copy(Proj, "S1.jsonl"), start + tail, Utf8);
        // anderer Anfang der Kopie (assistant statt user in den ersten 64 Bytes): kein Erbe, von vorn (t3 entdoppelt, t4 neu)
        var copy2 = Publish("t3", "ArtC", "S2") + "\n" + Publish("t4", "ArtD", "S2") + "\n";
        File.WriteAllText(Copy(Proj, "S2.jsonl"), copy2, Utf8);
        File.Delete(original);
        File.Delete(original2);

        var r = Scan();
        Assert.Equal(2, r.Files);
        Assert.Equal(2, r.NewRefs);
        Assert.Equal(Bytes(tail) + Bytes(copy2), r.Bytes);
        Assert.Equal(new HashSet<string> { "ArtA", "ArtB", "ArtC", "ArtD" }, Keys());
        Assert.Equal(new FileInfo(Copy(Proj, "S1.jsonl")).Length, _store.FileState("archive:" + Ablage + @"|C--Projekt\S1.jsonl")!.Offset);
    }

    [Fact]
    public void Belegtes_Verzeichnis_holt_nach()
    {
        var newer = Claude(Proj, "S_neu.jsonl");
        var older = Claude(Proj, "S_alt.jsonl");
        Write(newer, Publish("t1", "ArtNeu", "S_neu"));
        Write(older, Publish("t2", "ArtAlt", "S_alt"));
        File.SetLastWriteTimeUtc(newer, Now.AddMinutes(-1));
        File.SetLastWriteTimeUtc(older, Now.AddHours(-1));
        using var other = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _store.DatabasePath, Pooling = false }.ToString());
        other.Open();
        using (var hold = other.CreateCommand())
        {
            hold.CommandText = "BEGIN IMMEDIATE;";   // ein anderes Cockpit schreibt gerade
            hold.ExecuteNonQuery();
        }
        var reports = new List<CatalogProgress>();

        var r = Scan(every: TimeSpan.Zero, progress: p =>
        {
            reports.Add(p);
            if (p.BytesDone == 0 || reports.Count(x => x.BytesDone > 0) != 1) return;
            using var release = other.CreateCommand();   // erstes Stück ist gescheitert, jetzt gibt das andere Cockpit frei
            release.CommandText = "ROLLBACK;";
            release.ExecuteNonQuery();
        });

        Assert.Equal(0, reports.First(p => p.BytesDone > 0).NewRefs);   // das erste Stück kam nicht in die Datei …
        Assert.Equal(2, r.NewRefs);                                      // … und ging mit dem zweiten nicht verloren
        Assert.Equal(new HashSet<string> { "ArtNeu", "ArtAlt" }, Keys());
        Assert.NotNull(_store.FileState(ClaudeKey(@"C--Projekt\S_neu.jsonl")));
    }

    [Fact]
    public void Dauerhaft_belegtes_Verzeichnis_meldet_den_Fehler()
    {
        Write(Claude(Proj, "S1.jsonl"), Publish("t1", "ArtA"));
        using var other = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _store.DatabasePath, Pooling = false }.ToString());
        other.Open();
        using (var hold = other.CreateCommand())
        {
            hold.CommandText = "BEGIN IMMEDIATE;";
            hold.ExecuteNonQuery();
        }

        // drei Versuche zu je ≈ 2 s, dann der Fehler (nichts still verloren)
        var e = Assert.Throws<SqliteException>(() => Scan());
        Assert.Equal(5, e.SqliteErrorCode & 0xFF);   // SQLITE_BUSY

        using (var release = other.CreateCommand())
        {
            release.CommandText = "ROLLBACK;";
            release.ExecuteNonQuery();
        }
        Assert.Null(_store.FileState(ClaudeKey(@"C--Projekt\S1.jsonl")));   // Dateistand rückt nur mit einem gelungenen Commit vor
        Assert.Equal(1, Scan().NewRefs);
    }


    [Fact]
    public void Verknuepfungen_unter_Sitzungen_zaehlen_nicht()
    {
        Write(Claude(Proj, "S1.jsonl"), Publish("t1", "ArtGut"));
        // der Ordner subagents selbst ist eine Junction
        Write(_tmp.Combine("fremd1", "agent-x.jsonl"), Publish("tx", "ArtFremd1"));
        Junction(Claude(Proj, "S1", "subagents"), _tmp.Combine("fremd1"));
        // der Sitzungsordner ist eine Junction
        Write(_tmp.Combine("fremd2", "subagents", "agent-y.jsonl"), Publish("ty", "ArtFremd2", "S2"));
        Junction(Claude(Proj, "S2"), _tmp.Combine("fremd2"));
        // eine Junction unter einem echten Ordner subagents
        Write(Claude(Proj, "S3", "subagents", "agent-ok.jsonl"), Publish("tok", "ArtOk", "S3"));
        Write(_tmp.Combine("fremd3", "wf_z", "agent-z.jsonl"), Publish("tz", "ArtFremd3", "S3"));
        Junction(Claude(Proj, "S3", "subagents", "workflows"), _tmp.Combine("fremd3"));
        // im Archiv: Hauptprotokoll ja, subagents als Junction nein
        Write(Copy(Proj, "S4.jsonl"), Publish("t4", "ArtKopie4", "S4"));
        Write(_tmp.Combine("fremd4", "agent-w.jsonl"), Publish("tw", "ArtFremd4", "S4"));
        Junction(Copy(Proj, "S4", "subagents"), _tmp.Combine("fremd4"));
        // die Wurzel ‹projects›\‹projekt› darf eine Verknüpfung sein
        Write(_tmp.Combine("echt", "S9.jsonl"), Publish("t9", "ArtVerlinktesProjekt", "S9"));
        Junction(Claude("C--Verlinkt"), _tmp.Combine("echt"));

        var r = Scan();

        Assert.Equal(new HashSet<string> { "ArtGut", "ArtOk", "ArtKopie4" }, Keys());
        Assert.Equal(3, r.Files);
        Assert.Equal(1, Scan(project: "C--Verlinkt").NewRefs);
    }

    [Fact]
    public void Zip_mit_Grenzdatum_wirft_nicht()
    {
        var now = new DateTime(2026, 11, 19, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc).AddDays(1).Ticks - 1,
            ArtifactCatalogScanner.PeriodEnd("archiv-2026-11-01_2026-11-02.zip", now));
        Assert.NotNull(ArtifactCatalogScanner.PeriodEnd("archiv-2026-11-01_2026-11-20-3.zip", now));   // bis morgen
        foreach (var name in new[]
                 {
                     "archiv-2026-01-01_9999-12-31.zip", "archiv-9999-12-31_9999-12-31.zip", "archiv-2026-11-05_2026-11-01.zip",
                     "archiv-2026-02-30_2026-02-31.zip", "archiv-2026-11-01_2026-11-21.zip", "sicherung.zip",
                 })
            Assert.Null(ArtifactCatalogScanner.PeriodEnd(name, now));
        // kein Überlauf, auch nicht am Ende des Kalenders
        Assert.Equal(DateTime.MaxValue.Ticks, ArtifactCatalogScanner.PeriodEnd("archiv-2026-01-01_9999-12-31.zip", DateTime.MaxValue));
        Assert.NotNull(ArtifactCatalogScanner.PeriodEnd("archiv-0001-01-01_0001-01-01.zip", now));

        // im Lauf: kein Wurf, alle gelesen; ein Grenzdatum zählt als „ohne Zeitraum“ (Änderungszeit des Zips)
        var newer = Claude(Proj, "S_neu.jsonl");
        Write(newer, Publish("tn", "ArtNeu", "S_neu"));
        File.SetLastWriteTimeUtc(newer, Now.AddMinutes(-1));
        var zips = new[]
        {
            ("archiv-2026-01-01_9999-12-31.zip", "S10"), ("archiv-9999-12-31_9999-12-31.zip", "S11"),
            ("archiv-0001-01-01_0001-01-01.zip", "S12"), ("archiv-2026-11-05_2026-11-01.zip", "S13"),
            ("archiv-2026-02-30_2026-02-31.zip", "S14"),
        };
        foreach (var (name, session) in zips)
        {
            MakeZip(Zip(name), ($"C--Projekt/{session}.jsonl", Publish("t" + session, "Art" + session, session) + "\n"));
            File.SetLastWriteTimeUtc(Zip(name), Now.AddHours(-2));
        }
        var order = new List<string>();
        var watched = new[] { ClaudeKey(@"C--Projekt\S_neu.jsonl"), "zip:" + Zip("archiv-2026-01-01_9999-12-31.zip") + @"|C--Projekt\S10.jsonl" };

        var r = Scan(every: TimeSpan.Zero, progress: _ =>
        {
            foreach (var k in watched)
                if (!order.Contains(k) && _store.FileState(k) is not null) order.Add(k);
        });

        Assert.Equal(6, r.NewRefs);
        Assert.Equal(watched, order);   // das Zip „bis 9999“ kommt nicht vor die jüngere Sitzung bei Claude
    }

    [Fact]
    public void Fehlerhafte_Datei_haelt_Zip_Marke_nicht_auf()
    {
        var locked = Claude(Proj, "S_alt.jsonl");
        Write(locked, Publish("t1", "ArtAlt", "S_alt"));
        var zip = Zip("archiv-2026-11-01_2026-11-02.zip");
        MakeZip(zip, ("C--Projekt/S3.jsonl", Publish("t3", "ArtGepackt", "S3") + "\n"));
        var opened = new List<string>();

        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var r1 = Scan(zipOpened: opened.Add);
            Assert.Equal(1, r1.Files);   // nur das Zip; Claudes Datei ist gesperrt
            Assert.NotNull(_store.FileState(MarkKey(zip)));   // die gesperrte Datei hält die Marke des Zips nicht auf

            opened.Clear();
            var r2 = Scan(zipOpened: opened.Add);
            Assert.Empty(opened);   // das Zip wird nicht bei jedem Lauf neu geöffnet
            Assert.Equal(0, r2.Files);
        }
        Assert.Equal(1, Scan().NewRefs);   // frei: Claudes Datei kommt nach
        Assert.Equal(new HashSet<string> { "ArtAlt", "ArtGepackt" }, Keys());
    }

    [Fact]
    public void Beschaedigter_Zip_Eintrag_wird_nicht_neu_entpackt()
    {
        var zip = Zip("archiv-2026-11-01_2026-11-02.zip");
        MakeZip(zip,
            ("C--Projekt/S3.jsonl", Publish("t3", "ArtGut", "S3") + "\n"),
            ("C--Projekt/S4.jsonl", Publish("t4", "ArtKaputt", "S4") + "\n"));
        Damage(zip, "C--Projekt/S4.jsonl");
        var opened = new List<string>();
        var damagedKey = "zip:" + zip + @"|C--Projekt\S4.jsonl";

        var r1 = Scan(zipOpened: opened.Add);
        Assert.Equal(1, r1.Files);
        Assert.False(r1.Cancelled);
        Assert.Equal(new HashSet<string> { "ArtGut" }, Keys());
        Assert.Equal(ArtifactCatalogScanner.DamagedOffset, _store.FileState(damagedKey)!.Offset);   // „versucht“
        Assert.Null(_store.FileState(MarkKey(zip)));   // sein Zip bleibt ohne Marke
        Assert.Equal(2, opened.Count);   // auflisten und lesen

        // nächster Lauf: nur auflisten, der beschädigte Eintrag wird nicht neu entpackt
        opened.Clear();
        var r2 = Scan(zipOpened: opened.Add);
        Assert.Equal(new CatalogScanSummary(0, 0, 0, false), r2);
        Assert.Single(opened);
        Assert.Null(_store.FileState(MarkKey(zip)));

        // das Zip ändert sich: neuer Versuch
        var changed = Now.AddMinutes(-5);
        File.SetLastWriteTimeUtc(zip, changed);
        opened.Clear();
        Scan(zipOpened: opened.Add);
        Assert.Equal(2, opened.Count);
        Assert.Equal(changed.Ticks, _store.FileState(damagedKey)!.MTimeTicks);
    }

    [Fact]
    public void Zip_Marke_nur_nach_fehlerfreiem_Lauf()
    {
        var newer = Claude(Proj, "S_neu.jsonl");
        Write(newer, Publish("tn", "ArtNeu", "S_neu"));
        File.SetLastWriteTimeUtc(newer, Now.AddMinutes(-1));
        var zip = Zip("archiv-2026-11-01_2026-11-02.zip");
        MakeZip(zip, ("C--Projekt/S3.jsonl", Publish("t3", "ArtGepackt", "S3") + "\n"));
        using var cts = new CancellationTokenSource();

        // abgebrochen nach Claudes Datei, bevor der Eintrag des Zips gelesen ist: keine Marke
        var r1 = Scan(ct: cts.Token, progress: p =>
        {
            if (p.BytesDone > 0) cts.Cancel();
        });
        Assert.True(r1.Cancelled);
        Assert.Null(_store.FileState(MarkKey(zip)));
        Assert.Null(_store.FileState("zip:" + zip + @"|C--Projekt\S3.jsonl"));

        var opened = new List<string>();
        var r2 = Scan(zipOpened: opened.Add);   // der nächste Lauf liest das Zip
        Assert.Equal(1, r2.NewRefs);
        Assert.Contains(zip, opened);
        Assert.NotNull(_store.FileState(MarkKey(zip)));

        // ein Zip, das sich nicht öffnen lässt: keine Marke, der nächste Lauf liest es
        var zip2 = Zip("archiv-2026-11-03_2026-11-03.zip");
        MakeZip(zip2, ("C--Projekt/S8.jsonl", Publish("t8", "ArtGepackt2", "S8") + "\n"));
        using (new FileStream(zip2, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var r3 = Scan();
            Assert.Equal(0, r3.Files);
            Assert.False(r3.Cancelled);
            Assert.Null(_store.FileState(MarkKey(zip2)));
        }
        Assert.Equal(1, Scan().NewRefs);
        Assert.NotNull(_store.FileState(MarkKey(zip2)));
    }

    [Fact]
    public void Abbruch_mitten_in_der_Datei()
    {
        var newer = Claude(Proj, "S_neu.jsonl");
        var big = Claude(Proj, "S_alt.jsonl");
        Write(newer, Publish("tn", "ArtNeu", "S_neu"));
        var lines = new List<string> { Prompt("Gross", "S_alt"), Publish("ta", "ArtA", "S_alt") };
        lines.AddRange(Enumerable.Range(0, 500).Select(Filler));
        lines.Add(Publish("tb", "ArtB", "S_alt"));
        lines.AddRange(Enumerable.Range(500, 500).Select(Filler));
        lines.Add(Publish("tc", "ArtC", "S_alt"));
        Write(big, [.. lines]);
        File.SetLastWriteTimeUtc(newer, Now.AddMinutes(-1));
        File.SetLastWriteTimeUtc(big, Now.AddHours(-1));
        var length = new FileInfo(big).Length;
        Assert.True(length > 3 * 64 * 1024);
        using var cts = new CancellationTokenSource();
        const long limit = 64 + 64 * 1024;   // Kopf und der erste Block von ArchiveLineReader, dann Abbruch

        var r = Scan(ct: cts.Token, every: TimeSpan.Zero,
            wrap: (key, s) => key == ClaudeKey(@"C--Projekt\S_alt.jsonl") ? new CancelAfter(s, limit, cts) : s);

        Assert.True(r.Cancelled);
        Assert.Equal(2, r.Files);
        Assert.Equal(new HashSet<string> { "ArtNeu", "ArtA" }, Keys());   // das Stück der ersten Datei bleibt, die zweite bis zum Abbruch
        Assert.Equal(new FileInfo(newer).Length, _store.FileState(ClaudeKey(@"C--Projekt\S_neu.jsonl"))!.Offset);
        var state = _store.FileState(ClaudeKey(@"C--Projekt\S_alt.jsonl"))!;
        Assert.InRange(state.Offset, 1, limit);   // nicht über das Gelesene hinaus
        Assert.Equal(length, state.Length);
        var content = File.ReadAllBytes(big);
        Assert.Equal((byte)'\n', content[state.Offset - 1]);   // am Ende einer ganzen Zeile

        var next = Scan();
        Assert.Equal(1, next.Files);
        Assert.Equal(length - state.Offset, next.Bytes);   // nur der Rest
        Assert.Equal(2, next.NewRefs);
        Assert.Equal(new HashSet<string> { "ArtNeu", "ArtA", "ArtB", "ArtC" }, Keys());
    }
}
