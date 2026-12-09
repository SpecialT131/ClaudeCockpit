// AutoTaskRunFoldersTests.cs – Datensatz eines Laufs (run.json), Ablage der Laufordner und Pfade der Aufgaben
// Stand: 2026-11-18
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskRunFoldersTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 17, 9, 0, 0, TimeSpan.FromHours(1));
    private const string TaskId = "0000000a";

    private static string[] TmpFiles(TempDir dir) => Directory.GetFiles(dir.Root, "*.tmp", SearchOption.AllDirectories);

    private static AutoTaskRunRecord Record(string runId) => new(
        TaskId, runId, Scheduled: T0, CatchUp: true, Manual: false, Started: T0.AddSeconds(2), Ended: null,
        State: AutoTaskRunState.Running, ExitCode: null, Pid: 4242, ProcessCreatedUtcTicks: 639_000_000_000_000_000,
        Detail: null);

    [Fact]
    public void Run_json_atomar_und_lesbar()
    {
        using var dir = new TempDir();
        var folder = AutoTaskRunFolders.NewRunFolder(dir.Combine("task-runs"), TaskId, T0);
        var running = Record(Path.GetFileName(folder));

        running.Write(folder);

        Assert.Equal(running, AutoTaskRunRecord.Read(folder));
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, AutoTaskRunFolders.RunFile)))!;
        Assert.Equal("running", (string)node["state"]!);
        Assert.Equal(TaskId, (string)node["taskId"]!);
        Assert.Equal("2026-11-17T09:00:00+01:00", (string)node["scheduled"]!);
        Assert.Equal(639_000_000_000_000_000L, (long)node["processCreatedUtcTicks"]!);
        Assert.Null(node["ended"]);

        // Hält ein anderes Cockpit die Datei offen, wirft Write (gemessen 2026-11-17, Windows 11 Build 26200, NTFS:
        // UnauthorizedAccessException) oder ersetzt sie (anderes Betriebssystem oder Dateisystem). Beides gilt; danach ist
        // run.json lesbar – die alte oder die neue Fassung, nie eine halbe –, und keine temporäre Datei bleibt liegen.
        var done = running with
        {
            Ended = T0.AddMinutes(3), State = AutoTaskRunState.Done, ExitCode = 0, Detail = "Größe „ok“\nzweite Zeile",
        };
        var path = Path.Combine(folder, AutoTaskRunFolders.RunFile);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            var error = Xunit.Record.Exception(() => done.Write(folder));
            Assert.True(error is null or IOException or UnauthorizedAccessException, error?.ToString());
            var read = AutoTaskRunRecord.Read(folder);
            Assert.True(read == running || read == done, "run.json ist weder die alte noch die neue Fassung ganz");
        }
        Assert.Empty(TmpFiles(dir));
        done.Write(folder);                                           // Leser fertig: Ersetzen gelingt
        Assert.Equal(done, AutoTaskRunRecord.Read(folder));
        Assert.Empty(TmpFiles(dir));

        // Jeder Zustand und Werte ohne Angabe.
        foreach (var state in Enum.GetValues<AutoTaskRunState>())
        {
            var r = new AutoTaskRunRecord(TaskId, "x", null, false, true, null, null, state, null, null, null, null);
            r.Write(folder);
            Assert.Equal(r, AutoTaskRunRecord.Read(folder));
        }
        Assert.Equal(
            ["waiting", "running", "done", "toolDenied", "quotaExhausted", "error", "budgetLimit", "timeLimit", "stopped", "aborted"],
            Enum.GetValues<AutoTaskRunState>().Select(s =>
            {
                new AutoTaskRunRecord(TaskId, "x", null, false, false, null, null, s, null, null, null, null).Write(folder);
                return (string)JsonNode.Parse(File.ReadAllText(path))!["state"]!;
            }));

        // Fehlt, kaputt, fremder Zustand, falscher Typ, zu groß: null.
        Assert.Null(AutoTaskRunRecord.Read(dir.Combine("fehlt")));
        foreach (var bad in new[]
                 {
                     "{kaputt", "[]", """{"taskId":"0000000a"}""",
                     """{"taskId":"0000000a","\ud800":1}""",      // Schlüssel mit einzelnem Ersatzzeichen
                     File.ReadAllText(path).Replace("\"aborted\"", "\"unbekannt\""),
                     File.ReadAllText(path).Replace("\"manual\": false", "\"manual\": 1"),
                     File.ReadAllText(path) + new string(' ', 1024 * 1024),
                 })
        {
            File.WriteAllText(path, bad);
            Assert.Null(AutoTaskRunRecord.Read(folder));
        }
    }

    [Fact]
    public void ListRuns_neueste_zuerst()
    {
        using var dir = new TempDir();
        var root = dir.Combine("task-runs");
        var middle = AutoTaskRunFolders.NewRunFolder(root, TaskId, T0.AddHours(1));
        var oldest = AutoTaskRunFolders.NewRunFolder(root, TaskId, T0);
        var newest = AutoTaskRunFolders.NewRunFolder(root, TaskId, T0.AddDays(1));
        // Fremdes im Ordner der Aufgabe zählt nicht.
        Directory.CreateDirectory(Path.Combine(root, TaskId, "notizen"));
        Directory.CreateDirectory(Path.Combine(root, TaskId, "20261117-0800"));
        Directory.CreateDirectory(Path.Combine(root, TaskId, "20261117-080000-1"));
        File.WriteAllText(Path.Combine(root, TaskId, "20261119-080000"), "");

        Assert.Equal([newest, middle, oldest], AutoTaskRunFolders.ListRuns(root, TaskId));
        // Ordnername in UTC: 09:00 +01:00 = 08:00 UTC.
        Assert.Equal(Path.Combine(root, TaskId, "20261117-080000"), oldest);
        Assert.Equal("20261118-080000", Path.GetFileName(newest));
        Assert.Empty(AutoTaskRunFolders.ListRuns(root, "0000000b"));
        Assert.Empty(AutoTaskRunFolders.ListRuns(dir.Combine("fehlt"), TaskId));
    }

    [Fact]
    public void Gleiche_Sekunde_bekommt_Zusatz()
    {
        using var dir = new TempDir();
        var root = dir.Combine("task-runs");

        var created = Enumerable.Range(0, 11)
            .Select(i => AutoTaskRunFolders.NewRunFolder(root, TaskId, T0.AddMilliseconds(i * 50)))
            .ToArray();

        Assert.Equal(["20261117-080000", "20261117-080000-2", "20261117-080000-3"], created.Take(3).Select(Path.GetFileName));
        Assert.Equal("20261117-080000-11", Path.GetFileName(created[^1]));
        Assert.All(created, f => Assert.True(Directory.Exists(f)));
        // Neueste zuerst, auch -10 und -11 vor -9 (Zahl, nicht Text).
        Assert.Equal(Enumerable.Reverse(created), AutoTaskRunFolders.ListRuns(root, TaskId));
        var later = AutoTaskRunFolders.NewRunFolder(root, TaskId, T0.AddSeconds(1));
        Assert.Equal(later, AutoTaskRunFolders.ListRuns(root, TaskId)[0]);
    }

    [Fact]
    public void Start_aus_der_Laufkennung()
    {
        // Der Name ist der Start in UTC auf die Sekunde; der Zusatz derselben Sekunde ändert ihn nicht.
        var start = new DateTimeOffset(2026, 11, 17, 8, 0, 5, TimeSpan.Zero);
        Assert.Equal(start, AutoTaskRunFolders.StartOf("20261117-080005"));
        Assert.Equal(TimeSpan.Zero, AutoTaskRunFolders.StartOf("20261117-080005")!.Value.Offset);
        Assert.Equal(start, AutoTaskRunFolders.StartOf("20261117-080005-2"));
        Assert.Equal(start, AutoTaskRunFolders.StartOf("20261117-080005-11"));
        // Derselbe Name wie beim Anlegen, auch mit Bruchteilen und anderem Offset.
        using var dir = new TempDir();
        var folder = AutoTaskRunFolders.NewRunFolder(dir.Combine("task-runs"), TaskId, T0.AddMilliseconds(5_300));
        Assert.Equal(new DateTimeOffset(2026, 11, 17, 8, 0, 5, TimeSpan.Zero), AutoTaskRunFolders.StartOf(Path.GetFileName(folder)));
        // Keine Laufkennung: null.
        foreach (var bad in new[] { null, "", "20261117-08000", "20261317-080005", "20261117-080005-1", "20261117-080005-02", "x" })
            Assert.Null(AutoTaskRunFolders.StartOf(bad));
    }

    [Fact]
    public void Start_nur_fuer_vorhandene_Laeufe_dieser_Aufgabe()
    {
        using var dir = new TempDir();
        var root = dir.Combine("task-runs");
        var folder = AutoTaskRunFolders.NewRunFolder(root, TaskId, T0.AddMilliseconds(5_300));
        var runId = Path.GetFileName(folder);
        var now = T0.AddHours(1);
        // Vorhanden und nicht in der Zukunft: der Start aus der Kennung.
        Assert.Equal(new DateTimeOffset(2026, 11, 17, 8, 0, 5, TimeSpan.Zero), AutoTaskRunFolders.StartOfExisting(root, TaskId, runId, now));
        // Fehlender Lauf (gültige Form, nie angelegt), auch einer in der Zukunft.
        Assert.Null(AutoTaskRunFolders.StartOfExisting(root, TaskId, "20261117-080006", now));
        Assert.Null(AutoTaskRunFolders.StartOfExisting(root, TaskId, "29991231-235959", now));
        // Lauf einer anderen Aufgabe.
        var other = AutoTaskRunFolders.NewRunFolder(root, "0000000b", T0.AddMinutes(1));
        Assert.Null(AutoTaskRunFolders.StartOfExisting(root, TaskId, Path.GetFileName(other), now));
        // Vorhanden, aber nach „jetzt“: unbekannt.
        Assert.Null(AutoTaskRunFolders.StartOfExisting(root, TaskId, runId, T0.AddHours(-2)));
        // Keine Laufkennung, ohne Kennung.
        Assert.Null(AutoTaskRunFolders.StartOfExisting(root, TaskId, "x", now));
        Assert.Null(AutoTaskRunFolders.StartOfExisting(root, TaskId, null, now));
    }

    [Fact]
    public void Prune_behaelt_die_neuesten_und_aktive()
    {
        using var dir = new TempDir();
        var root = dir.Combine("task-runs");
        var runs = Enumerable.Range(0, 6).Select(i => AutoTaskRunFolders.NewRunFolder(root, TaskId, T0.AddHours(i))).ToArray();
        foreach (var run in runs) File.WriteAllText(Path.Combine(run, AutoTaskRunFolders.OutputFile), "{}");
        var other = AutoTaskRunFolders.NewRunFolder(root, "0000000b", T0);
        // runs[5] ist der neueste; aktiv sind der älteste und der dritte von oben.
        var active = new HashSet<string> { runs[0], runs[3] };

        var deleted = AutoTaskRunFolders.Prune(root, TaskId, 2, active.Contains);

        Assert.Equal(2, deleted);
        Assert.Equal([runs[5], runs[4], runs[3], runs[0]], AutoTaskRunFolders.ListRuns(root, TaskId));
        Assert.False(Directory.Exists(runs[1]));
        Assert.True(Directory.Exists(other));                         // andere Aufgabe unberührt

        // Ein Ordner, der sich nicht löschen lässt, zählt nicht und wirft nicht.
        var blocked = Path.Combine(runs[3], AutoTaskRunFolders.OutputFile);
        using (new FileStream(blocked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(2, AutoTaskRunFolders.Prune(root, TaskId, 1, _ => false));   // runs[4] und runs[0]; runs[3] bleibt
        }
        Assert.Equal(runs[5], AutoTaskRunFolders.ListRuns(root, TaskId)[0]);
        Assert.Equal(0, AutoTaskRunFolders.Prune(dir.Combine("fehlt"), TaskId, 1, _ => false));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunFolders.Prune(root, TaskId, 0, _ => false));
    }

    [Fact]
    public void Seen_Datei()
    {
        using var dir = new TempDir();
        var folder = AutoTaskRunFolders.NewRunFolder(dir.Combine("task-runs"), TaskId, T0);

        Assert.False(AutoTaskRunFolders.IsSeen(folder));
        AutoTaskRunFolders.MarkSeen(folder);
        Assert.True(AutoTaskRunFolders.IsSeen(folder));
        Assert.Equal(0, new FileInfo(Path.Combine(folder, AutoTaskRunFolders.SeenFile)).Length);
        AutoTaskRunFolders.MarkSeen(folder);                           // zweimal: kein Fehler
        Assert.True(AutoTaskRunFolders.IsSeen(folder));

        // Ein gelöschter Laufordner wird nicht neu angelegt, und es gibt keine Ausnahme.
        var gone = dir.Combine("task-runs", TaskId, "20200101-000000");
        AutoTaskRunFolders.MarkSeen(gone);
        Assert.False(Directory.Exists(gone));
        Assert.False(AutoTaskRunFolders.IsSeen(gone));
        Assert.Equal(("run.json", "output.jsonl", "stderr.log", "seen"),
                     (AutoTaskRunFolders.RunFile, AutoTaskRunFolders.OutputFile, AutoTaskRunFolders.ErrorFile, AutoTaskRunFolders.SeenFile));
    }

    [Fact]
    public void Kennung_mit_Pfadteilen_wird_abgelehnt()
    {
        using var dir = new TempDir();
        var root = dir.Combine("task-runs");

        foreach (var id in new[] { "..", @"..\..\x", "ABCDEF12", "requests", "" })
        {
            Assert.Throws<ArgumentException>(() => AutoTaskRunFolders.NewRunFolder(root, id, T0));
            Assert.Throws<ArgumentException>(() => AutoTaskRunFolders.ListRuns(root, id));
            Assert.Throws<ArgumentException>(() => AutoTaskRunFolders.Prune(root, id, 1, _ => false));
        }
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void Find_sucht_den_Lauf_nur_unter_den_Laufordnern()   // Hinweis (a)
    {
        using var dir = new TempDir();
        var root = dir.Combine("task-runs");
        var first = AutoTaskRunFolders.NewRunFolder(root, TaskId, T0);
        var second = AutoTaskRunFolders.NewRunFolder(root, TaskId, T0);   // gleiche Sekunde: -2
        Directory.CreateDirectory(Path.Combine(root, TaskId, "kein-lauf"));
        var runId = Path.GetFileName(first);

        Assert.Equal(first, AutoTaskRunFolders.Find(root, TaskId, runId));
        Assert.Equal(second, AutoTaskRunFolders.Find(root, TaskId, runId + "-2"));
        Assert.Null(AutoTaskRunFolders.Find(root, TaskId, "20261117-090000"));   // gibt es nicht
        Assert.Null(AutoTaskRunFolders.Find(root, TaskId, "kein-lauf"));         // kein Laufordner
        Assert.Null(AutoTaskRunFolders.Find(root, TaskId, @"..\0000000a\" + runId));
        Assert.Null(AutoTaskRunFolders.Find(root, TaskId, runId.ToUpperInvariant() + " "));
        Assert.Null(AutoTaskRunFolders.Find(root, "0000000b", runId));           // andere Aufgabe, kein Ordner
        Assert.Throws<ArgumentException>(() => AutoTaskRunFolders.Find(root, @"..\x", runId));
    }

    [Fact]
    public void Unfinished_nennt_die_Laeufe_ohne_Ende()   // Hinweis (b)
    {
        using var dir = new TempDir();
        var root = dir.Combine("task-runs");
        Assert.Empty(AutoTaskRunFolders.Unfinished(root, TaskId));   // Ordner fehlt
        var ended = AutoTaskRunFolders.NewRunFolder(root, TaskId, T0);
        var done = Record(Path.GetFileName(ended)) with { Ended = T0.AddMinutes(3), State = AutoTaskRunState.Done, ExitCode = 0 };
        done.Write(ended);
        var running = AutoTaskRunFolders.NewRunFolder(root, TaskId, T0.AddMinutes(5));
        Record(Path.GetFileName(running)).Write(running);
        var broken = AutoTaskRunFolders.NewRunFolder(root, TaskId, T0.AddMinutes(9));
        File.WriteAllText(Path.Combine(broken, AutoTaskRunFolders.RunFile), "{kaputt");

        var open = AutoTaskRunFolders.Unfinished(root, TaskId);
        Assert.Equal([Path.GetFileName(running)], open.Select(r => r.RunId));
    }

    [Fact]
    public void DeleteTask_loescht_den_Ordner_der_Aufgabe_ganz()
    {
        using var dir = new TempDir();
        var root = dir.Combine("task-runs");
        Assert.True(AutoTaskRunFolders.DeleteTask(root, TaskId));   // fehlt: nichts zu tun
        var run = AutoTaskRunFolders.NewRunFolder(root, TaskId, T0);
        File.WriteAllText(Path.Combine(run, AutoTaskRunFolders.OutputFile), "x\n");
        var other = AutoTaskRunFolders.NewRunFolder(root, "0000000b", T0);

        // Eine offene Datei (ein Lauf schreibt noch): nicht gelöscht, false; danach gelingt es.
        using (new FileStream(Path.Combine(run, AutoTaskRunFolders.OutputFile), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(AutoTaskRunFolders.DeleteTask(root, TaskId));
        Assert.True(AutoTaskRunFolders.DeleteTask(root, TaskId));
        Assert.False(Directory.Exists(Path.Combine(root, TaskId)));
        Assert.True(Directory.Exists(other));   // andere Aufgaben bleiben
        Assert.Throws<ArgumentException>(() => AutoTaskRunFolders.DeleteTask(root, ".."));
        Assert.Throws<ArgumentException>(() => AutoTaskRunFolders.DeleteTask(root, ""));
    }

    [Fact]
    public void ForTesting_liegt_ganz_im_Ordner_und_hat_eigenen_Mutex()
    {
        using var dir = new TempDir();
        var folder = dir.Combine("s6-k", "daten");

        var paths = AutoTaskPaths.ForTesting(folder);

        Assert.True(paths.Testing);
        foreach (var p in new[] { paths.TasksFile, paths.RunsRoot, paths.RequestsFolder, paths.NoticesFile })
            Assert.StartsWith(folder + Path.DirectorySeparatorChar, p, StringComparison.Ordinal);
        Assert.Equal(Path.Combine(folder, "tasks.json"), paths.TasksFile);
        Assert.Equal(Path.Combine(paths.RunsRoot, "requests"), paths.RequestsFolder);
        Assert.Equal(Path.Combine(paths.RunsRoot, "notices.json"), paths.NoticesFile);
        Assert.Matches(@"^Local\\ClaudeCockpit\.AutoTaskRunner\.[0-9a-f]{8}$", paths.RunnerMutexName);
        // Derselbe Ordner (andere Schreibweise) ergibt denselben Mutex, ein anderer einen anderen.
        Assert.Equal(paths.RunnerMutexName, AutoTaskPaths.ForTesting(folder.ToUpperInvariant() + @"\").RunnerMutexName);
        Assert.NotEqual(paths.RunnerMutexName, AutoTaskPaths.ForTesting(dir.Combine("anderer")).RunnerMutexName);
        Assert.Throws<ArgumentException>(() => AutoTaskPaths.ForTesting(@"relativ\ordner"));

        var standard = AutoTaskPaths.Default(@"C:\Users\Owner\AppData\Roaming", @"C:\Users\Owner\AppData\Local");
        Assert.Equal(new AutoTaskPaths(
            @"C:\Users\Owner\AppData\Roaming\ClaudeCockpit\tasks.json",
            @"C:\Users\Owner\AppData\Local\ClaudeCockpit\task-runs",
            @"C:\Users\Owner\AppData\Local\ClaudeCockpit\task-runs\requests",
            @"C:\Users\Owner\AppData\Local\ClaudeCockpit\task-runs\notices.json",
            @"Local\ClaudeCockpit.AutoTaskRunner",
            false), standard);
        Assert.NotEqual(standard.RunnerMutexName, paths.RunnerMutexName);
        Assert.Equal(AutoTaskStore.DefaultPath(@"C:\Users\Owner\AppData\Roaming"), standard.TasksFile);
    }
}
