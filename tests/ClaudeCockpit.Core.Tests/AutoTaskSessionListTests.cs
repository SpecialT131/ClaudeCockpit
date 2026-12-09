// AutoTaskSessionListTests.cs – Liste der Aufgabensitzungen task-sessions.json (AutoTaskSessionList)
// Stand: 2026-11-28
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskSessionListTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 9, 0, 0, TimeSpan.FromHours(1));

    private static string NewMutexName() => @"Local\ClaudeCockpit.Tests.AutoTaskSessions." + Guid.NewGuid().ToString("N");

    private static string Guid1() => Guid.NewGuid().ToString();

    internal static AutoTaskSessionEntry Entry(string run = "20261127-080000", string task = "0000000a", bool seen = false,
        AutoTaskRunState state = AutoTaskRunState.Running, DateTimeOffset? started = null, DateTimeOffset? ended = null,
        decimal? cost = null, string? session = null) =>
        new(session ?? Guid1(), task, run, "Nachrichten", @"C:\Projekte\Beispiel", started ?? T0, ended, state, cost, seen);

    [Fact]
    public void Read_ohne_Datei_ist_leer()
    {
        using var dir = new TempDir();
        var doc = AutoTaskSessionList.Read(dir.Combine("task-sessions.json"));
        Assert.Empty(doc.Runs);
        Assert.False(doc.Backfilled);
        Assert.False(doc.Unreadable);
    }

    [Fact]
    public void Update_schreibt_und_liest_alle_Felder_zurueck()
    {
        using var dir = new TempDir();
        var path = dir.Combine("task-runs", "task-sessions.json");
        var a = Entry(run: "20261127-080000", cost: 0.0123m);
        var b = Entry(run: "20261127-090000", state: AutoTaskRunState.ToolDenied, started: T0.AddHours(1),
            ended: T0.AddHours(1).AddMinutes(3), seen: true, cost: 1.5m);
        Assert.True(AutoTaskSessionList.Update(path,
            d => AutoTaskSessionList.Upsert(AutoTaskSessionList.Upsert(d, a), b) with { Backfilled = true }, Wait, NewMutexName()));
        var back = AutoTaskSessionList.Read(path);
        Assert.False(back.Unreadable);
        Assert.True(back.Backfilled);
        Assert.Equal(2, back.Runs.Count);
        Assert.Contains(a, back.Runs);
        Assert.Contains(b, back.Runs);
    }

    [Fact]
    public void Upsert_ersetzt_den_gleichen_Lauf_und_behaelt_gesehen()
    {
        var first = Entry(seen: true);
        var doc = AutoTaskSessionList.Upsert(AutoTaskSessionDocument.Empty, first);
        var next = first with { Seen = false, State = AutoTaskRunState.Done };
        doc = AutoTaskSessionList.Upsert(doc, next);
        var only = Assert.Single(doc.Runs);
        Assert.True(only.Seen);
        Assert.Equal(AutoTaskRunState.Done, only.State);
    }

    [Fact]
    public void Upsert_ohne_GUID_Kennung_aendert_nichts()
    {
        var doc = AutoTaskSessionList.Upsert(AutoTaskSessionDocument.Empty, Entry(session: "abc"));
        Assert.Empty(doc.Runs);
    }

    [Fact]
    public void MarkSeen_setzt_nur_den_Lauf()
    {
        var doc = AutoTaskSessionList.Upsert(AutoTaskSessionList.Upsert(AutoTaskSessionDocument.Empty,
            Entry(run: "20261127-080000")), Entry(run: "20261127-090000"));
        var marked = AutoTaskSessionList.MarkSeen(doc, "0000000a", "20261127-090000");
        Assert.False(marked.Runs.Single(r => r.RunId == "20261127-080000").Seen);
        Assert.True(marked.Runs.Single(r => r.RunId == "20261127-090000").Seen);
        var same = AutoTaskSessionList.MarkSeen(doc, "0000000a", "20261127-100000");
        Assert.All(same.Runs, r => Assert.False(r.Seen));
    }

    [Fact]
    public void Cap_behaelt_die_neuesten()
    {
        var doc = AutoTaskSessionDocument.Empty;
        for (var i = 0; i < 5; i++)
            doc = AutoTaskSessionList.Upsert(doc, Entry(run: $"20261127-0{i}0000", started: T0.AddHours(i)));
        var capped = AutoTaskSessionList.Cap(doc, 3);
        Assert.Equal(3, capped.Runs.Count);
        Assert.All(capped.Runs, r => Assert.True(r.Started >= T0.AddHours(2)));
    }

    [Fact]
    public void Defekte_Datei_ist_unlesbar_und_wird_beim_Schreiben_beiseitegelegt()
    {
        using var dir = new TempDir();
        var path = dir.Combine("task-sessions.json");
        File.WriteAllText(path, """{"runs":[""");
        var old = File.ReadAllBytes(path);
        Assert.True(AutoTaskSessionList.Read(path).Unreadable);
        Assert.True(AutoTaskSessionList.Update(path, d => AutoTaskSessionList.Upsert(d, Entry()), Wait, NewMutexName()));
        Assert.Equal(old, File.ReadAllBytes(path + ".defekt"));
        var doc = AutoTaskSessionList.Read(path);
        Assert.False(doc.Unreadable);
        Assert.Single(doc.Runs);
        Assert.False(doc.Backfilled);
    }

    [Fact]
    public void Dateifehler_legt_die_Liste_nicht_beiseite()
    {
        using var dir = new TempDir();
        var path = dir.Combine("task-sessions.json");
        var mutex = NewMutexName();
        Assert.True(AutoTaskSessionList.Update(path, d => AutoTaskSessionList.Upsert(d, Entry()), Wait, mutex));
        var before = File.ReadAllBytes(path);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(AutoTaskSessionList.Update(path, d => AutoTaskSessionList.Upsert(d, Entry(run: "20261127-090000")), Wait, mutex));
        }
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".defekt"));
        Assert.Single(AutoTaskSessionList.Read(path).Runs);
    }

    [Fact]
    public void Zu_grosse_Datei_ist_unlesbar()
    {
        using var dir = new TempDir();
        var path = dir.Combine("task-sessions.json");
        File.WriteAllText(path, """{"runs":[]}""");   // 11 Bytes
        Assert.Equal(11, new FileInfo(path).Length);
        var doc = AutoTaskSessionList.Read(path, maxBytes: 10);
        Assert.True(doc.Unreadable);
        Assert.Empty(doc.Runs);
        Assert.False(AutoTaskSessionList.Read(path, maxBytes: 11).Unreadable);
    }

    [Fact]
    public void Unbekannter_Zustand_faellt_als_Eintrag_weg()
    {
        using var dir = new TempDir();
        var path = dir.Combine("task-sessions.json");
        string One(string run, string state) =>
            $$"""{"sessionId":"{{Guid1()}}","taskId":"0000000a","runId":"{{run}}","name":"n","folder":"f","started":"2026-11-27T09:00:00+01:00","ended":null,"state":"{{state}}","costUsd":null,"seen":false}""";
        File.WriteAllText(path, $$"""{"version":1,"backfilled":false,"runs":[{{One("20261127-080000", "done")}},{{One("20261127-090000", "spaeter")}}]}""");
        var doc = AutoTaskSessionList.Read(path);
        Assert.False(doc.Unreadable);
        Assert.Single(doc.Runs);
    }

    [Fact]
    public void Zwei_Schreiber_verlieren_nichts()
    {
        using var dir = new TempDir();
        var path = dir.Combine("task-sessions.json");
        var mutex = NewMutexName();
        void Writer(string prefix)
        {
            for (var i = 0; i < 50; i++)
            {
                var e = Entry(run: $"{prefix}{i:D2}");
                Assert.True(AutoTaskSessionList.Update(path, d => AutoTaskSessionList.Upsert(d, e), Wait, mutex));
            }
        }
        var t1 = new Thread(() => Writer("20261127-1000"));
        var t2 = new Thread(() => Writer("20261127-2000"));
        t1.Start();
        t2.Start();
        t1.Join();
        t2.Join();
        Assert.Equal(100, AutoTaskSessionList.Read(path).Runs.Count);
    }

    [Fact]
    public void MergeBackfill_setzt_backfilled_und_behaelt_gesehen()
    {
        var a = Entry(run: "20261127-080000", seen: true);
        var c = Entry(run: "20261127-070000");
        var doc = AutoTaskSessionList.Upsert(AutoTaskSessionList.Upsert(AutoTaskSessionDocument.Empty, a), c);
        var aDone = a with { Seen = false, State = AutoTaskRunState.Done, Ended = T0.AddMinutes(1) };
        var b = Entry(run: "20261127-090000");
        var merged = AutoTaskSessionList.MergeBackfill(doc, [aDone, b]);
        Assert.True(merged.Backfilled);
        Assert.False(merged.Unreadable);
        Assert.Equal(new[] { "20261127-080000", "20261127-070000", "20261127-090000" }, merged.Runs.Select(r => r.RunId));
        var first = merged.Runs[0];
        Assert.True(first.Seen);
        Assert.Equal(AutoTaskRunState.Done, first.State);
        Assert.Equal(c, merged.Runs[1]);
        Assert.Equal(b, merged.Runs[2]);
    }

    [Fact]
    public void MergeBackfill_wie_Upsert_nacheinander()
    {
        var x = Entry(run: "20261127-080000", seen: true);
        var doc = AutoTaskSessionList.Upsert(AutoTaskSessionDocument.Empty, x);
        AutoTaskSessionEntry[] entries =
        [
            Entry(run: "20261127-090000"),
            x with { State = AutoTaskRunState.Error, Seen = false },
            Entry(run: "20261127-100000", session: "keine-guid"),
            Entry(run: "20261127-090000", seen: true, state: AutoTaskRunState.Done),
            Entry(run: "20261127-090000", task: "0000000b"),
        ];
        var expected = entries.Aggregate(doc, AutoTaskSessionList.Upsert) with { Backfilled = true };
        var merged = AutoTaskSessionList.MergeBackfill(doc, entries);
        Assert.Equal(expected.Runs, merged.Runs);
        Assert.True(merged.Backfilled);
    }

    [Fact]
    public void MergeBackfill_ohne_Eintraege_setzt_nur_backfilled()
    {
        var doc = AutoTaskSessionList.Upsert(AutoTaskSessionDocument.Empty, Entry());
        var merged = AutoTaskSessionList.MergeBackfill(doc, []);
        Assert.True(merged.Backfilled);
        Assert.Equal(doc.Runs, merged.Runs);
    }

    [Fact]
    public void Pfade_der_Liste()
    {
        using var dir = new TempDir();
        Assert.Equal(dir.Combine("task-runs", "task-sessions.json"), AutoTaskPaths.ForTesting(dir.Root).SessionsFile);
        var local = dir.Combine("Local");
        Assert.Equal(Path.Combine(local, "ClaudeCockpit", "task-runs", "task-sessions.json"),
            AutoTaskPaths.Default(dir.Combine("Roaming"), local).SessionsFile);
    }

    [Fact]
    public void Update_kappt_auch_nach_Bytes_die_aeltesten_fallen_weg()
    {
        using var dir = new TempDir();
        var path = dir.Combine("task-sessions.json");
        const long limit = 20_000;   // kleine Grenze statt 32 MiB: schreiben darf höchstens die Hälfte
        var folder = @"C:\Projekte\" + new string('Ü', 150);
        var entries = Enumerable.Range(0, 60).Select(i => Entry(run: "2026112" + (i % 10) + "-0" + i.ToString("00") + "000", started: T0.AddMinutes(i),
            session: Guid1()) with { Name = new string('ä', 80), Folder = folder }).ToList();

        Assert.True(AutoTaskSessionList.Update(path, d => AutoTaskSessionList.MergeBackfill(d, entries), Wait, NewMutexName(), limit));

        Assert.True(new FileInfo(path).Length <= limit / 2);
        var doc = AutoTaskSessionList.Read(path, limit, out var fileError);
        Assert.False(fileError);
        Assert.False(doc.Unreadable);
        Assert.NotEmpty(doc.Runs);
        Assert.True(doc.Runs.Count < entries.Count);
        var newest = entries.OrderByDescending(e => e.Started).Take(doc.Runs.Count).Select(e => e.RunId + e.SessionId).ToHashSet();
        Assert.All(doc.Runs, r => Assert.Contains(r.RunId + r.SessionId, newest));   // nur die jüngsten bleiben
        Assert.Contains(doc.Runs, r => r.Started == entries[^1].Started);
    }

    [Fact]
    public void Update_ohne_Ueberschreitung_laesst_alle_Eintraege()
    {
        using var dir = new TempDir();
        var path = dir.Combine("task-sessions.json");
        Assert.True(AutoTaskSessionList.Update(path, d => AutoTaskSessionList.Upsert(d, Entry()), Wait, NewMutexName(), 20_000));
        Assert.Single(AutoTaskSessionList.Read(path).Runs);
    }
}
