// AutoTaskSessionEntries.cs – Einträge der Liste der Aufgabensitzungen aus Läufen (Start, Ende, Nachtrag)
// Stand: 2026-11-28
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Bausteine für Einträge der Liste der Aufgabensitzungen; Regeln im Kopf der Datei.</summary>
public static class AutoTaskSessionEntries
{
    /// <summary>Eintrag eines laufenden Laufs; null, wenn <paramref name="sessionId"/> keine GUID ist.</summary>
    public static AutoTaskSessionEntry? Started(AutoTask task, string runId, DateTimeOffset started, string sessionId)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(runId);
        if (!HandoffArguments.IsSessionId(sessionId)) return null;
        return new AutoTaskSessionEntry(sessionId, task.Id, runId, task.Name, task.Folder, started, Ended: null,
            AutoTaskRunState.Running, CostUsd: null, Seen: false);
    }

    /// <summary>Eintrag eines beendeten Laufs; <paramref name="known"/> = der Eintrag aus <see cref="Started"/>, falls es ihn
    /// gibt. Null ohne Kennung in GUID-Form oder ohne Name und Ordner.</summary>
    public static AutoTaskSessionEntry? Ended(AutoTask? task, AutoTaskSessionEntry? known, AutoTaskRunRecord record,
        AutoTaskOutcome outcome, bool seen)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(outcome);
        var sessionId = outcome.SessionId ?? known?.SessionId;
        if (!HandoffArguments.IsSessionId(sessionId)) return null;
        var name = task?.Name ?? known?.Name;
        var folder = task?.Folder ?? known?.Folder;
        var started = record.Started ?? known?.Started ?? record.Ended;
        if (name is null || folder is null || started is not { } start) return null;
        return new AutoTaskSessionEntry(sessionId!, record.TaskId, record.RunId, name, folder, start, record.Ended,
            record.State, outcome.CostUsd, seen || known?.Seen == true);
    }

    /// <summary>Ende des Laufs <paramref name="record"/> auf <paramref name="doc"/>: der bekannte Eintrag (Aufgabe + Lauf) aus
    /// der Liste, <see cref="Ended"/>, dann <see cref="AutoTaskSessionList.Upsert"/>. Kein Eintrag → dieselbe Instanz; rein.</summary>
    public static AutoTaskSessionDocument ApplyEnded(AutoTaskSessionDocument doc, AutoTask? task, AutoTaskRunRecord record,
        AutoTaskOutcome outcome, bool seen)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(record);
        var known = doc.Runs.FirstOrDefault(r => string.Equals(r.TaskId, record.TaskId, StringComparison.Ordinal)
                                                 && string.Equals(r.RunId, record.RunId, StringComparison.Ordinal));
        return Ended(task, known, record, outcome, seen) is { } entry ? AutoTaskSessionList.Upsert(doc, entry) : doc;
    }

    /// <summary>Die Einträge aller beendeten Läufe mit Kennung aus den Laufordnern der Aufgaben (neueste zuerst je Aufgabe);
    /// wirft <see cref="OperationCanceledException"/> zwischen den Ordnern.</summary>
    public static IReadOnlyList<AutoTaskSessionEntry> Backfill(AutoTaskPaths paths, IReadOnlyList<AutoTask> tasks, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(tasks);
        var entries = new List<AutoTaskSessionEntry>();
        foreach (var task in tasks)
        {
            foreach (var folder in AutoTaskRunFolders.ListRuns(paths.RunsRoot, task.Id))
            {
                ct.ThrowIfCancellationRequested();
                if (AutoTaskRunRecord.Read(folder) is not { Ended: not null } record) continue;
                var outcome = AutoTaskOutputReader.Read(Path.Combine(folder, AutoTaskRunFolders.OutputFile), record.ExitCode);
                if (Ended(task, null, record, outcome, AutoTaskRunFolders.IsSeen(folder)) is { } entry) entries.Add(entry);
            }
        }
        return entries;
    }

    /// <summary>Schließt Einträge ohne Ende ab (Kopf, CloseOpen); dieselbe Instanz, wenn nichts zu tun ist. Wirft
    /// <see cref="OperationCanceledException"/> zwischen den Einträgen.</summary>
    public static AutoTaskSessionDocument CloseOpen(AutoTaskSessionDocument doc, AutoTaskPaths paths,
        Func<AutoTaskSessionEntry, bool> isActive, DateTimeOffset now, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(isActive);
        var result = doc;
        foreach (var entry in doc.Runs)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.Ended is not null || isActive(entry)) continue;
            var closed = Closed(entry, paths, now);
            if (closed is not null) result = AutoTaskSessionList.Upsert(result, closed);
        }
        return result;
    }

    private static AutoTaskSessionEntry? Closed(AutoTaskSessionEntry entry, AutoTaskPaths paths, DateTimeOffset now)
    {
        string? folder;
        try
        {
            folder = AutoTaskRunFolders.Find(paths.RunsRoot, entry.TaskId, entry.RunId);
        }
        catch (ArgumentException)
        {
            folder = null;   // Kennung der Aufgabe ungültig (von Hand geändert): es gibt keinen Ordner
        }
        var record = folder is null ? null : AutoTaskRunRecord.Read(folder);
        if (record is null) return entry with { State = AutoTaskRunState.Aborted, Ended = now };
        if (record.Ended is null) return null;   // läuft oder wartet auf die Übernahme der Waisen
        var outcome = AutoTaskOutputReader.Read(Path.Combine(folder!, AutoTaskRunFolders.OutputFile), record.ExitCode);
        return Ended(null, entry, record, outcome, AutoTaskRunFolders.IsSeen(folder!));
    }
}
