// McpRunRequestsTests.cs – run_task_now und stop_task_run des Servers „cockpit-aufgaben“ über Anfrage-Dateien
// Stand: 2026-11-18
using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Mcp;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpRunRequestsTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 10, 0, 0, TimeSpan.FromHours(1));   // Uhr des Kontexts
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly TempDir _dir = new();
    private readonly AutoTaskPaths _paths;
    private readonly ConcurrentQueue<string> _log = new();
    private readonly FakeWait _wait = new();
    private readonly string _mutexName;
    private int _probes;

    public McpRunRequestsTests()
    {
        _paths = AutoTaskPaths.ForTesting(_dir.Root);
        _mutexName = McpTaskReaderTests.Context(_paths, _log.Enqueue).TasksMutexName;
    }

    public void Dispose() => _dir.Dispose();

    /// <summary>Server mit Testuhr; <paramref name="runner"/> = ein Cockpit hält den Mutex des Ausführers.</summary>
    private McpRunRequests Requests(bool runner) => new(McpTaskReaderTests.Context(_paths, _log.Enqueue) with
    {
        RunnerMutexFree = () =>
        {
            Interlocked.Increment(ref _probes);
            return !runner;
        },
        Delay = _wait.Delay,
        TasksMutexName = _mutexName,
    });

    private void SaveTasks(params AutoTask[] tasks) =>
        Assert.NotNull(AutoTaskStore.Update(_paths.TasksFile, _ => tasks, Wait, _mutexName));

    private string[] RequestFiles() =>
        Directory.Exists(_paths.RequestsFolder) ? Directory.GetFiles(_paths.RequestsFolder, "*.json") : [];

    /// <summary>Lauf mit run.json anlegen (ohne Ende = läuft); liefert seine Kennung.</summary>
    private string AddRun(string taskId, DateTimeOffset start, bool ended)
    {
        var folder = AutoTaskRunFolders.NewRunFolder(_paths.RunsRoot, taskId, start);
        new AutoTaskRunRecord(taskId, Path.GetFileName(folder), Scheduled: null, CatchUp: false, Manual: true, start,
            ended ? start.AddMinutes(4) : null, ended ? AutoTaskRunState.Done : AutoTaskRunState.Running, ended ? 0 : null,
            Pid: 4711, ProcessCreatedUtcTicks: 638_000_000_000_000_000, Detail: null).Write(folder);
        return Path.GetFileName(folder);
    }

    /// <summary>Warten im Test: zählt die angeforderten Zeiten, ruft <see cref="During"/> mit der Nummer des Wartens
    /// (ab 1; dort spielt der Test den Ausführer) und hält jedes Warten, das bei einer Summe ab <see cref="HoldFrom"/>
    /// beginnt, bis <see cref="Release"/>.</summary>
    private sealed class FakeWait
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long _ticks;
        private int _calls;

        public Action<int>? During { get; set; }
        public TimeSpan HoldFrom { get; set; } = TimeSpan.MaxValue;
        public TimeSpan Total => TimeSpan.FromTicks(Interlocked.Read(ref _ticks));
        public int Calls => Volatile.Read(ref _calls);

        public void Release() => _gate.TrySetResult();

        public Task Delay(TimeSpan span, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var before = TimeSpan.FromTicks(Interlocked.Add(ref _ticks, span.Ticks) - span.Ticks);
            var call = Interlocked.Increment(ref _calls);   // nicht im Argument von During?.Invoke: das liefe ohne During nicht
            During?.Invoke(call);
            return before >= HoldFrom ? _gate.Task : Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Abgeholt_meldet_eingereiht()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        var bytes = File.ReadAllBytes(_paths.TasksFile);
        var seen = 0;
        _wait.During = n =>
        {
            if (n == 1) seen = RequestFiles().Length;
            if (n == 3)
                foreach (var file in RequestFiles()) File.Delete(file);   // nach dem zweiten Prüfen abgeholt
        };

        var result = await Requests(runner: true).RunNowAsync("0000000a", None);

        Assert.False(result.IsError, result.Text);
        Assert.Equal(McpTexts.RunPickedUp("0000000a"), result.Text);
        Assert.Contains("eingereiht", result.Text);
        Assert.Equal(1, seen);
        Assert.Equal(3, _wait.Calls);
        Assert.Equal(TimeSpan.FromMilliseconds(750), _wait.Total);   // alle 250 ms geprüft
        Assert.Equal(0, _probes);   // vor 10 s keine Probe des Ausführers
        Assert.Equal(bytes, File.ReadAllBytes(_paths.TasksFile));   // tasks.json unberührt
        Assert.Equal(["run_task_now 0000000a: Anfrage geschrieben.", "run_task_now 0000000a: abgeholt."], _log);
    }

    [Fact]
    public async Task Ohne_Ausfuehrer_nach_zehn_Sekunden_zurueckgenommen()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        var lying = 0;
        _wait.During = n => lying += RequestFiles().Length;
        var requests = Requests(runner: false);

        var result = await requests.RunNowAsync("0000000a", None);

        Assert.True(result.IsError);
        Assert.Equal("Kein Cockpit führt Aufgaben aus – die Anfrage wurde zurückgenommen.", result.Text);
        Assert.Equal(McpTexts.NoRunner, result.Text);
        Assert.Equal(AutoTaskPickUp.FirstWait, _wait.Total);
        Assert.Equal(40, _wait.Calls);
        Assert.Equal(40, lying);   // die Anfrage lag die ganzen 10 s
        Assert.Empty(RequestFiles());
        Assert.Equal(1, _probes);
        await requests.WhenIdleAsync().WaitAsync(Wait);   // keine Nachfolge
        Assert.Equal(["run_task_now 0000000a: Anfrage geschrieben.", "run_task_now 0000000a: kein Ausführer, zurückgenommen."], _log);
    }

    [Fact]
    public async Task Mit_Ausfuehrer_bleibt_die_Anfrage_und_wird_nach_zwei_Minuten_zurueckgenommen()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        _wait.HoldFrom = AutoTaskPickUp.FirstWait;   // die Nachfolge hält, bis der Test die Antwort geprüft hat
        var requests = Requests(runner: true);

        var result = await requests.RunNowAsync("0000000a", None);

        Assert.False(result.IsError, result.Text);
        Assert.Equal(McpTexts.RunPending("0000000a"), result.Text);
        Assert.Contains("liegt beim ausführenden Cockpit", result.Text);
        // Die Rücknahme nach 2 min gilt nur, solange der Server läuft.
        Assert.Contains("nimmt der Server sie zurück, solange diese Sitzung läuft.", result.Text);
        Assert.Single(RequestFiles());   // die Anfrage bleibt
        Assert.InRange(_wait.Total, AutoTaskPickUp.FirstWait, AutoTaskPickUp.FirstWait + AutoTaskPickUp.PollInterval);
        Assert.Equal(["run_task_now 0000000a: Anfrage geschrieben.", "run_task_now 0000000a: liegt beim Ausführer, noch nicht abgeholt."],
            _log);

        _wait.Release();
        await requests.WhenIdleAsync().WaitAsync(Wait);

        Assert.Empty(RequestFiles());
        Assert.Equal(AutoTaskPickUp.MaxWait, _wait.Total);   // 2 min ab dem Schreiben
        Assert.Equal(40 + 55, _wait.Calls);   // bis 10 s alle 250 ms, dann alle 2 s
        Assert.Equal("run_task_now 0000000a: in 2 min nicht abgeholt, zurückgenommen.", _log.Last());
        Assert.Equal(3, _log.Count);
    }

    [Fact]
    public async Task Mit_Ausfuehrer_spaeter_abgeholt_nur_Protokoll()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        _wait.During = n =>
        {
            if (n == 45)   // fünftes Prüfen der Nachfolge, nach 20 s
                foreach (var file in RequestFiles()) File.Delete(file);
        };
        var requests = Requests(runner: true);

        var result = await requests.RunNowAsync("0000000a", None);
        await requests.WhenIdleAsync().WaitAsync(Wait);

        Assert.Equal(McpTexts.RunPending("0000000a"), result.Text);
        Assert.Equal(TimeSpan.FromSeconds(20), _wait.Total);
        Assert.Equal("run_task_now 0000000a: abgeholt.", _log.Last());
    }

    [Fact]
    public async Task Ausfuehrer_verschwindet_waehrend_der_Nachfolge()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        var runner = true;
        _wait.During = n =>
        {
            if (n == 42) runner = false;   // das ausführende Cockpit schließt nach 14 s
        };
        var requests = new McpRunRequests(McpTaskReaderTests.Context(_paths, _log.Enqueue) with
        {
            RunnerMutexFree = () => !runner,
            Delay = _wait.Delay,
        });

        var result = await requests.RunNowAsync("0000000a", None);
        await requests.WhenIdleAsync().WaitAsync(Wait);

        Assert.Equal(McpTexts.RunPending("0000000a"), result.Text);
        Assert.Empty(RequestFiles());
        Assert.Equal(TimeSpan.FromSeconds(14), _wait.Total);
        Assert.Equal("run_task_now 0000000a: kein Ausführer mehr, zurückgenommen.", _log.Last());
    }

    [Fact]
    public async Task Bitte_pruefen_wird_nicht_gestartet()
    {
        SaveTasks(
            AutoTaskStoreTests.Sample() with { Active = false, ClaudeChangedAt = Now, NeedsReview = true },
            AutoTaskStoreTests.Sample("0000000b", "Aktiv") with { ClaudeChangedAt = Now, NeedsReview = true });   // auch aktiv nie

        var requests = Requests(runner: true);
        foreach (var id in new[] { "0000000a", "0000000b" })
        {
            var result = await requests.RunNowAsync(id, None);
            Assert.True(result.IsError);
            Assert.Equal(McpTexts.RunNeedsReview, result.Text);
        }

        Assert.False(Directory.Exists(_paths.RequestsFolder));   // keine Datei geschrieben
        Assert.Equal(0, _wait.Calls);
        Assert.Equal(["run_task_now 0000000a: abgelehnt: bitte prüfen.", "run_task_now 0000000b: abgelehnt: bitte prüfen."], _log);
    }

    [Fact]
    public async Task Pausierte_Aufgabe_darf_jetzt_starten()
    {
        SaveTasks(AutoTaskStoreTests.Sample() with { Active = false });
        var bytes = File.ReadAllBytes(_paths.TasksFile);
        IReadOnlyList<AutoTaskRequest> taken = [];
        _wait.During = n =>
        {
            if (n == 1) taken = AutoTaskRequest.TakeAll(_paths.RequestsFolder);   // der Ausführer holt ab
        };

        var result = await Requests(runner: true).RunNowAsync("0000000a", None);

        Assert.False(result.IsError, result.Text);
        Assert.Equal(McpTexts.RunPickedUp("0000000a"), result.Text);
        Assert.Equal(new AutoTaskRequest(AutoTaskRequest.RunNow, "0000000a", null, null), Assert.Single(taken));
        Assert.Equal(bytes, File.ReadAllBytes(_paths.TasksFile));   // bleibt pausiert, nichts geschrieben
    }

    [Fact]
    public async Task Unbekannte_Aufgabe_isError()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        var requests = Requests(runner: true);

        Assert.Equal(new McpToolResult(McpTexts.TaskNotFound, true), await requests.RunNowAsync("0000000f", None));
        // ungültige Kennungen vor jedem Dateizugriff.
        foreach (var bad in new[] { "../../x", @"..\..", "0000000A", "", "c:\\" })
        {
            Assert.Equal(new McpToolResult(McpTexts.TaskNotFound, true), await requests.RunNowAsync(bad, None));
            Assert.Equal(new McpToolResult(McpTexts.TaskNotFound, true), await requests.StopAsync(bad, "20261117-080000", None));
        }

        // Ein unlesbarer Eintrag nennt die Warnungen der Datei (ohne Inhalte).
        var json = JsonNode.Parse(File.ReadAllText(_paths.TasksFile))!;
        json["tasks"]!.AsArray().Add(JsonNode.Parse("""{"id":"0000000b","name":"Geheim"}"""));
        File.WriteAllText(_paths.TasksFile, json.ToJsonString());
        var warning = Assert.Single(AutoTaskStore.Read(_paths.TasksFile).Warnings);
        var broken = await requests.RunNowAsync("0000000b", None);
        Assert.Equal(new McpToolResult(McpTexts.TaskNotFoundIn([warning]), true), broken);
        Assert.DoesNotContain("Geheim", broken.Text);

        // Ganz unlesbare Datei: der Grund, nichts geändert.
        File.WriteAllText(_paths.TasksFile, "{kaputt");
        var unreadable = await requests.RunNowAsync("0000000a", None);
        Assert.True(unreadable.IsError);
        Assert.Equal(McpTexts.TasksUnreadableUnchanged(Assert.Single(AutoTaskStore.Read(_paths.TasksFile).Warnings)), unreadable.Text);

        Assert.False(Directory.Exists(_paths.RequestsFolder));
        Assert.Equal(0, _wait.Calls);
        Assert.Contains("run_task_now 0000000f: gibt es nicht.", _log);
        Assert.Contains("run_task_now (ungültige Kennung): gibt es nicht.", _log);
        Assert.Contains("stop_task_run (ungültige Kennung): gibt es nicht.", _log);
        Assert.Contains("run_task_now 0000000b: gibt es nicht.", _log);
        Assert.Contains("run_task_now 0000000a: abgelehnt: Aufgaben-Datei unlesbar.", _log);
        Assert.DoesNotContain(_log, l => l.Contains("..", StringComparison.Ordinal) || l.Contains("0000000A", StringComparison.Ordinal)
                                         || l.Contains("Geheim", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Stoppen_nur_fuer_laufenden_Lauf()
    {
        SaveTasks(AutoTaskStoreTests.Sample(), AutoTaskStoreTests.Sample("0000000b", "Andere"));
        var ended = AddRun("0000000a", Now.AddHours(-1), ended: true);
        var running = AddRun("0000000a", Now.AddMinutes(-2), ended: false);
        // run.json nennt einen anderen Lauf als sein Ordner: gibt es nicht (wie get_run).
        var foreign = AutoTaskRunFolders.NewRunFolder(_paths.RunsRoot, "0000000a", Now.AddMinutes(-1));
        new AutoTaskRunRecord("0000000a", running, null, false, true, Now, null, AutoTaskRunState.Running, null, null, null, null).Write(foreign);
        var requests = Requests(runner: true);

        var done = await requests.StopAsync("0000000a", ended, None);
        Assert.True(done.IsError);
        Assert.Equal(McpTexts.RunAlreadyEnded, done.Text);
        Assert.Equal(new McpToolResult(McpTexts.RunNotFound, true), await requests.StopAsync("0000000a", "20261117-235959", None));
        Assert.Equal(new McpToolResult(McpTexts.RunNotFound, true), await requests.StopAsync("0000000b", running, None));   // andere Aufgabe
        Assert.Equal(new McpToolResult(McpTexts.RunNotFound, true), await requests.StopAsync("0000000a", Path.GetFileName(foreign), None));
        foreach (var bad in new[] { "../x", @"..\20261117-080000", "20261117-080000-01", "" })
            Assert.Equal(new McpToolResult(McpTexts.RunNotFound, true), await requests.StopAsync("0000000a", bad, None));

        Assert.False(Directory.Exists(_paths.RequestsFolder));   // keine Datei
        Assert.Equal(0, _wait.Calls);
        Assert.Contains($"stop_task_run 0000000a {ended}: abgelehnt: Lauf schon beendet.", _log);
        Assert.Contains("stop_task_run 0000000a 20261117-235959: gibt es nicht.", _log);
        Assert.Contains("stop_task_run 0000000a (ungültige Kennung): gibt es nicht.", _log);
        Assert.DoesNotContain(_log, l => l.Contains("..", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Stoppen_schreibt_stop_mit_runId()
    {
        var running = AddRun("0000000a", Now.AddMinutes(-2), ended: false);   // ohne Eintrag in tasks.json: Stoppen geht trotzdem
        IReadOnlyList<AutoTaskRequest> taken = [];
        _wait.During = n =>
        {
            if (n == 2) taken = AutoTaskRequest.TakeAll(_paths.RequestsFolder);
        };

        var result = await Requests(runner: true).StopAsync("0000000a", running, None);

        Assert.False(result.IsError, result.Text);
        Assert.Equal(McpTexts.StopPickedUp("0000000a", running), result.Text);
        Assert.Equal(new AutoTaskRequest(AutoTaskRequest.Stop, "0000000a", running, null), Assert.Single(taken));
        Assert.Equal(TimeSpan.FromMilliseconds(500), _wait.Total);
        Assert.False(File.Exists(_paths.TasksFile));
        Assert.Equal([$"stop_task_run 0000000a {running}: Anfrage geschrieben.", $"stop_task_run 0000000a {running}: abgeholt."], _log);
    }

    [Fact]
    public async Task Stoppen_liegt_beim_ausfuehrenden_Cockpit()
    {
        var running = AddRun("0000000a", Now.AddMinutes(-2), ended: false);
        _wait.HoldFrom = AutoTaskPickUp.FirstWait;
        var requests = Requests(runner: true);

        var result = await requests.StopAsync("0000000a", running, None);
        Assert.False(result.IsError, result.Text);
        Assert.Equal(McpTexts.StopPending("0000000a", running), result.Text);
        Assert.Single(RequestFiles());

        _wait.Release();
        await requests.WhenIdleAsync().WaitAsync(Wait);
        Assert.Empty(RequestFiles());
        Assert.Equal($"stop_task_run 0000000a {running}: in 2 min nicht abgeholt, zurückgenommen.", _log.Last());
    }

    [Fact]
    public async Task Anfrage_nicht_schreibbar_isError()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.RequestsFolder)!);
        File.WriteAllText(_paths.RequestsFolder, "kein Ordner");   // der Ordner der Anfragen lässt sich nicht anlegen

        var result = await Requests(runner: true).RunNowAsync("0000000a", None);

        Assert.True(result.IsError);
        Assert.Equal(McpTexts.RequestNotWritten, result.Text);
        Assert.Equal(0, _wait.Calls);
        Assert.Equal(["run_task_now 0000000a: Anfrage nicht geschrieben (IOException)."], _log);
    }

    [Fact]
    public async Task Abbruch_waehrend_des_Wartens_wirft()
    {
        SaveTasks(AutoTaskStoreTests.Sample());
        using var cancel = new CancellationTokenSource();
        _wait.During = n =>
        {
            if (n == 2) cancel.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Requests(runner: true).RunNowAsync("0000000a", cancel.Token));
        Assert.Equal(2, _wait.Calls);   // das dritte Warten sieht den Abbruch und beginnt nicht
        // Der Abbruch kommt nur, wenn der Server endet: Die Anfrage bleibt wie nach dem Ende der Nachfolge liegen.
        Assert.Single(RequestFiles());
        Assert.Equal(["run_task_now 0000000a: Anfrage geschrieben."], _log);
    }
}
