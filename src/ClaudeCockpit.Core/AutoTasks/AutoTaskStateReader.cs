// AutoTaskStateReader.cs – liest, was das Fenster „Aufgaben“ zeigt (tasks-state, task-run-detail, „Im Gespräch fortsetzen“),
//                          mit Zwischenspeichern für das Teure
// Stand: 2026-12-02
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Ergebnis eines Lesens: Zustand für die Seite, die gelesenen Aufgaben und ob ein Lauf ohne Ende dabei ist.</summary>
public sealed record AutoTaskStateSnapshot(AutoTaskStateView View, IReadOnlyList<AutoTask> Tasks, bool AnyRunning);

/// <summary>Ziel von „Im Gespräch fortsetzen“: Ordner und Sitzung, oder <c>Problem</c> (Hinweis für die Seite).</summary>
public sealed record AutoTaskResume(string? Folder, string? SessionId, string? Problem);

public sealed class AutoTaskStateReader
{
    /// <summary>So lange gelten die Zahl der verpassten Termine und der geerbte Freigabemodus (Kopf).</summary>
    public static readonly TimeSpan RecheckInterval = TimeSpan.FromMinutes(1);

    /// <summary>Höchstzahl der Ordner im Zwischenspeicher des geerbten Freigabemodus.</summary>
    internal const int MaxCachedFolders = 64;

    /// <summary>Zahl der Ordner im Zwischenspeicher (Tests).</summary>
    internal int CachedFolderCount => _permissions.Count;

    private readonly AutoTaskPaths _paths;
    private readonly Func<string, PermissionDefault?> _permissionOf;
    private readonly Func<AutoTask, DateTimeOffset, TimeZoneInfo, int> _missed;
    private readonly Dictionary<string, EndedRun> _ended = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MissedEntry> _missedCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (PermissionDefault? Value, DateTimeOffset At)> _permissions = new(StringComparer.Ordinal);

    private sealed record EndedRun(AutoTaskRunRecord Run, AutoTaskOutcome Outcome, bool Seen);
    private sealed record MissedEntry(AutoTaskSchedule Schedule, DateTimeOffset ActiveSince, DateTimeOffset? LastScheduledRun,
                                      bool Active, int Value, DateTimeOffset At);

    /// <param name="permissionOf">Geerbter Freigabemodus für den Ordner einer Aufgabe (PermissionDefaults.FindDefaultMode im
    /// Host); null = nicht ermittelt („bei dir: unbekannt“). Darf nicht werfen (sonst gilt null).</param>
    public AutoTaskStateReader(AutoTaskPaths paths, Func<string, PermissionDefault?> permissionOf)
        : this(paths, permissionOf, AutoTaskPlanner.Missed)
    {
    }

