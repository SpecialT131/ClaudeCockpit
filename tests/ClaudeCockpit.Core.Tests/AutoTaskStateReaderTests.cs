// AutoTaskStateReaderTests.cs – Zustand des Fensters „Aufgaben“ aus den Dateien (AutoTaskStateReader)
// Zweck: Der Host
//        liest tasks.json, die Laufordner, run.json, „seen“, die Ausgabe beendeter Läufe (einmal, dann aus dem
//        Zwischenspeicher – sie ändert sich nach dem Ende nicht mehr) bzw. das letzte Werkzeug laufender Läufe, queue.json
//        (nur mit Ausführer), die Zahl der verpassten Termine (je Aufgabe zwischengespeichert, neu bei geänderter Aufgabe
//        oder nach einer Minute) und den geerbten Freigabemodus je Ordner (nur bei „Wie deine Sitzungen“, je Ordner
//        höchstens einmal je Minute). Dazu Detail und „Im Gespräch fortsetzen“ eines Laufs. Alles in Temp-Ordnern über
//        AutoTaskPaths.ForTesting, nie die echten Orte. der Zwischenspeicher je Ordner bleibt
//        begrenzt.
// Stand: 2026-12-02
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskStateReaderTests : IDisposable
{
    private const string Session = "6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d";
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 10, 0, 0, TimeSpan.FromHours(1));
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private const string Init =
        """{"type":"system","subtype":"init","cwd":"C:\\Prüfung","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d","tools":["Read"],"mcp_servers":[],"model":"claude-pruef-1","permissionMode":"default","uuid":"u-2"}""";

    private static string Tool(string name) =>
        $$$"""{"type":"assistant","message":{"model":"claude-pruef-1","id":"msg_1","type":"message","role":"assistant","content":[{"type":"tool_use","id":"toolu_1","name":"{{{name}}}","input":{},"caller":{"type":"direct"}}],"stop_reason":null},"parent_tool_use_id":null,"session_id":"{{{Session}}}","uuid":"u-4"}""";

    private static string Result(string text) =>
        """{"type":"result","subtype":"success","is_error":false,"duration_ms":252000,"total_cost_usd":0.21,"permission_denials":[],"session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d","result":""" +
        System.Text.Json.JsonSerializer.Serialize(text) + "}";

    private readonly TempDir _dir = new();
    private readonly AutoTaskPaths _paths;

    public AutoTaskStateReaderTests() => _paths = AutoTaskPaths.ForTesting(_dir.Root);

    public void Dispose() => _dir.Dispose();

    private void SaveTasks(params AutoTask[] tasks) =>
        Assert.NotNull(AutoTaskStore.Update(_paths.TasksFile, _ => tasks, TimeSpan.FromSeconds(30),
                                            @"Local\ClaudeCockpit.Tests.AutoTasks." + Guid.NewGuid().ToString("N")));

    /// <summary>Lauf anlegen: run.json (beendet mit Ende, sonst „läuft“) und output.jsonl aus den Zeilen.</summary>
    private string AddRun(string taskId, DateTimeOffset start, bool ended, params string[] output)
    {
        var folder = AutoTaskRunFolders.NewRunFolder(_paths.RunsRoot, taskId, start);
        WriteRun(folder, taskId, start, ended);
        File.WriteAllText(Path.Combine(folder, AutoTaskRunFolders.OutputFile), string.Concat(output.Select(l => l + "\n")));
        return folder;
    }

    private static void WriteRun(string folder, string taskId, DateTimeOffset start, bool ended, string? runId = null) =>
        new AutoTaskRunRecord(taskId, runId ?? Path.GetFileName(folder), Scheduled: null, CatchUp: false, Manual: true, start,
            ended ? start.AddMinutes(4) : null, ended ? AutoTaskRunState.Done : AutoTaskRunState.Running, ended ? 0 : null,
            Pid: 4711, ProcessCreatedUtcTicks: 638_000_000_000_000_000, Detail: null).Write(folder);

    private static AutoTaskReaderProbe Probe() => new();

    private sealed class AutoTaskReaderProbe
    {
        public int MissedCalls;
        public List<string> PermissionCalls { get; } = [];
        public int Missed(AutoTask task, DateTimeOffset now, TimeZoneInfo zone)
        {
            MissedCalls++;
            return 2;
        }
        public PermissionDefault? Permission(string folder)
        {
            PermissionCalls.Add(folder);
            return new PermissionDefault("bypassPermissions", PermissionDefaults.SourceUser, null);
        }
    }

    private AutoTaskStateReader Reader(AutoTaskReaderProbe probe) => new(_paths, probe.Permission, probe.Missed);

    [Fact]
    public void Ergebnis_beendeter_Laeufe_einmal_laufende_jedes_Mal()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        var ended = AddRun("0000000a", Now.AddHours(-2), ended: true, Init, Result("Fertig: alles gut\nZweite Zeile"));
        var running = AddRun("0000000a", Now.AddMinutes(-1), ended: false, Init, Tool("Read"));
        var reader = Reader(Probe());

        var first = reader.Read(AutoTaskRunnerState.Self, Now, Zone);
        Assert.True(first.AnyRunning);
        var runs = first.View.Tasks.Single().Runs;
        Assert.Equal([Path.GetFileName(running), Path.GetFileName(ended)], runs.Select(r => r.RunId));
        Assert.Equal("running", runs[0].State);
        Assert.Equal("Read", runs[0].LastTool);
        Assert.Equal("Fertig: alles gut", runs[1].Summary);
        Assert.Equal(0.21m, runs[1].CostUsd);
        Assert.Equal(252000, runs[1].DurationMs);

        // Die Ausgabe eines beendeten Laufs ändert sich nicht mehr: aus dem Zwischenspeicher (nicht neu gelesen).
        File.WriteAllText(Path.Combine(ended, AutoTaskRunFolders.OutputFile), Result("Anders") + "\n");
        // Der laufende Lauf wird jedes Mal gelesen.
        File.AppendAllText(Path.Combine(running, AutoTaskRunFolders.OutputFile), Tool("WebFetch") + "\n");
        var second = reader.Read(AutoTaskRunnerState.Self, Now.AddSeconds(2), Zone).View.Tasks.Single().Runs;
        Assert.Equal("Fertig: alles gut", second[1].Summary);
        Assert.Equal("WebFetch", second[0].LastTool);

        // Endet er, kommt sein Ergebnis.
        File.AppendAllText(Path.Combine(running, AutoTaskRunFolders.OutputFile), Result("Neu fertig") + "\n");
        WriteRun(running, "0000000a", Now.AddMinutes(-1), ended: true);
        var third = reader.Read(AutoTaskRunnerState.Self, Now.AddSeconds(4), Zone);
        Assert.False(third.AnyRunning);
        Assert.Equal("Neu fertig", third.View.Tasks.Single().Runs[0].Summary);
        Assert.Equal("done", third.View.Tasks.Single().Runs[0].State);
    }

    [Fact]
    public void Gesehen_wird_geprueft_bis_es_gesehen_ist()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        var ended = AddRun("0000000a", Now.AddHours(-2), ended: true, Init, Result("Fertig"));
        var reader = Reader(Probe());
        Assert.False(reader.Read(AutoTaskRunnerState.Self, Now, Zone).View.Tasks.Single().Runs.Single().Seen);
        AutoTaskRunFolders.MarkSeen(ended);
        Assert.True(reader.Read(AutoTaskRunnerState.Self, Now, Zone).View.Tasks.Single().Runs.Single().Seen);
    }

    [Fact]
    public void Lauf_mit_fremder_Kennung_in_run_json_wird_uebergangen()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        var folder = AddRun("0000000a", Now.AddHours(-2), ended: true, Init, Result("Fertig"));
        WriteRun(folder, "0000000b", Now.AddHours(-2), ended: true);   // run.json einer anderen Aufgabe
        var other = AddRun("0000000a", Now.AddHours(-1), ended: true, Init, Result("Fertig"));
        WriteRun(other, "0000000a", Now.AddHours(-1), ended: true, runId: "20261117-000000");   // anderer Name
        Assert.Empty(Reader(Probe()).Read(AutoTaskRunnerState.Self, Now, Zone).View.Tasks.Single().Runs);
    }

    [Fact]
    public void Verpasst_je_Aufgabe_zwischengespeichert()
    {
        var task = AutoTaskStoreTests.Sample();
        SaveTasks(task, AutoTaskStoreTests.Sample("0000000b", "Pausiert") with { Active = false });
        var probe = Probe();
        var reader = Reader(probe);

        var view = reader.Read(AutoTaskRunnerState.Self, Now, Zone).View;
        Assert.Equal(1, probe.MissedCalls);   // nur die aktive Aufgabe
        Assert.Equal(2, view.Tasks[0].Missed);
        Assert.Equal(0, view.Tasks[1].Missed);
        Assert.NotNull(view.Tasks[0].MissedNote);

        reader.Read(AutoTaskRunnerState.Self, Now.AddSeconds(30), Zone);
        Assert.Equal(1, probe.MissedCalls);   // innerhalb einer Minute: zwischengespeichert
        reader.Read(AutoTaskRunnerState.Self, Now.AddSeconds(61), Zone);
        Assert.Equal(2, probe.MissedCalls);   // nach einer Minute neu

        SaveTasks(task with { LastScheduledRun = Now }, AutoTaskStoreTests.Sample("0000000b", "Pausiert") with { Active = false });
        reader.Read(AutoTaskRunnerState.Self, Now.AddSeconds(62), Zone);
        Assert.Equal(3, probe.MissedCalls);   // Aufgabe geändert: sofort neu
    }

    [Fact]
    public void Geerbter_Modus_je_Ordner_hoechstens_einmal_je_Minute()
    {
        var a = AutoTaskStoreTests.Sample("0000000a", "Eins");
        var b = AutoTaskStoreTests.Sample("0000000b", "Zwei");
        var c = AutoTaskStoreTests.Sample("0000000c", "Drei") with { Approval = ApprovalMode.Default };
        SaveTasks(a, b, c);
        var probe = Probe();
        var reader = Reader(probe);

        var view = reader.Read(AutoTaskRunnerState.Self, Now, Zone).View;
        Assert.Equal([a.Folder], probe.PermissionCalls);   // ein Ordner, nur für „Wie deine Sitzungen“
        Assert.Equal("bei dir: volle Rechte ohne Rückfrage (bypassPermissions)", view.Tasks[0].InheritedMode);
        Assert.Equal(view.Tasks[0].InheritedMode, view.Tasks[1].InheritedMode);
        Assert.Null(view.Tasks[2].InheritedMode);

        reader.Read(AutoTaskRunnerState.Self, Now.AddSeconds(30), Zone);
        Assert.Single(probe.PermissionCalls);
        reader.Read(AutoTaskRunnerState.Self, Now.AddSeconds(61), Zone);
        Assert.Equal(2, probe.PermissionCalls.Count);
    }

    [Fact]
    public void Geerbter_Modus_fuer_die_Vorschau_teilt_den_Zwischenspeicher_je_Ordner()
    {
        var a = AutoTaskStoreTests.Sample("0000000a", "Eins");
        SaveTasks(a);
        var probe = Probe();
        var reader = Reader(probe);

        reader.Read(AutoTaskRunnerState.Self, Now, Zone);   // füllt den Ordner der Aufgabe
        Assert.Equal("bei dir: volle Rechte ohne Rückfrage (bypassPermissions)", reader.InheritedModeFor(a.Folder, Now.AddSeconds(5)));
        Assert.Single(probe.PermissionCalls);                // derselbe Ordner: nicht neu gelesen

        Assert.Equal("bei dir: volle Rechte ohne Rückfrage (bypassPermissions)", reader.InheritedModeFor(@"C:\Anderer", Now.AddSeconds(6)));
        Assert.Equal([a.Folder, @"C:\Anderer"], probe.PermissionCalls);
        reader.InheritedModeFor(@"C:\Anderer", Now.AddSeconds(30));
        Assert.Equal(2, probe.PermissionCalls.Count);
        reader.InheritedModeFor(@"C:\Anderer", Now.AddSeconds(67));
        Assert.Equal(3, probe.PermissionCalls.Count);        // nach einer Minute neu

        // Nicht ermittelt (der Lesefehler wird gefangen): „bei dir: unbekannt“.
        var failing = new AutoTaskStateReader(_paths, _ => throw new IOException("weg"));
        Assert.Equal("bei dir: unbekannt", failing.InheritedModeFor(@"C:\X", Now));
    }

    [Fact]
    public void Zwischenspeicher_je_Ordner_bleibt_begrenzt()
    {
        // Tippen im Feld „Ordner“ fragt die Vorschau für jeden Zwischenstand; abgelaufene Einträge
        // fallen heraus, und mehr als MaxCachedFolders Ordner hält der Leser nie.
        var a = AutoTaskStoreTests.Sample("0000000a", "Eins");
        SaveTasks(a);
        var probe = Probe();
        var reader = Reader(probe);
        reader.Read(AutoTaskRunnerState.Self, Now, Zone);

        for (var i = 0; i < 500; i++)
            reader.InheritedModeFor($@"C:\Projekte\Ordner{i}", Now.AddMilliseconds(i));
        Assert.True(reader.CachedFolderCount <= AutoTaskStateReader.MaxCachedFolders, reader.CachedFolderCount.ToString());

        // Nach einer Minute ist alles abgelaufen: der nächste Eintrag räumt die alten weg.
        reader.InheritedModeFor(@"C:\Projekte\Neu", Now.AddSeconds(90));
        Assert.Equal(1, reader.CachedFolderCount);

        // Innerhalb der Minute bleibt der Zwischenspeicher wirksam (wie vorher).
        var calls = probe.PermissionCalls.Count;
        reader.InheritedModeFor(@"C:\Projekte\Neu", Now.AddSeconds(100));
        Assert.Equal(calls, probe.PermissionCalls.Count);
    }

    [Fact]
    public void Wartende_Laeufe_nur_mit_Ausfuehrer()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        AutoTaskQueueFile.Write(_paths.QueueFile, [new PlannedRun("0000000a", null, false, true)]);
        var reader = Reader(Probe());
        Assert.Equal("waiting", reader.Read(AutoTaskRunnerState.Other, Now, Zone).View.Tasks.Single().Runs.Single().State);
        Assert.Empty(reader.Read(AutoTaskRunnerState.None, Now, Zone).View.Tasks.Single().Runs);
        Assert.Equal("none", reader.Read(AutoTaskRunnerState.None, Now, Zone).View.Runner);
    }

    [Fact]
    public void Unlesbare_Aufgaben_Datei_meldet_Warnung()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.TasksFile)!);
        File.WriteAllText(_paths.TasksFile, "{kaputt");
        var snapshot = Reader(Probe()).Read(AutoTaskRunnerState.Self, Now, Zone);
        Assert.Empty(snapshot.View.Tasks);
        Assert.Empty(snapshot.Tasks);
        Assert.NotEmpty(snapshot.View.Warnings);
        Assert.False(snapshot.AnyRunning);

        // Fehlt die Datei: leer, ohne Warnung.
        File.Delete(_paths.TasksFile);
        Assert.Empty(Reader(Probe()).Read(AutoTaskRunnerState.Self, Now, Zone).View.Warnings);
    }

    [Fact]
    public void Detail_mit_dem_ganzen_Ergebnis()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        var ended = AddRun("0000000a", Now.AddHours(-2), ended: true, Init, Result("Fertig: alles gut\nZweite Zeile"));
        var running = AddRun("0000000a", Now.AddMinutes(-1), ended: false, Init, Tool("Read"));

        var detail = AutoTaskStateReader.Detail(_paths, "0000000a", Path.GetFileName(ended), Zone);
        Assert.NotNull(detail);
        Assert.Equal("Fertig: alles gut\nZweite Zeile", detail.ResultText);
        Assert.True(detail.CanContinue);
        Assert.Equal(Path.GetFileName(ended), detail.RunId);

        var live = AutoTaskStateReader.Detail(_paths, "0000000a", Path.GetFileName(running), Zone);
        Assert.NotNull(live);
        Assert.Equal("Read", live.LastTool);
        Assert.False(live.CanContinue);

        Assert.Null(AutoTaskStateReader.Detail(_paths, "0000000a", "20261117-235959", Zone));
        Assert.Null(AutoTaskStateReader.Detail(_paths, "0000000b", Path.GetFileName(ended), Zone));
    }

    private const string DeniedCd =
        """{"type":"result","subtype":"success","is_error":false,"duration_ms":1000,"total_cost_usd":0.01,"permission_denials":[{"tool_name":"Bash","tool_input":{"command":"cd sub && mkdir neu"}}],"session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d","result":"abgelehnt"}""";

    [Fact]
    public void Detail_liest_die_Aufgabe_fuer_den_Hinweis()
    {
        SaveTasks(AutoTaskStoreTests.Sample("0000000a", "Berichte"));
        var run = AddRun("0000000a", Now.AddHours(-2), ended: true, Init, DeniedCd);

        var detail = AutoTaskStateReader.Detail(_paths, "0000000a", Path.GetFileName(run), Zone)!;

        Assert.Contains("„Berichte“", detail.FolderHint, StringComparison.Ordinal);
        Assert.Equal(["Bash(mkdir *)"], Assert.Single(detail.Denials).Rules);
    }

    [Fact]
    public void Detail_ohne_tasks_json()
    {
        var run = AddRun("0000000a", Now.AddHours(-2), ended: true, Init, DeniedCd);
        Assert.False(File.Exists(_paths.TasksFile));

        var detail = AutoTaskStateReader.Detail(_paths, "0000000a", Path.GetFileName(run), Zone)!;

        Assert.StartsWith("Hinweis aus dem Claude Cockpit zu einer automatischen Aufgabe (Kennung 0000000a), Lauf vom ",
            detail.FolderHint, StringComparison.Ordinal);
    }

    [Fact]
    public void Detail_liest_stderr_nur_bei_beendetem_Lauf_ohne_Ergebnis()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        const string stderr = "error: option '--permission-mode <mode>' argument 'default' is invalid.";
        // Beendet, ohne Ergebnis, mit stderr.log → der Text.
        var failed = AddRun("0000000a", Now.AddHours(-3), ended: true, Init);
        File.WriteAllText(Path.Combine(failed, AutoTaskRunFolders.ErrorFile), stderr + "\n");
        Assert.Equal(stderr, AutoTaskStateReader.Detail(_paths, "0000000a", Path.GetFileName(failed), Zone)!.ClaudeError);

        // Beendet, ohne stderr.log → null.
        var quiet = AddRun("0000000a", Now.AddHours(-4), ended: true, Init);
        Assert.Null(AutoTaskStateReader.Detail(_paths, "0000000a", Path.GetFileName(quiet), Zone)!.ClaudeError);

        // Beendet mit Ergebnis: stderr.log wird nicht gezeigt.
        var good = AddRun("0000000a", Now.AddHours(-2), ended: true, Init, Result("Fertig"));
        File.WriteAllText(Path.Combine(good, AutoTaskRunFolders.ErrorFile), "Warnung\n");
        Assert.Null(AutoTaskStateReader.Detail(_paths, "0000000a", Path.GetFileName(good), Zone)!.ClaudeError);

        // Laufend: null, auch mit stderr.log.
        var running = AddRun("0000000a", Now.AddMinutes(-1), ended: false, Init);
        File.WriteAllText(Path.Combine(running, AutoTaskRunFolders.ErrorFile), "Zwischenstand\n");
        Assert.Null(AutoTaskStateReader.Detail(_paths, "0000000a", Path.GetFileName(running), Zone)!.ClaudeError);
    }

    [Fact]
    public void Fortsetzen_nur_beendet_mit_Sitzung_im_vorhandenen_Ordner()
    {
        var task = AutoTaskStoreTests.Sample();
        SaveTasks(task);
        var ended = Path.GetFileName(AddRun("0000000a", Now.AddHours(-2), ended: true, Init, Result("Fertig")));
        var running = Path.GetFileName(AddRun("0000000a", Now.AddMinutes(-1), ended: false, Init));

        var ok = AutoTaskStateReader.Resume(_paths, "0000000a", ended, _ => true);
        Assert.Null(ok.Problem);
        Assert.Equal(UrlPolicy.CheckLocalPath(task.Folder), ok.Folder);
        Assert.Equal(Session, ok.SessionId);

        Assert.Equal(HostTexts.TaskNotResumable, AutoTaskStateReader.Resume(_paths, "0000000a", running, _ => true).Problem);
        Assert.Equal(HostTexts.TaskRunGone, AutoTaskStateReader.Resume(_paths, "0000000a", "20261117-235959", _ => true).Problem);
        var missing = AutoTaskStateReader.Resume(_paths, "0000000a", ended, _ => false);
        Assert.Equal(HostTexts.TaskFolderMissing(task.Folder), missing.Problem);
        Assert.Null(missing.SessionId);

        SaveTasks();   // Aufgabe gelöscht
        Assert.Equal(HostTexts.TaskGone, AutoTaskStateReader.Resume(_paths, "0000000a", ended, _ => true).Problem);
    }

    [Fact]
    public void Unlesbare_Aufgaben_Datei_laesst_den_Zwischenspeicher_stehen()
    {
        // Ein einzelnes Lesen, das die Datei unlesbar findet, darf die Ergebnisse beendeter Läufe nicht verwerfen.
        SaveTasks(AutoTaskStoreTests.Sample());
        var ended = AddRun("0000000a", Now.AddHours(-2), ended: true, Init, Result("Fertig"));
        var reader = Reader(Probe());
        Assert.Equal("Fertig", reader.Read(AutoTaskRunnerState.Self, Now, Zone).View.Tasks.Single().Runs.Single().Summary);

        var good = File.ReadAllBytes(_paths.TasksFile);
        File.WriteAllText(_paths.TasksFile, "{ kaputt");
        File.WriteAllText(Path.Combine(ended, AutoTaskRunFolders.OutputFile), Result("Anders") + "\n");
        Assert.Empty(reader.Read(AutoTaskRunnerState.Self, Now.AddSeconds(2), Zone).View.Tasks);

        File.WriteAllBytes(_paths.TasksFile, good);
        Assert.Equal("Fertig", reader.Read(AutoTaskRunnerState.Self, Now.AddSeconds(4), Zone).View.Tasks.Single().Runs.Single().Summary);
    }

    [Fact]
    public void Nur_die_neuesten_Laeufe_je_Aufgabe_werden_gelesen()
    {
        // höchstens AutoTaskView.MaxRunsShown Läufe je Aufgabe; die älteren bleiben im Ordner und werden nicht gelesen.
        SaveTasks(AutoTaskStoreTests.Sample());
        var folders = new List<string>();
        for (var i = 0; i < AutoTaskView.MaxRunsShown + 3; i++)
            folders.Add(AddRun("0000000a", Now.AddHours(-100 + i), ended: true, Init, Result("Lauf " + i)));
        var runs = Reader(Probe()).Read(AutoTaskRunnerState.Self, Now, Zone).View.Tasks.Single().Runs;
        Assert.Equal(AutoTaskView.MaxRunsShown, runs.Count);
        Assert.Equal(Path.GetFileName(folders[^1]), runs[0].RunId);
        Assert.DoesNotContain(runs, r => r.RunId == Path.GetFileName(folders[0]));
        Assert.Equal(AutoTaskView.MaxRunsShown, runs.Select(r => r.RunId).Distinct().Count());
        foreach (var old in folders.Take(3)) Assert.DoesNotContain(runs, r => r.RunId == Path.GetFileName(old));
        foreach (var old in folders.Take(3)) Assert.True(Directory.Exists(old));
    }
}
