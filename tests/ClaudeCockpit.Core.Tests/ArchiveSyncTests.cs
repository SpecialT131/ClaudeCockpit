// ArchiveSyncTests.cs – Übernahme der Protokolle ins Archiv (ArchiveSync, ArchiveLock)
// Zweck: Rohkopie je Sitzung mit Unterordnern, nur angehängte Bytes, halbe und ruhende letzte Zeile,
//        frühere Fassungen nur für .jsonl auch nach Fehlern, Quelle unverändert (Unverrückbare Regel),
//        Ablageorte und Sitzungen ohne cwd, Platz vor jeder Datei, nicht erreichbare Orte,
//        gesperrte Dateien, Zuwachs bei gleicher Änderungszeit, Sperre und Abbruch, Endung
//        .cockpit-part. Quelle und Orte liegen in TempDir, nie im echten ~/.claude.
//        Gepacktes eines anderen Orts kommt nicht zurück, Sperre des Aufrufers (AcquireLock).
// Stand: 2026-11-06
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Config;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveSyncTests : IDisposable
{
    private const long Plenty = 100L << 30;
    private const string Proj = "C--Projekte-a";
    private const string Cwd = @"C:\Projekte\a";

    private readonly TempDir _tmp = new();
    private readonly string _claude;
    private readonly string _projects;
    private readonly string _store;
    private readonly FixedTime _time = new(new DateTimeOffset(2026, 11, 5, 10, 15, 0, TimeSpan.Zero));
    private DateTime _stamp = new(2026, 11, 5, 10, 10, 0, DateTimeKind.Utc);   // jünger als die Ruhezeit von 10 min

    public ArchiveSyncTests()
    {
        _claude = _tmp.Combine("claude");
        _projects = Path.Combine(_claude, "projects");
        Directory.CreateDirectory(_projects);
        _store = _tmp.Combine("archiv");
    }

    public void Dispose() => _tmp.Dispose();

    [Fact]
    public void Neue_Sitzung_wird_mit_Unterordnern_kopiert()
    {
        var files = new Dictionary<string, string>
        {
            [$@"{Proj}\s1.jsonl"] = Lines(3),
            [$@"{Proj}\s1\subagents\agent-a1.jsonl"] = Lines(2, 10),
            [$@"{Proj}\s1\subagents\agent-a1.meta.json"] = """{"agentType":"pruefer","toolUseId":"toolu_1"}""",
            [$@"{Proj}\s1\subagents\workflows\wf_1\journal.jsonl"] = "{\"t\":1}\n",
            [$@"{Proj}\s1\workflows\wf_1.json"] = """{"status":"done"}""",
            [$@"{Proj}\s1\workflows\scripts\review.js"] = "export const meta = {};",
            [$@"{Proj}\s1\tool-results\toolu_01.txt"] = "Ausgabe mit Umlauten: äöü",
        };
        foreach (var (rel, content) in files) Put(rel, content);
        Put($@"{Proj}\memory\MEMORY.md", "keine Sitzung");
        var loc = new ArchiveLocations(_store, []);

        var r = Run(Sync(loc));

        foreach (var (rel, content) in files) Assert.Equal(content, File.ReadAllText(Copy(_store, rel)));
        Assert.Equal(files.Count, r.FilesCopied);
        Assert.Equal(files.Values.Sum(c => Len(c)), r.BytesCopied);
        Assert.Equal(files.Keys.Order(StringComparer.Ordinal), r.Changed[loc.Folders[0]].Order(StringComparer.Ordinal));
        Assert.False(Directory.Exists(Copy(_store, $@"{Proj}\memory")));
        Assert.True(File.Exists(Path.Combine(_store, "archive.db")));
        Assert.Empty(Directory.GetFiles(_store, "*.cockpit-part", SearchOption.AllDirectories));

        var again = Run(Sync(loc));   // neue Instanz: Stand aus archive.db

        Assert.Equal(0, again.FilesCopied);
        Assert.Equal(0, again.BytesCopied);
        Assert.Empty(again.Changed);
    }

    [Fact]
    public void Nur_angehaengte_Bytes_werden_nachkopiert()
    {
        var rel = $@"{Proj}\s1.jsonl";
        Put(rel, Lines(200));   // > 8 KiB: Kopf und Stück vor der alten Länge sind verschiedene Stücke
        var sync = Sync();
        Run(sync);
        var more = Lines(50, 200);
        Add(rel, more);

        var r = Run(sync);

        Assert.Equal(Len(more), r.BytesCopied);
        Assert.Equal(1, r.FilesCopied);
        Assert.Equal(0, r.NewVersions);
        Assert.Equal(File.ReadAllBytes(Source(rel)), File.ReadAllBytes(Copy(_store, rel)));
        Assert.Empty(Versions(Copy(_store, Proj)));
        Assert.Equal(0, Run(Sync()).BytesCopied);
    }

    [Fact]
    public void Halbe_letzte_Zeile_wird_nicht_kopiert_und_spaeter_ergaenzt()
    {
        var rel = $@"{Proj}\s1.jsonl";
        var first = Lines(2);
        var third = Line(Cwd, "dritte Zeile");
        Put(rel, first + third[..20]);
        Put($@"{Proj}\s2.jsonl", third[..20]);   // noch keine ganze Zeile
        var sync = Sync();

        var r1 = Run(sync);

        Assert.Equal(first, File.ReadAllText(Copy(_store, rel)));
        Assert.Equal(Len(first), r1.BytesCopied);
        Assert.False(File.Exists(Copy(_store, $@"{Proj}\s2.jsonl")));

        Add(rel, third[20..]);
        var r2 = Run(sync);

        Assert.Equal(first + third, File.ReadAllText(Copy(_store, rel)));
        Assert.Equal(Len(third), r2.BytesCopied);
        Assert.Equal(0, r2.NewVersions);
    }

    [Fact]
    public void Kuerzere_Quelle_ergibt_fruehere_Fassung()
    {
        var rel = $@"{Proj}\s1.jsonl";
        var old = Lines(200);
        Put(rel, old);
        var loc = new ArchiveLocations(_store, []);
        var sync = Sync(loc);
        Run(sync);
        var shorter = Lines(10);   // gleicher Anfang, aber kürzer als die Kopie
        Put(rel, shorter);

        var r = Run(sync);

        var dir = Copy(_store, Proj);
        Assert.Equal(1, r.NewVersions);
        Assert.Equal(shorter, File.ReadAllText(Copy(_store, rel)));
        Assert.Equal(["s1.fassung-20261105-101500.jsonl"], Versions(dir));
        Assert.Equal(old, File.ReadAllText(Path.Combine(dir, "s1.fassung-20261105-101500.jsonl")));
        Assert.Equal(Len(shorter), r.BytesCopied);
        Assert.Contains(rel, r.Changed[loc.Folders[0]]);
        Assert.Contains($@"{Proj}\s1.fassung-20261105-101500.jsonl", r.Changed[loc.Folders[0]]);

        Put(rel, Lines(3));   // noch einmal kürzer, in derselben Sekunde: eigener Name, nichts überschrieben
        var r2 = Run(sync);

        Assert.Equal(1, r2.NewVersions);
        Assert.Equal(["s1.fassung-20261105-101500-2.jsonl", "s1.fassung-20261105-101500.jsonl"], Versions(dir));
        Assert.Equal(shorter, File.ReadAllText(Path.Combine(dir, "s1.fassung-20261105-101500-2.jsonl")));
        Assert.Equal(old, File.ReadAllText(Path.Combine(dir, "s1.fassung-20261105-101500.jsonl")));
    }

    [Fact]
    public void Geaenderter_Anfang_ergibt_fruehere_Fassung()
    {
        var rel = $@"{Proj}\s1.jsonl";
        var old = Lines(200);
        Put(rel, old);
        var sync = Sync();
        Run(sync);
        // Länger, anderer Anfang bei gleicher Länge der ersten Zeile: das Stück vor der alten Länge bleibt gleich, nur
        // der Kopf verrät die Änderung.
        var rewritten = Line(Cwd, "Zeile X") + Lines(199, 1) + Lines(5, 500);
        Put(rel, rewritten);

        var r = Run(sync);

        Assert.Equal(1, r.NewVersions);
        Assert.Equal(Len(rewritten), r.BytesCopied);
        Assert.Equal(rewritten, File.ReadAllText(Copy(_store, rel)));
        Assert.Equal(old, File.ReadAllText(Copy(_store, $@"{Proj}\s1.fassung-20261105-101500.jsonl")));
    }

    [Fact]
    public void Geaendertes_Stueck_vor_der_alten_Laenge_ergibt_fruehere_Fassung()
    {
        var rel = $@"{Proj}\s1.jsonl";
        var old = Lines(200);
        Put(rel, old);
        var sync = Sync();
        Run(sync);
        var rewritten = Lines(199) + Line(Cwd, "Zeile X99") + Lines(5, 500);   // gleicher Kopf, Ende der Kopie anders
        Put(rel, rewritten);

        var r = Run(sync);

        Assert.Equal(1, r.NewVersions);
        Assert.Equal(rewritten, File.ReadAllText(Copy(_store, rel)));
        Assert.Equal(old, File.ReadAllText(Copy(_store, $@"{Proj}\s1.fassung-20261105-101500.jsonl")));
    }

    [Fact]
    public void Meta_json_wird_ersetzt_ohne_Fassung()
    {
        Put($@"{Proj}\s1.jsonl", Lines(1));
        var meta = $@"{Proj}\s1\subagents\agent-a1.meta.json";
        var wf = $@"{Proj}\s1\workflows\wf_1.json";
        Put(meta, """{"agentType":"a"}""");
        Put(wf, """{"status":"running","steps":[1,2,3]}""");
        var sync = Sync();
        Run(sync);
        var newMeta = """{"agentType":"a","description":"länger"}""";
        var newWf = """{"status":"done"}""";   // kürzer
        Put(meta, newMeta);
        Put(wf, newWf);

        var r = Run(sync);

        Assert.Equal(2, r.FilesCopied);
        Assert.Equal(0, r.NewVersions);
        Assert.Equal(Len(newMeta) + Len(newWf), r.BytesCopied);
        Assert.Equal(newMeta, File.ReadAllText(Copy(_store, meta)));
        Assert.Equal(newWf, File.ReadAllText(Copy(_store, wf)));
        Assert.Empty(Directory.GetFiles(_store, "*fassung*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Quelle_bleibt_unveraendert()
    {
        Put($@"{Proj}\s1.jsonl", Lines(100) + "{\"halb");
        Put($@"{Proj}\s1\subagents\agent-a1.jsonl", Lines(20));
        Put($@"{Proj}\s1\subagents\agent-a1.meta.json", "{}");
        Put($@"{Proj}\s1\tool-results\t.txt", "x");
        Put($@"{Proj}\s2.jsonl", Lines(5));
        Put($@"{Proj}\memory\MEMORY.md", "m");
        var sync = Sync();

        var before = Snapshot(_claude);
        Run(sync);
        Assert.Equal(before, Snapshot(_claude));

        // Wachsen, Kürzen (frühere Fassung), Ersetzen – und ein neuer Lauf, der verwaiste .cockpit-part aufräumt
        Add($@"{Proj}\s1\subagents\agent-a1.jsonl", Lines(5, 20));
        Put($@"{Proj}\s2.jsonl", Lines(2));
        Put($@"{Proj}\s1\subagents\agent-a1.meta.json", "{\"a\":1}");
        before = Snapshot(_claude);
        var r = Run(sync);
        Assert.Equal(1, r.NewVersions);
        Assert.Equal(3, r.FilesCopied);
        Assert.Equal(before, Snapshot(_claude));
        Run(Sync());
        Assert.Equal(before, Snapshot(_claude));
    }

    [Fact]
    public void Quelle_geloescht_Kopie_bleibt()
    {
        var main = $@"{Proj}\s1.jsonl";
        var sub = $@"{Proj}\s1\subagents\agent-a1.jsonl";
        Put(main, Lines(3));
        Put(sub, Lines(2));
        var sync = Sync();
        Run(sync);
        File.Delete(Source(main));
        Directory.Delete(Source($@"{Proj}\s1"), true);

        var r = Run(sync);

        Assert.Equal(0, r.FilesCopied);
        Assert.Equal(Lines(3), File.ReadAllText(Copy(_store, main)));
        Assert.Equal(Lines(2), File.ReadAllText(Copy(_store, sub)));
    }

    [Fact]
    public void Projekt_mit_eigenem_Ort_landet_nur_dort()
    {
        var std = _tmp.Combine("std");
        var own = _tmp.Combine("eigen");
        var loc = new ArchiveLocations(std, [new ArchiveProject(Cwd, own)]);
        var inProject = @"C--Projekte-a-sub\s1.jsonl";
        var elsewhere = @"C--Projekte-b\s2.jsonl";
        Put(inProject, "{\"type\":\"summary\",\"summary\":\"ohne cwd\"}\n" + Line(@"C:\Projekte\a\sub", "im Projekt"));
        Put(elsewhere, Line(@"C:\Projekte\b", "anderswo"));

        var r = Run(Sync(loc));

        Assert.True(File.Exists(Copy(own, inProject)));
        Assert.False(File.Exists(Copy(std, inProject)));
        Assert.True(File.Exists(Copy(std, elsewhere)));
        Assert.False(File.Exists(Copy(own, elsewhere)));
        Assert.Equal(0, r.SessionsWithoutFolder);
        Assert.Equal(2, r.FilesCopied);
    }

    [Fact]
    public void Ohne_Ort_wird_nichts_kopiert()
    {
        Put(@"C--Projekte-a\s1.jsonl", Lines(2));
        Put(@"C--Projekte-b\s2.jsonl", Line(@"C:\Projekte\b", "x"));

        var r = Run(Sync(new ArchiveLocations(null, [])));

        Assert.Equal(2, r.SessionsWithoutFolder);
        Assert.Equal(0, r.FilesCopied);
        Assert.Empty(r.Changed);

        // Nur ein Projekt hat einen Ort: die andere Sitzung bleibt ohne Ort.
        var own = _tmp.Combine("eigen");
        var r2 = Run(Sync(new ArchiveLocations(null, [new ArchiveProject(Cwd, own)])));

        Assert.Equal(1, r2.SessionsWithoutFolder);
        Assert.Equal(1, r2.FilesCopied);
        Assert.True(File.Exists(Copy(own, @"C--Projekte-a\s1.jsonl")));
        Assert.False(Directory.Exists(_store));
    }

    [Fact]
    public void Wenig_Platz_meldet_Low_und_unter_2_GB_Pause()
    {
        var std = _tmp.Combine("std");
        var own = _tmp.Combine("eigen");
        var loc = new ArchiveLocations(std, [new ArchiveProject(@"C:\Projekte\b", own)]);
        Put(@"C--Projekte-a\s1.jsonl", Lines(2));
        Put(@"C--Projekte-b\s2.jsonl", Line(@"C:\Projekte\b", "x"));
        var stdKey = loc.Folders[0];
        var ownKey = loc.Folders[1];

        var r = Run(Sync(loc, f => string.Equals(f, stdKey, StringComparison.OrdinalIgnoreCase) ? 5L << 30 : (2L << 30) - 1));

        Assert.Equal(new[] { stdKey }, r.Low);
        Assert.Equal(new[] { ownKey }, r.Paused);
        Assert.True(File.Exists(Copy(std, @"C--Projekte-a\s1.jsonl")));
        Assert.False(Directory.Exists(own));
        Assert.Equal(1, r.FilesCopied);

        // Wieder Platz (unbekannt zählt nicht als knapp): der pausierte Ort holt nach.
        var r2 = Run(Sync(loc, _ => null));

        Assert.Empty(r2.Low);
        Assert.Empty(r2.Paused);
        Assert.True(File.Exists(Copy(own, @"C--Projekte-b\s2.jsonl")));
    }

    [Fact]
    public void Nicht_erreichbarer_Ort_wirft_nicht()
    {
        var file = _tmp.Combine("datei.txt");
        File.WriteAllText(file, "kein Ordner");
        var readOnly = _tmp.Combine("nur-lesen");
        Directory.CreateDirectory(readOnly);
        var projects = new List<ArchiveProject> { new(@"C:\Projekte\r", readOnly) };
        var drive = FreeDriveRoot();
        if (drive is not null) projects.Add(new(@"C:\Projekte\m", drive + "archiv-fehlt"));
        var loc = new ArchiveLocations(file, projects);
        Put(@"C--Projekte-a\s1.jsonl", Lines(1));
        Put(@"C--Projekte-r\s2.jsonl", Line(@"C:\Projekte\r", "r"));
        Put(@"C--Projekte-m\s3.jsonl", Line(@"C:\Projekte\m", "m"));
        DenyWrite(readOnly, true);
        try
        {
            var r = Run(Sync(loc));

            Assert.Equal(loc.Folders.Order(StringComparer.Ordinal), r.Unreachable.Order(StringComparer.Ordinal));
            Assert.Equal(drive is null ? 2 : 3, r.Unreachable.Count);
            Assert.Equal(0, r.FilesCopied);
            Assert.False(File.Exists(Path.Combine(readOnly, "archive.lock")));
        }
        finally
        {
            DenyWrite(readOnly, false);
        }
    }

    [Fact]
    public void Ort_in_Claudes_Ordner_wird_nicht_beschrieben()
    {
        Put($@"{Proj}\s1.jsonl", Lines(2));
        var loc = new ArchiveLocations(Path.Combine(_claude, "archiv"), []);
        var before = Snapshot(_claude);

        var r = Run(Sync(loc));

        Assert.Equal(loc.Folders, r.Unreachable);
        Assert.Equal(0, r.FilesCopied);
        Assert.Equal(before, Snapshot(_claude));
    }

    [Fact]
    public void Zweite_Sperre_wird_nicht_vergeben()
    {
        var loc = new ArchiveLocations(_store, []);
        Put($@"{Proj}\s1.jsonl", Lines(2));

        using (var held = ArchiveLock.TryAcquire(_store))
        {
            Assert.NotNull(held);
            Assert.Null(ArchiveLock.TryAcquire(_store));

            var r = Run(Sync(loc));

            Assert.Equal(loc.Folders, r.Busy);
            Assert.Equal(0, r.FilesCopied);
        }

        using (var again = ArchiveLock.TryAcquire(_store)) Assert.NotNull(again);
        var r2 = Run(Sync(loc));
        Assert.Empty(r2.Busy);
        Assert.Equal(1, r2.FilesCopied);
    }

    [Fact]
    public void Abbruch_hinterlaesst_keine_halbe_Datei_als_fertig()
    {
        var rel = $@"{Proj}\s1.jsonl";
        var big = Lines(40000);   // ≈ 3 MB: mehrere Stücke zu 1 MiB
        Put(rel, big);
        var sync = Sync();
        var target = Copy(_store, rel);

        // Abbruch während einer neuen Kopie: keine Kopie, keine .cockpit-part
        RunCancelledAfterFirstChunk(sync);
        Assert.False(File.Exists(target));
        Assert.Empty(Parts());

        Run(sync);
        Assert.Equal(big, File.ReadAllText(target));

        // Abbruch beim Anhängen: die Kopie bleibt auf dem alten Stand, der nächste Lauf hängt alles an.
        var more = Lines(40000, 40000);
        Add(rel, more);
        RunCancelledAfterFirstChunk(sync);
        Assert.Equal(Len(big), new FileInfo(target).Length);
        var r = Run(sync);
        Assert.Equal(Len(more), r.BytesCopied);
        Assert.Equal(0, r.NewVersions);
        Assert.Equal(big + more, File.ReadAllText(target));

        // Verwaiste .cockpit-part aus einem Absturz: der nächste Start löscht sie.
        var orphan = Copy(_store, $@"{Proj}\s9.jsonl.cockpit-part");
        File.WriteAllText(orphan, "{\"halb");
        Run(Sync());
        Assert.False(File.Exists(orphan));
        Assert.Empty(Parts());
    }

    [Fact]
    public void Stand_ohne_passenden_Eintrag_kommt_aus_der_Kopie()
    {
        var rel = $@"{Proj}\s1.jsonl";
        var target = Copy(_store, rel);
        var old = Lines(200);
        Put(rel, old);
        Run(Sync());

        // Datenbank verloren: Kopf und Endstück kommen aus der Kopie, nur der Zuwachs wird angehängt.
        foreach (var db in Directory.GetFiles(_store, "archive.db*")) File.Delete(db);
        var more = Lines(20, 200);
        Add(rel, more);
        var r1 = Run(Sync());
        Assert.Equal(Len(more), r1.BytesCopied);
        Assert.Equal(0, r1.NewVersions);
        Assert.Equal(old + more, File.ReadAllText(target));

        // Absturz mitten im Anhängen: die Kopie ist länger als ihr Eintrag; der Lauf setzt an ihrem Ende fort.
        var next = Lines(20, 220);
        Add(rel, next);
        using (var fs = new FileStream(target, FileMode.Append, FileAccess.Write)) fs.Write(Encoding.UTF8.GetBytes(next[..30]));
        var r2 = Run(Sync());
        Assert.Equal(0, r2.NewVersions);
        Assert.Equal(Len(next) - 30, r2.BytesCopied);
        Assert.Equal(old + more + next, File.ReadAllText(target));
    }

    [Fact]
    public void Fehler_beim_Kopieren_der_neuen_Fassung_laesst_die_bisherige_Kopie_und_zaehlt_richtig()
    {
        var rel = $@"{Proj}\s1.jsonl";
        var old = Lines(40000);
        Put(rel, old);
        var sync = Sync();
        Run(sync);
        Put(rel, Lines(20000));   // kürzer (frühere Fassung fällig), > 1 MiB: mehrere Stücke
        var truncated = false;
        var progress = new Immediate<ArchiveProgress>(p =>
        {
            if (truncated || p.Phase != ArchiveProgress.Copy || p.Done == 0) return;
            truncated = true;   // die Quelle verschwindet mitten im Kopieren
            using var fs = new FileStream(Source(rel), FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            fs.SetLength(0);
        });

        var r = sync.Run(CancellationToken.None, progress);

        var dir = Copy(_store, Proj);
        Assert.True(truncated);
        Assert.Equal(1, r.SkippedFiles);
        Assert.Equal(0, r.NewVersions);
        Assert.Equal(old, File.ReadAllText(Copy(_store, rel)));
        Assert.Empty(Versions(dir));
        Assert.Empty(Parts());

        Put(rel, Lines(10));
        var r2 = Run(sync);

        Assert.Equal(1, r2.NewVersions);
        Assert.Single(Versions(dir));
        Assert.Equal(Lines(10), File.ReadAllText(Copy(_store, rel)));
        Assert.Equal(1L, DbValue(rel, "versions"));
    }

    [Fact]
    public void Claude_Datei_mit_Endung_part_ueberlebt_das_Aufraeumen()
    {
        Put($@"{Proj}\s1.jsonl", Lines(1));
        var part = $@"{Proj}\s1\tool-results\x.part";
        Put(part, "Claudes Datei");
        Run(Sync());
        File.Delete(Source(part));
        var orphan = Copy(_store, $@"{Proj}\s1\agent.jsonl.cockpit-part");
        File.WriteAllText(orphan, "{\"halb");

        Run(Sync());   // neuer Start: räumt verwaiste Teile auf

        Assert.Equal("Claudes Datei", File.ReadAllText(Copy(_store, part)));
        Assert.False(File.Exists(orphan));
    }

    [Fact]
    public void Ort_in_Claudes_Ordner_ist_auch_bei_wenig_Platz_unerreichbar_nicht_pausiert()
    {
        Put($@"{Proj}\s1.jsonl", Lines(2));
        var loc = new ArchiveLocations(Path.Combine(_claude, "archiv"), []);

        var r = Run(Sync(loc, _ => 1L));

        Assert.Equal(loc.Folders, r.Unreachable);
        Assert.Empty(r.Paused);
    }

    [Fact]
    public void Platz_wird_vor_jeder_Datei_mit_ihrer_Groesse_geprueft()
    {
        var loc = new ArchiveLocations(_store, []);
        var main = $@"{Proj}\s1.jsonl";
        var big = $@"{Proj}\s1\tool-results\gross.txt";
        Put(main, Lines(1));
        Put(big, new string('x', 10000));

        var r = Run(Sync(loc, _ => ArchiveSpace.PauseBytes + 5000));   // reicht für die erste Datei, nicht für die zweite

        Assert.True(File.Exists(Copy(_store, main)));
        Assert.False(File.Exists(Copy(_store, big)));
        Assert.Equal(loc.Folders, r.Paused);
        Assert.Empty(r.Low);
        Assert.Empty(r.Unreachable);
        Assert.Equal(1, r.FilesCopied);
    }

    [Fact]
    public void Voller_Datentraeger_gilt_als_Pause_und_Sperre_nur_als_Datei()
    {
        static IOException Win32(int code) => new("", unchecked((int)0x80070000) | code);

        Assert.True(ArchiveCopy.IsDiskFull(Win32(112)));   // ERROR_DISK_FULL
        Assert.True(ArchiveCopy.IsDiskFull(Win32(39)));    // ERROR_HANDLE_DISK_FULL
        Assert.True(ArchiveCopy.IsDiskFull(new SqliteException("voll", 13)));   // SQLITE_FULL
        Assert.False(ArchiveCopy.IsDiskFull(Win32(32)));
        Assert.True(ArchiveCopy.IsFileLock(Win32(32)));    // ERROR_SHARING_VIOLATION
        Assert.True(ArchiveCopy.IsFileLock(Win32(33)));    // ERROR_LOCK_VIOLATION
        Assert.True(ArchiveCopy.IsFileLock(new UnauthorizedAccessException()));
        Assert.False(ArchiveCopy.IsFileLock(Win32(3)));    // Pfad fehlt: Fehler am Ort
        Assert.False(ArchiveCopy.IsFileLock(new IOException("", unchecked((int)0x80040020))));   // andere Facility
    }

    [Fact]
    public void Gesperrte_Kopie_und_gesperrte_Quelle_ueberspringen_nur_diese_Datei()
    {
        var s1 = $@"{Proj}\s1.jsonl";
        var s2 = $@"{Proj}\s2.jsonl";
        var s3 = $@"{Proj}\s3.jsonl";
        Put(s1, Lines(5));
        var sync = Sync();
        Run(sync);
        Add(s1, Lines(2, 5));
        Put(s2, Lines(3));
        Put(s3, Lines(4));

        SyncReport r;
        using (new FileStream(Copy(_store, s1), FileMode.Open, FileAccess.Read, FileShare.None))
        using (new FileStream(Source(s3), FileMode.Open, FileAccess.Read, FileShare.None))
            r = Run(sync);

        Assert.Equal(2, r.SkippedFiles);
        Assert.Empty(r.Unreachable);
        Assert.Equal(Lines(5), File.ReadAllText(Copy(_store, s1)));
        Assert.Equal(Lines(3), File.ReadAllText(Copy(_store, s2)));
        Assert.False(File.Exists(Copy(_store, s3)));

        var r2 = Run(sync);   // ohne Sperren holt der nächste Lauf alles nach

        Assert.Equal(0, r2.SkippedFiles);
        Assert.Equal(Lines(7), File.ReadAllText(Copy(_store, s1)));
        Assert.Equal(Lines(4), File.ReadAllText(Copy(_store, s3)));
    }

    [Fact]
    public void Sitzung_ohne_cwd_wartet_zehn_Minuten_auf_ihr_Projekt()
    {
        var std = _tmp.Combine("std");
        var own = _tmp.Combine("eigen");
        var loc = new ArchiveLocations(std, [new ArchiveProject(Cwd, own)]);
        var rel = $@"{Proj}\s1.jsonl";
        var path = Put(rel, "{\"type\":\"permission-mode\",\"permissionMode\":\"default\"}\n");
        SetAge(path, 1);
        var sync = Sync(loc);

        var r1 = Run(sync);

        Assert.Equal(0, r1.FilesCopied);
        Assert.Equal(0, r1.SessionsWithoutFolder);
        Assert.False(File.Exists(Copy(std, rel)));

        Add(rel, Line(Cwd, "erste Nachricht"));   // jetzt mit cwd: nur an den Ort des Projekts
        var r2 = Run(sync);

        Assert.Equal(1, r2.FilesCopied);
        Assert.True(File.Exists(Copy(own, rel)));
        Assert.False(File.Exists(Copy(std, rel)));

        var quiet = $@"{Proj}\s2.jsonl";   // ohne cwd und seit über 10 min unverändert: Standardort
        SetAge(Put(quiet, "{\"type\":\"permission-mode\"}\n"), 11);
        Run(sync);

        Assert.True(File.Exists(Copy(std, quiet)));
        Assert.False(File.Exists(Copy(own, quiet)));
    }

    [Fact]
    public void Zuwachs_bei_gleicher_Aenderungszeit_wird_uebernommen()
    {
        var rel = $@"{Proj}\s1.jsonl";
        var path = Put(rel, Lines(10));
        var sync = Sync();
        Run(sync);
        var mtime = File.GetLastWriteTimeUtc(path);
        var more = Lines(5, 10);
        Add(rel, more);
        File.SetLastWriteTimeUtc(path, mtime);   // Zuwachs ohne neue Änderungszeit

        var r = Run(sync);

        Assert.Equal(Len(more), r.BytesCopied);
        Assert.Equal(Lines(15), File.ReadAllText(Copy(_store, rel)));
    }

    [Fact]
    public void Ruhende_letzte_Zeile_ohne_Zeilenende_wird_kopiert()
    {
        Put($@"{Proj}\s1.jsonl", Lines(1));
        var journal = $@"{Proj}\s1\subagents\workflows\wf_1\journal.jsonl";
        var content = "{\"a\":1}\n{\"b\":2}";
        SetAge(Put(journal, content), 11);
        var sync = Sync();

        Run(sync);
        Assert.Equal(content, File.ReadAllText(Copy(_store, journal)));

        // Claude schreibt doch weiter: erst ohne Zeilenende (nichts zu tun, keine Fassung), dann mit.
        Add(journal, "x");
        var r2 = Run(sync);
        Assert.Equal(0, r2.NewVersions);
        Assert.Equal(0, r2.BytesCopied);
        Assert.Equal(content, File.ReadAllText(Copy(_store, journal)));

        Add(journal, "\n{\"c\":3}\n");
        var r3 = Run(sync);
        Assert.Equal(0, r3.NewVersions);
        Assert.Equal(content + "x\n{\"c\":3}\n", File.ReadAllText(Copy(_store, journal)));
    }

    [Fact]
    public void ReadCwd_nimmt_das_erste_cwd_der_ersten_200_Zeilen()
    {
        var early = Put(@"x\a.jsonl", "{\"type\":\"summary\"}\nkein JSON mit \"cwd\"\n" + Line(@"C:\Erst", "1") + Line(@"C:\Zweit", "2"));
        var late = Put(@"x\b.jsonl", string.Concat(Enumerable.Repeat("{\"type\":\"summary\"}\n", 200)) + Line(@"C:\Spaet", "x"));

        Assert.Equal(@"C:\Erst", ArchiveSync.ReadCwd(early));
        Assert.Null(ArchiveSync.ReadCwd(late));
        Assert.Null(ArchiveSync.ReadCwd(_tmp.Combine("fehlt.jsonl")));
    }

    [Fact]
    public void Gepacktes_kommt_auch_an_einem_anderen_Ort_nicht_zurueck()
    {
        var std = _tmp.Combine("std");
        var own = _tmp.Combine("eigen");
        var rel = $@"{Proj}\s1.jsonl";
        var path = Put(rel, Lines(2));
        Run(Sync(new ArchiveLocations(std, [])));
        Assert.True(File.Exists(Copy(std, rel)));
        // Am Standardort gepackt (wie ArchivePacker.MarkPacked und das Löschen danach).
        var info = new FileInfo(path);
        ExecAt(std, "INSERT INTO packed(rel, mtime, srclen, zip, removed) VALUES($r, $m, $l, 'archiv.zip', 1);",
            rel, info.LastWriteTimeUtc.Ticks, info.Length);
        ExecAt(std, "DELETE FROM files;");
        File.Delete(Copy(std, rel));
        var withProject = new ArchiveLocations(std, [new ArchiveProject(Cwd, own)]);

        // Das Projekt bekommt einen eigenen Ort, ohne dass verschoben wurde: Die Sitzung gehört jetzt dorthin.
        var r = Run(Sync(withProject));

        Assert.Equal(0, r.FilesCopied);
        Assert.False(File.Exists(Copy(own, rel)));
        Assert.False(File.Exists(Copy(std, rel)));

        // Setzt Claude die Sitzung fort, kommt sie ins laufende Archiv ihres neuen Ortes.
        Add(rel, Lines(1, 5));
        var r2 = Run(Sync(withProject));
        Assert.Equal(1, r2.FilesCopied);
        Assert.True(File.Exists(Copy(own, rel)));
    }

    [Fact]
    public void Sperre_des_Aufrufers_gilt_fuer_den_Lauf()
    {
        Put($@"{Proj}\s1.jsonl", Lines(2));
        using var held = ArchiveLock.TryAcquire(_store);
        Assert.NotNull(held);

        var plain = Run(Sync());
        Assert.Single(plain.Busy);   // ohne Angabe holt der Lauf die Sperre selbst – sie ist belegt
        Assert.Equal(0, plain.FilesCopied);

        var handle = new Handle();
        var asked = new List<string>();
        var r = Run(new ArchiveSync(_projects, new ArchiveLocations(_store, []), _ => Plenty, _time)
        {
            AcquireLock = folder =>
            {
                asked.Add(folder);
                return handle;
            },
        });

        Assert.Equal(1, r.FilesCopied);
        Assert.Empty(r.Busy);
        Assert.Single(asked);
        Assert.Equal(1, handle.Disposed);              // der Lauf gibt seinen Griff zurück …
        Assert.Null(ArchiveLock.TryAcquire(_store));   // … die Sperre des Aufrufers bleibt gehalten

        var refused = Run(new ArchiveSync(_projects, new ArchiveLocations(_store, []), _ => Plenty, _time) { AcquireLock = _ => null });
        Assert.Single(refused.Busy);
    }

    private sealed class Handle : IDisposable
    {
        public int Disposed { get; private set; }
        public void Dispose() => Disposed++;
    }

    private static void ExecAt(string folder, string sql, params object[] args)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(folder, "archive.db"),
            Pooling = false,
        }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        string[] names = ["$r", "$m", "$l"];
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue(names[i], args[i]);
        cmd.ExecuteNonQuery();
    }

    // ── Hilfen ──────────────────────────────────────────────────────────────────────────────────────────────

    private static string Line(string cwd, string text) =>
        JsonSerializer.Serialize(new { type = "user", cwd, message = new { content = text } }) + "\n";

    private static string Lines(int count, int start = 0) =>
        string.Concat(Enumerable.Range(start, count).Select(i => Line(Cwd, $"Zeile {i}")));

    private static long Len(string s) => Encoding.UTF8.GetByteCount(s);

    private string Source(string rel) => Path.Combine(_projects, rel);

    private static string Copy(string folder, string rel) => Path.Combine(folder, "sessions", rel);

    private string Put(string rel, string content)
    {
        var path = Source(rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(content));
        Bump(path);
        return path;
    }

    private void Add(string rel, string content)
    {
        var path = Source(rel);
        using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write)) fs.Write(Encoding.UTF8.GetBytes(content));
        Bump(path);
    }

    // Eindeutige Änderungszeit je Schreiben, unabhängig von der Auflösung der Uhr; alle jünger als die Ruhezeit.
    private void Bump(string path)
    {
        _stamp = _stamp.AddSeconds(1);
        File.SetLastWriteTimeUtc(path, _stamp);
    }

    private void SetAge(string path, int minutes) =>
        File.SetLastWriteTimeUtc(path, _time.GetUtcNow().UtcDateTime.AddMinutes(-minutes));

    private long DbValue(string rel, string column)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_store, "archive.db"),
            Pooling = false,
        }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {column} FROM files WHERE rel = $rel;";
        cmd.Parameters.AddWithValue("$rel", rel);
        return (long)cmd.ExecuteScalar()!;
    }

    private ArchiveSync Sync(ArchiveLocations? loc = null, Func<string, long?>? free = null) =>
        new(_projects, loc ?? new ArchiveLocations(_store, []), free ?? (_ => Plenty), _time);

    private static SyncReport Run(ArchiveSync sync) => sync.Run(CancellationToken.None);

    private static void RunCancelledAfterFirstChunk(ArchiveSync sync)
    {
        using var cts = new CancellationTokenSource();
        var progress = new Immediate<ArchiveProgress>(p =>
        {
            if (p.Phase == ArchiveProgress.Copy && p.Done > 0) cts.Cancel();
        });
        Assert.ThrowsAny<OperationCanceledException>(() => sync.Run(cts.Token, progress));
    }

    private string[] Parts() => Directory.Exists(_store)
        ? Directory.GetFiles(_store, "*.cockpit-part", SearchOption.AllDirectories)
        : [];

    private static string[] Versions(string dir) => Directory.Exists(dir)
        ? Directory.GetFiles(dir, "*.fassung-*").Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal).ToArray()
        : [];

    // Alles unter Claudes Ordner: Ordner (mit Änderungszeit, sie wechselt bei jeder neuen oder gelöschten Datei) und
    // Dateien mit Größe, Änderungszeit und SHA-256.
    private static SortedDictionary<string, string> Snapshot(string root)
    {
        var all = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
            all["D " + Path.GetRelativePath(root, dir)] = Directory.GetLastWriteTimeUtc(dir).Ticks.ToString();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            all["F " + Path.GetRelativePath(root, file)] =
                $"{info.Length} {info.LastWriteTimeUtc.Ticks} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))}";
        }
        return all;
    }

    private static string? FreeDriveRoot()
    {
        var used = Environment.GetLogicalDrives().Select(d => char.ToUpperInvariant(d[0])).ToHashSet();
        for (var c = 'Z'; c >= 'G'; c--)
        {
            var root = $"{c}:\\";
            if (!used.Contains(c) && new DriveInfo(root).DriveType == DriveType.NoRootDirectory) return root;
        }
        return null;
    }

    // Schreibschutz über eine Verweigerung „Dateien und Ordner anlegen“ für den eigenen Benutzer (das Attribut
    // „schreibgeschützt“ wirkt bei Ordnern nicht).
    private static void DenyWrite(string dir, bool deny)
    {
        if (!OperatingSystem.IsWindows()) return;
        var info = new DirectoryInfo(dir);
        var security = info.GetAccessControl();
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,
            FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories, AccessControlType.Deny);
        if (deny) security.AddAccessRule(rule);
        else security.RemoveAccessRule(rule);
        info.SetAccessControl(security);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Immediate<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
