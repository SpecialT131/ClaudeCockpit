// AutoTaskSessionEntriesTests.cs – Einträge der Aufgabensitzungen aus Läufen (AutoTaskSessionEntries)
// Stand: 2026-11-28
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskSessionEntriesTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 9, 0, 0, TimeSpan.FromHours(1));
    private const string SessionA = "6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d";
    private const string SessionB = "11111111-2222-3333-4444-555555555555";

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static AutoTask Task1() => AutoTaskStoreTests.Sample(id: "0000000a", name: "Nachrichten");

    private static AutoTaskRunRecord Record(string run = "20261127-080000", AutoTaskRunState state = AutoTaskRunState.Done,
        DateTimeOffset? started = null, DateTimeOffset? ended = null) =>
        new("0000000a", run, null, false, true, started, ended, state, 0, null, null, null);

    private static AutoTaskOutcome Outcome(string? session, decimal? cost = null) =>
        new(AutoTaskRunState.Done, null, null, null, null, session, cost, null, null, null, [], [], null);

    private static string Init(string session) =>
        $$"""{"type":"system","subtype":"init","session_id":"{{session}}","model":"m"}""";

    [Fact]
    public void Started_nimmt_Name_und_Ordner_der_Aufgabe()
    {
        var task = Task1();
        var e = AutoTaskSessionEntries.Started(task, "20261127-080000", T0, SessionA)!;
        Assert.Equal(task.Name, e.Name);
        Assert.Equal(task.Folder, e.Folder);
        Assert.Equal(AutoTaskRunState.Running, e.State);
        Assert.Null(e.Ended);
        Assert.False(e.Seen);
        Assert.Equal(SessionA, e.SessionId);
        Assert.Null(AutoTaskSessionEntries.Started(task, "20261127-080000", T0, "abc"));
    }

    [Fact]
    public void Ended_bevorzugt_result_session_id_und_traegt_Kosten_und_Zustand()
    {
        var known = AutoTaskSessionEntries.Started(Task1(), "20261127-080000", T0, SessionA);
        var record = Record(state: AutoTaskRunState.ToolDenied, started: T0, ended: T0.AddMinutes(2));
        var e = AutoTaskSessionEntries.Ended(Task1(), known, record, Outcome(SessionB, 0.25m), seen: false)!;
        Assert.Equal(SessionB, e.SessionId);
        Assert.Equal(0.25m, e.CostUsd);
        Assert.Equal(AutoTaskRunState.ToolDenied, e.State);
        Assert.Equal(T0.AddMinutes(2), e.Ended);
        var fallback = AutoTaskSessionEntries.Ended(Task1(), known, record, Outcome(null), seen: false)!;
        Assert.Equal(SessionA, fallback.SessionId);
    }

    [Fact]
    public void Ended_ohne_Kennung_ist_null()
    {
        Assert.Null(AutoTaskSessionEntries.Ended(Task1(), null, Record(started: T0, ended: T0), Outcome(null), seen: false));
    }

    [Fact]
    public void Ended_einer_geloeschten_Aufgabe_behaelt_Name_und_Ordner()
    {
        var known = AutoTaskSessionEntries.Started(Task1(), "20261127-080000", T0, SessionA)! with { Seen = true };
        var e = AutoTaskSessionEntries.Ended(null, known, Record(started: T0, ended: T0), Outcome(null), seen: false)!;
        Assert.Equal(known.Name, e.Name);
        Assert.Equal(known.Folder, e.Folder);
        Assert.True(e.Seen);
        Assert.Null(AutoTaskSessionEntries.Ended(null, null, Record(started: T0, ended: T0), Outcome(SessionA), seen: false));
    }

    [Fact]
    public void ApplyEnded_ergaenzt_den_fruehen_Eintrag_auch_ohne_Kennung_im_Ergebnis()
    {
        var early = AutoTaskSessionEntries.Started(Task1(), "20261127-080000", T0, SessionA)! with { Seen = true };
        var other = AutoTaskSessionEntries.Started(Task1(), "20261127-090000", T0, SessionB)!;
        var doc = AutoTaskSessionList.Upsert(AutoTaskSessionList.Upsert(AutoTaskSessionDocument.Empty, early), other);
        var record = Record(state: AutoTaskRunState.Error, started: T0, ended: T0.AddMinutes(3));
        var result = AutoTaskSessionEntries.ApplyEnded(doc, Task1(), record, Outcome(null, 0.5m), seen: false);
        Assert.Equal(2, result.Runs.Count);
        var e = result.Runs.Single(r => r.RunId == "20261127-080000");
        Assert.Equal(SessionA, e.SessionId);
        Assert.Equal(AutoTaskRunState.Error, e.State);
        Assert.Equal(T0.AddMinutes(3), e.Ended);
        Assert.Equal(0.5m, e.CostUsd);
        Assert.True(e.Seen);
        Assert.Equal(other, result.Runs.Single(r => r.RunId == "20261127-090000"));
    }

    [Fact]
    public void ApplyEnded_einer_geloeschten_Aufgabe_nimmt_Name_und_Ordner_aus_der_Liste()
    {
        var early = AutoTaskSessionEntries.Started(Task1(), "20261127-080000", T0, SessionA)!;
        var doc = AutoTaskSessionList.Upsert(AutoTaskSessionDocument.Empty, early);
        var record = Record(state: AutoTaskRunState.Stopped, started: T0, ended: T0.AddMinutes(1));
        var e = Assert.Single(AutoTaskSessionEntries.ApplyEnded(doc, null, record, Outcome(SessionB), seen: true).Runs);
        Assert.Equal(early.Name, e.Name);
        Assert.Equal(early.Folder, e.Folder);
        Assert.Equal(SessionB, e.SessionId);
        Assert.Equal(AutoTaskRunState.Stopped, e.State);
        Assert.True(e.Seen);
    }

    [Fact]
    public void ApplyEnded_ohne_Kennung_und_ohne_Eintrag_laesst_die_Liste_gleich()
    {
        var other = AutoTaskSessionEntries.Started(Task1(), "20261127-090000", T0, SessionB)!;
        var doc = AutoTaskSessionList.Upsert(AutoTaskSessionDocument.Empty, other);
        var record = Record(started: T0, ended: T0.AddMinutes(1));
        Assert.Same(doc, AutoTaskSessionEntries.ApplyEnded(doc, Task1(), record, Outcome(null), seen: false));
        Assert.Same(doc, AutoTaskSessionEntries.ApplyEnded(doc, null, record, Outcome(SessionA), seen: false));
        var added = AutoTaskSessionEntries.ApplyEnded(AutoTaskSessionDocument.Empty, Task1(), record, Outcome(SessionA), seen: false);
        Assert.Equal(SessionA, Assert.Single(added.Runs).SessionId);
    }

    [Fact]
    public void Backfill_nimmt_beendete_Laeufe_mit_Kennung_und_gesehen()
    {
        var paths = AutoTaskPaths.ForTesting(_dir.Root);
        var task = Task1();
        void Make(string stamp, AutoTaskRunRecord rec, string? output, bool seen)
        {
            var folder = Path.Combine(paths.RunsRoot, task.Id, stamp);
            Directory.CreateDirectory(folder);
            rec.Write(folder);
            if (output is not null) File.WriteAllText(Path.Combine(folder, AutoTaskRunFolders.OutputFile), output);
            if (seen) File.WriteAllBytes(Path.Combine(folder, AutoTaskRunFolders.SeenFile), []);
        }
        Make("20261127-080000", Record("20261127-080000", started: T0, ended: T0.AddMinutes(1)), Init(SessionA) + "\n", seen: true);
        Make("20261127-090000", Record("20261127-090000", started: T0, ended: T0.AddMinutes(1)), Init(SessionB) + "\n", seen: false);
        Make("20261127-100000", Record("20261127-100000", AutoTaskRunState.Running, started: T0), Init(Guid.NewGuid().ToString()) + "\n", seen: false);
        Make("20261127-110000", Record("20261127-110000", started: T0, ended: T0.AddMinutes(1)), null, seen: false);

        var entries = AutoTaskSessionEntries.Backfill(paths, [task], CancellationToken.None);
        Assert.Equal(2, entries.Count);
        Assert.True(entries.Single(e => e.RunId == "20261127-080000").Seen);
        Assert.False(entries.Single(e => e.RunId == "20261127-090000").Seen);
        Assert.Equal(SessionB, entries.Single(e => e.RunId == "20261127-090000").SessionId);
    }

    private static AutoTaskSessionEntry Open(string session, string run) =>
        new(session, "0000000a", run, "Nachrichten", @"C:\Projekte\A", T0, null, AutoTaskRunState.Running, null, false);

    [Fact]
    public void CloseOpen_schliesst_mit_run_json_fehlenden_Ordner_als_aborted_und_laesst_aktive_und_laufende()
    {
        var paths = AutoTaskPaths.ForTesting(_dir.Root);
        var task = Task1();
        void Make(string stamp, AutoTaskRunRecord rec, string? output)
        {
            var folder = Path.Combine(paths.RunsRoot, task.Id, stamp);
            Directory.CreateDirectory(folder);
            rec.Write(folder);
            if (output is not null) File.WriteAllText(Path.Combine(folder, AutoTaskRunFolders.OutputFile), output);
        }
        var s3 = "22222222-2222-3333-4444-555555555555";
        var s4 = "33333333-2222-3333-4444-555555555555";
        var s5 = "44444444-2222-3333-4444-555555555555";
        Make("20261127-080000", Record("20261127-080000", AutoTaskRunState.Error, started: T0, ended: T0.AddMinutes(2)), Init(SessionA) + "\n");
        Make("20261127-100000", Record("20261127-100000", AutoTaskRunState.Running, started: T0), Init(s4) + "\n");
        Make("20261127-110000", Record("20261127-110000", AutoTaskRunState.Running, started: T0), Init(s5) + "\n");
        var doc = new AutoTaskSessionDocument([Open(SessionA, "20261127-080000"), Open(SessionB, "20261127-090000"), Open(s3, "20261127-100000"),
            Open(s4, "20261127-100000") with { TaskId = "../x" }, Open(s5, "20261127-110000")], true, false);
        var now = T0.AddDays(3);

        var result = AutoTaskSessionEntries.CloseOpen(doc, paths, e => e.SessionId == s3, now);

        var a = result.Runs.Single(r => r.SessionId == SessionA);
        Assert.Equal(AutoTaskRunState.Error, a.State);   // mit run.json abgeschlossen
        Assert.Equal(T0.AddMinutes(2), a.Ended);
        var b = result.Runs.Single(r => r.SessionId == SessionB);
        Assert.Equal(AutoTaskRunState.Aborted, b.State);   // Ordner fehlt
        Assert.Equal(now, b.Ended);
        Assert.Null(result.Runs.Single(r => r.SessionId == s3).Ended);   // aktiv
        Assert.Equal(AutoTaskRunState.Aborted, result.Runs.Single(r => r.SessionId == s4).State);   // ungültige Aufgabenkennung
        Assert.Null(result.Runs.Single(r => r.SessionId == s5).Ended);   // run.json ohne Ende bleibt
        Assert.Equal(5, result.Runs.Count);
    }

    [Fact]
    public void CloseOpen_ohne_offene_Eintraege_gibt_dieselbe_Instanz()
    {
        var paths = AutoTaskPaths.ForTesting(_dir.Root);
        var doc = new AutoTaskSessionDocument([Open(SessionA, "20261127-080000") with { Ended = T0, State = AutoTaskRunState.Done }], true, false);
        Assert.Same(doc, AutoTaskSessionEntries.CloseOpen(doc, paths, _ => false, T0));
    }
}
