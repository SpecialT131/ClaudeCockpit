// AutoTaskEdits.cs – Änderungen an der Aufgabenliste aus dem Fenster „Aufgaben“: speichern, pausieren/fortsetzen, entfernen
// Stand: 2026-11-18
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.AutoTasks;

public static class AutoTaskEdits
{
    /// <summary>Feld der Fehler ohne eigenes Feld (task-save-errors).</summary>
    public const string NoField = "_";

    private const int MaxIdAttempts = 100;

    /// <summary>Speichert <paramref name="draft"/> (aus task-save) in <paramref name="tasks"/> (Regeln im Kopf).</summary>
    /// <param name="taskId">Kennung der Seite; null = neue Aufgabe.</param>
    /// <param name="saved">Die gespeicherte Aufgabe; null bei Fehlern.</param>
    /// <param name="errors">Feld → Satz; leer = gespeichert.</param>
    public static IReadOnlyList<AutoTask> Save(IReadOnlyList<AutoTask> tasks, string? taskId, AutoTask draft, DateTimeOffset now,
        out AutoTask? saved, out IReadOnlyDictionary<string, string> errors)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(draft);
        saved = null;
        var index = taskId is null ? -1 : IndexOf(tasks, taskId);
        if (taskId is not null && index < 0)
        {
            errors = new Dictionary<string, string>(StringComparer.Ordinal) { [NoField] = HostTexts.TaskGone };
            return tasks;
        }
        var previous = index < 0 ? null : tasks[index];
        var found = new Dictionary<string, string>(draft.Validate(), StringComparer.Ordinal);
        if (!found.ContainsKey("name") && tasks.Any(t => t is not null && !ReferenceEquals(t, previous) && SameName(t.Name, draft.Name)))
            found["name"] = HostTexts.TaskNameTaken;
        errors = found;
        if (found.Count > 0) return tasks;

        var result = AutoTask.ForSave(previous, draft, now);
        for (var attempt = 1; previous is null && IndexOf(tasks, result.Id) >= 0; attempt++)
        {
            if (attempt >= MaxIdAttempts) throw new InvalidOperationException("Keine freie Kennung gefunden.");
            result = AutoTask.ForSave(null, draft, now);
        }
        saved = result;
        var list = tasks.ToList();
        if (index < 0) list.Add(result);
        else list[index] = result;
        return list;
    }

    public static IReadOnlyList<AutoTask> SetActive(IReadOnlyList<AutoTask> tasks, string taskId, bool active, DateTimeOffset now,
        DateTimeOffset? reviewedClaudeChange, out bool found, out bool stale)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(taskId);
        stale = false;
        var index = IndexOf(tasks, taskId);
        found = index >= 0;
        if (!found) return tasks;

        var task = tasks[index];
        // Nur wer den Stand gesehen hat, entfernt „von Claude“ – sonst gäbe ein
        // „Erlauben“ an einem früheren Lauf (AutoTaskRunPolicy.AllowRules) Rechte für einen nie gezeigten Auftrag.
        var seen = SameSecond(reviewedClaudeChange, task.ClaudeChangedAt);
        AutoTask result;
        if (active)
        {
            // ein veraltetes Fenster aktiviert nie einen ungesehenen Auftrag.
            if (task.NeedsReview && !seen)
            {
                stale = true;
                return tasks;
            }
            var resumed = task.WithActive(true, now);
            result = seen ? resumed with { ClaudeChangedAt = null, NeedsReview = false } : resumed;
        }
        else
        {
            // „bitte prüfen“ ⇒ „von Claude“ bleibt (sonst hätte das Fenster keinen Stand zum Fortsetzen).
            var paused = task.WithActive(false, now);
            result = seen && !paused.NeedsReview ? paused with { ClaudeChangedAt = null } : paused;
        }
        var list = tasks.ToList();
        list[index] = result;
        return list;
    }

    /// <summary>derselbe Stand auf ganze Sekunden (die Datei trägt Bruchteile, das Fenster zeigt Sekunden);
    /// fehlt einer, nie gleich.</summary>
    private static bool SameSecond(DateTimeOffset? shown, DateTimeOffset? stored) =>
        shown is { } a && stored is { } b && a.UtcTicks / TimeSpan.TicksPerSecond == b.UtcTicks / TimeSpan.TicksPerSecond;

    /// <summary>Aufgabe entfernen (Regeln im Kopf).</summary>
    public static IReadOnlyList<AutoTask> Remove(IReadOnlyList<AutoTask> tasks, string taskId, out bool found)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(taskId);
        var index = IndexOf(tasks, taskId);
        found = index >= 0;
        if (!found) return tasks;
        var list = tasks.ToList();
        list.RemoveAt(index);
        return list;
    }

    /// <summary>Gleicher Name: ohne Groß-/Kleinschreibung und ohne Leerraum am Rand.</summary>
    public static bool SameName(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static int IndexOf(IReadOnlyList<AutoTask> tasks, string taskId)
    {
        for (var i = 0; i < tasks.Count; i++)
        {
            if (tasks[i] is { } task && string.Equals(task.Id, taskId, StringComparison.Ordinal)) return i;
        }
        return -1;
    }
}