    /// <summary>Wie oben, mit eigener Zählung der verpassten Termine (Tests).</summary>
    internal AutoTaskStateReader(AutoTaskPaths paths, Func<string, PermissionDefault?> permissionOf,
                                 Func<AutoTask, DateTimeOffset, TimeZoneInfo, int> missed)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _permissionOf = permissionOf ?? throw new ArgumentNullException(nameof(permissionOf));
        _missed = missed ?? throw new ArgumentNullException(nameof(missed));
    }

    /// <summary>Liest alles für <c>tasks-state</c> (Regeln im Kopf). Wirft nie wegen der Dateien.</summary>
    public AutoTaskStateSnapshot Read(AutoTaskRunnerState runner, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var file = AutoTaskStore.Read(_paths.TasksFile);
        var tasks = file.Tasks;
        var inputs = new List<AutoTaskInput>(tasks.Count);
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var anyRunning = false;
        foreach (var task in tasks)
        {
            var runs = new List<AutoTaskRunInput>();
            foreach (var folder in AutoTaskRunFolders.ListRuns(_paths.RunsRoot, task.Id).Take(AutoTaskView.MaxRunsShown))
            {
                listed.Add(folder);
                if (ReadRun(task.Id, folder) is not { } run) continue;
                if (run.Run.Ended is null) anyRunning = true;
                runs.Add(run);
            }
            var permission = task.Approval == ApprovalMode.Inherit ? Permission(task.Folder, now) : null;
            inputs.Add(new AutoTaskInput(task, runs, Missed(task, now, zone), permission));
        }
        if (file.Unreadable)   // ein einzelnes Lesen ohne Datei verwirft den Zwischenspeicher nicht
            return new AutoTaskStateSnapshot(AutoTaskView.State(inputs, [], runner, file.Warnings, now, zone), tasks, anyRunning);
        foreach (var gone in _ended.Keys.Where(k => !listed.Contains(k)).ToArray())
            _ended.Remove(gone);
        var ids = tasks.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in _missedCache.Keys.Where(k => !ids.Contains(k)).ToArray())
            _missedCache.Remove(gone);

        var showQueue = runner is AutoTaskRunnerState.Self or AutoTaskRunnerState.Other;
        var queued = showQueue ? AutoTaskQueueFile.Read(_paths.QueueFile) : [];
        var view = AutoTaskView.State(inputs, queued, runner, file.Warnings, now, zone);
        return new AutoTaskStateSnapshot(view, tasks, anyRunning);
    }

    /// <summary>Geerbter Freigabemodus für den Ordner der Vorschau im Formular: derselbe Zwischenspeicher je Ordner wie
    /// in <see cref="Read"/> (höchstens einmal je <see cref="RecheckInterval"/> neu gelesen), Text nach
    /// <see cref="AutoTaskView.InheritedModeText"/>. <paramref name="folder"/> muss die Pfadregel schon bestanden haben.
    /// Nicht threadsicher wie <see cref="Read"/> (der Host ruft beides nacheinander auf). Wirft nie wegen der Dateien.</summary>
    public string InheritedModeFor(string folder, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return AutoTaskView.InheritedModeText(Permission(folder, now));
    }

    /// <summary>Detail eines Laufs für <c>task-run-detail</c> mit dem ganzen Ergebnis (frisch gelesen); null, wenn es den
    /// Lauf nicht (mehr) gibt oder sein run.json unlesbar ist. Ungültige Kennungen liefern null.</summary>
    public static AutoTaskRunDetailView? Detail(AutoTaskPaths paths, string taskId, string runId, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(zone);
        if (!AutoTask.IsValidId(taskId) || FindRun(paths, taskId, runId) is not { } found) return null;
        var (folder, run) = found;
        var output = Path.Combine(folder, AutoTaskRunFolders.OutputFile);
        if (run.Ended is null) return AutoTaskView.Detail(run, null, zone, AutoTaskOutputReader.LastTool(output));
        var outcome = AutoTaskOutputReader.Read(output, run.ExitCode);
        // Claudes Fehlermeldung nur für einen beendeten Lauf ohne Ergebnis; die Abbildung bleibt rein.
        var stderrHead = outcome.HasResult ? null : AutoTaskOutputReader.StderrHead(Path.Combine(folder, AutoTaskRunFolders.ErrorFile));
        return AutoTaskView.Detail(run, outcome, zone, stderrHead: stderrHead,
            task: outcome.Denials.Count > 0 ? TaskOf(paths, taskId) : null);
    }

    /// <summary>Die Aufgabe für den Hinweis zu abgelehnten Ordnerwechseln (cd-Hinweis); fehlt sie oder ist tasks.json nicht
    /// lesbar, null – der Hinweis steht dann ohne ihre Angaben. Liest ohne Mutex wie <see cref="AutoTaskStore.Read"/>.</summary>
    private static AutoTask? TaskOf(AutoTaskPaths paths, string taskId)
    {
        try
        {
            var file = AutoTaskStore.Read(paths.TasksFile);
            return file.Tasks.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.Ordinal));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Ziel von „Im Gespräch fortsetzen“ (Regeln im Kopf); <paramref name="directoryExists"/> prüft den
    /// normalisierten Ordner.</summary>
    public static AutoTaskResume Resume(AutoTaskPaths paths, string taskId, string runId, Func<string, bool> directoryExists)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(directoryExists);
        if (!AutoTask.IsValidId(taskId) || FindRun(paths, taskId, runId) is not { } found)
            return new AutoTaskResume(null, null, HostTexts.TaskRunGone);
        var (folder, run) = found;
        if (run.Ended is null) return new AutoTaskResume(null, null, HostTexts.TaskNotResumable);
        var session = AutoTaskOutputReader.Read(Path.Combine(folder, AutoTaskRunFolders.OutputFile), run.ExitCode).SessionId;
        if (!HandoffArguments.IsSessionId(session)) return new AutoTaskResume(null, null, HostTexts.TaskNotResumable);
        var task = AutoTaskStore.Read(paths.TasksFile).Tasks.FirstOrDefault(t => string.Equals(t.Id, taskId, StringComparison.Ordinal));
        if (task is null) return new AutoTaskResume(null, null, HostTexts.TaskGone);
        if (UrlPolicy.CheckLocalPath(task.Folder) is not { } checkedFolder || !directoryExists(checkedFolder))
            return new AutoTaskResume(null, null, HostTexts.TaskFolderMissing(task.Folder));
        return new AutoTaskResume(checkedFolder, session, null);
    }

    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Ein Lauf als Eingabe der Ansicht (Kopf, „Läufe“); null = übergehen. Beendete Läufe aus dem Zwischenspeicher.</summary>
    private AutoTaskRunInput? ReadRun(string taskId, string folder)
    {
        if (_ended.TryGetValue(folder, out var cached))
        {
            if (!cached.Seen && AutoTaskRunFolders.IsSeen(folder))
                _ended[folder] = cached = cached with { Seen = true };
            return new AutoTaskRunInput(cached.Run, cached.Seen, cached.Outcome);
        }
        if (ReadRunFresh(taskId, folder) is not { } fresh) return null;
        if (fresh.Run.Ended is not null && fresh.Outcome is { } outcome)
            _ended[folder] = new EndedRun(fresh.Run, outcome, fresh.Seen);
        return fresh;
    }

    /// <summary>Ein Lauf als Eingabe der Ansicht, frisch gelesen und ohne Zwischenspeicher: run.json muss lesbar sein und dieselbe
    /// Aufgabe und denselben Lauf nennen wie sein Ordner, sonst null. Laufend → letztes Werkzeug; beendet → die schlanke
    /// Fassung des Ergebnisses (ohne Ergebnis- und Fehlertext, Ablehnungen und MCP-Server; die kommen nur mit Detail).
    /// Ohne <paramref name="withOutcome"/> nur run.json und „seen“: kein Ergebnis, kein letztes
    /// Werkzeug, die Ausgabe wird nicht gelesen. Wirft nie wegen der Dateien.</summary>
    internal static AutoTaskRunInput? ReadRunFresh(string taskId, string folder, bool withOutcome = true)
    {
        ArgumentNullException.ThrowIfNull(taskId);
        ArgumentNullException.ThrowIfNull(folder);
        var run = AutoTaskRunRecord.Read(folder);
        if (run is null || !Matches(run, taskId, folder)) return null;
        var output = Path.Combine(folder, AutoTaskRunFolders.OutputFile);
        var seen = AutoTaskRunFolders.IsSeen(folder);
        if (!withOutcome)
            return new AutoTaskRunInput(run, seen);
        if (run.Ended is null)
            return new AutoTaskRunInput(run, seen, null, AutoTaskOutputReader.LastTool(output));
        var full = AutoTaskOutputReader.Read(output, run.ExitCode);
        var slim = full with { ResultText = null, ErrorText = null, Denials = [], McpServers = [] };
        return new AutoTaskRunInput(run, seen, slim);
    }

    private int Missed(AutoTask task, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!task.Active) return 0;
        if (_missedCache.TryGetValue(task.Id, out var entry)
            && entry.Schedule == task.Schedule && entry.ActiveSince == task.ActiveSince
            && entry.LastScheduledRun == task.LastScheduledRun && entry.Active == task.Active
            && now >= entry.At && now - entry.At < RecheckInterval)
            return entry.Value;
        var value = _missed(task, now, zone);
        _missedCache[task.Id] = new MissedEntry(task.Schedule, task.ActiveSince, task.LastScheduledRun, task.Active, value, now);
        return value;
    }

    private PermissionDefault? Permission(string folder, DateTimeOffset now)
    {
        if (_permissions.TryGetValue(folder, out var entry) && Fresh(entry.At, now))
            return entry.Value;
        PermissionDefault? value;
        try
        {
            value = _permissionOf(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            value = null;
        }
        _permissions.Remove(folder);
        TrimPermissions(now);
        _permissions[folder] = (value, now);
        return value;
    }

    private static bool Fresh(DateTimeOffset at, DateTimeOffset now) => now >= at && now - at < RecheckInterval;

    /// <summary>abgelaufene Einträge fallen heraus (sie würden ohnehin neu gelesen); hält der
    /// Zwischenspeicher danach noch MaxCachedFolders Ordner (viele Zwischenstände der Vorschau binnen einer Minute), fallen
    /// die ältesten, bis Platz für einen ist.</summary>
    private void TrimPermissions(DateTimeOffset now)
    {
        foreach (var stale in _permissions.Where(p => !Fresh(p.Value.At, now)).Select(p => p.Key).ToArray())
            _permissions.Remove(stale);
        if (_permissions.Count < MaxCachedFolders) return;
        foreach (var oldest in _permissions.OrderBy(p => p.Value.At).Take(_permissions.Count - MaxCachedFolders + 1).Select(p => p.Key).ToArray())
            _permissions.Remove(oldest);
    }

    internal static (string Folder, AutoTaskRunRecord Run)? FindRun(AutoTaskPaths paths, string taskId, string runId)
    {
        if (AutoTaskRunFolders.Find(paths.RunsRoot, taskId, runId) is not { } folder) return null;
        var run = AutoTaskRunRecord.Read(folder);
        return run is not null && Matches(run, taskId, folder) ? (folder, run) : null;
    }

    /// <summary>run.json nennt dieselbe Aufgabe und denselben Lauf wie sein Ordner (ordinal).</summary>
    private static bool Matches(AutoTaskRunRecord run, string taskId, string folder) =>
        string.Equals(run.TaskId, taskId, StringComparison.Ordinal)
        && string.Equals(run.RunId, Path.GetFileName(folder), StringComparison.Ordinal);
}
