// AutoTaskEdits.cs – Änderungen an der Aufgabenliste aus dem Fenster „Aufgaben“: speichern, pausieren/fortsetzen, prüfen, entfernen
// Stand: 2026-12-16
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
            result = seen ? resumed with { ClaudeChangedAt = null, NeedsReview = false, BeforeClaude = null, ProposedTools = [] } : resumed;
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

    /// <summary>Prüf-Aktion aus dem Dialog „Auftrag prüfen“. Jede Ablehnung liefert
    /// dieselbe Liste (Update schreibt dann nicht).</summary>
    /// <param name="reviewedClaudeChange">Stand „von Claude“, den der Dialog gezeigt hat (<c>changedAt</c> der Seite); null =
    /// keiner (dann <see cref="AutoTaskReviewResult.Stale"/>).</param>
    /// <param name="invalidFields">Nur bei <see cref="AutoTaskReviewResult.BeforeInvalid"/>: die Felder des Vorstands, die
    /// heute nicht gelten (je einmal, ordinal sortiert, nie leer); sonst leer.</param>
    public static IReadOnlyList<AutoTask> Review(IReadOnlyList<AutoTask> tasks, string taskId, AutoTaskReviewAction action,
        DateTimeOffset? reviewedClaudeChange, DateTimeOffset now, out AutoTaskReviewResult result, out IReadOnlyList<string> invalidFields) =>
        Review(tasks, taskId, action, reviewedClaudeChange, null, now, out result, out invalidFields);

    /// <summary>Wie oben, mit den Regeln, die der Nutzer aus Claudes Vorschlag gewählt hat.
    /// <paramref name="tools"/> gilt nur bei <see cref="AutoTaskReviewAction.Activate"/>; null oder leer übernimmt nichts.</summary>
    public static IReadOnlyList<AutoTask> Review(IReadOnlyList<AutoTask> tasks, string taskId, AutoTaskReviewAction action,
        DateTimeOffset? reviewedClaudeChange, IReadOnlyList<string>? tools, DateTimeOffset now, out AutoTaskReviewResult result,
        out IReadOnlyList<string> invalidFields)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(taskId);
        if (!Enum.IsDefined(action)) throw new ArgumentOutOfRangeException(nameof(action));
        invalidFields = [];
        var index = IndexOf(tasks, taskId);
        if (index < 0)
        {
            result = AutoTaskReviewResult.NotFound;
            return tasks;
        }

        var task = tasks[index];
        // nur wer Claudes Stand gesehen hat, handelt – sonst aktivierte, verwürfe oder überschriebe ein
        // veraltetes Fenster einen Auftrag, den es nie gezeigt hat.
        if (!SameSecond(reviewedClaudeChange, task.ClaudeChangedAt))
        {
            result = AutoTaskReviewResult.Stale;
            return tasks;
        }

        AutoTask reviewed;
        if (action == AutoTaskReviewAction.Activate)
        {
            reviewed = task.WithActive(true, now);   // schon aktiv → ActiveSince bleibt
            if (tools is { Count: > 0 })
            {
                // jede gewählte Regel muss (ordinal) im gespeicherten Vorschlag stehen, sonst hat Claude ihn
                // inzwischen ersetzt oder es gab keinen – dann veraltet, nichts geschrieben.
                if (tools.Any(t => !task.ProposedTools.Contains(t, StringComparer.Ordinal)))
                {
                    result = AutoTaskReviewResult.Stale;
                    return tasks;
                }
                // Vorschlagsfolge, hinten angehängt; schon Erlaubtes bleibt, wo es ist.
                var chosen = task.ProposedTools.Where(p => tools.Contains(p, StringComparer.Ordinal)
                    && !task.AllowedTools.Contains(p, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal);
                reviewed = reviewed with { AllowedTools = [.. task.AllowedTools, .. chosen] };
                if (reviewed.Validate().ContainsKey("allowedTools"))
                {
                    result = AutoTaskReviewResult.BeforeInvalid;
                    invalidFields = ["allowedTools"];
                    return tasks;
                }
            }
        }
        else if (action == AutoTaskReviewAction.Dismiss)
        {
            reviewed = task.WithActive(false, now);   // Claudes Felder bleiben
        }
        else
        {
            if (task.BeforeClaude is not { } before)
            {
                result = AutoTaskReviewResult.NoBefore;
                return tasks;
            }
            reviewed = before.ApplyTo(task).WithActive(before.Active, now);
            // mit anderem Takt zählen Termine erst ab jetzt, auch wenn die Aufgabe schon aktiv war (kein Nachholen).
            if (reviewed.Active && reviewed.Schedule != task.Schedule) reviewed = reviewed with { ActiveSince = now };
            var fields = InvalidBeforeFields(tasks, index, task, reviewed);
            if (fields.Count > 0)
            {
                result = AutoTaskReviewResult.BeforeInvalid;
                invalidFields = fields;
                return tasks;
            }
        }

        result = AutoTaskReviewResult.Done;
        var list = tasks.ToList();
        list[index] = reviewed with { ClaudeChangedAt = null, NeedsReview = false, BeforeClaude = null, ProposedTools = [] };
        return list;
    }

    /// <summary>Die Felder, die der Vorstand setzt und die <see cref="AutoTask.Validate"/> prüft.</summary>
    private static readonly string[] BeforeFields = ["name", "prompt", "schedule", "model", "effort", "maxMinutes"];

    /// <summary>Fehler nur der sechs Felder des Vorstands plus ein schon vergebener Name (Feld „name“); Fehler
    /// anderer Felder (Ordner, Regeln, Kostengrenze) stammen nicht aus dem Vorstand und bleiben unbeachtet.</summary>
    private static IReadOnlyList<string> InvalidBeforeFields(IReadOnlyList<AutoTask> tasks, int index, AutoTask current, AutoTask reverted)
    {
        var errors = reverted.Validate();
        var fields = new SortedSet<string>(BeforeFields.Where(errors.ContainsKey), StringComparer.Ordinal);
        // Nur bei Namensänderung: eine handgeschriebene Dublette darf Zurücknehmen nicht blockieren (keine neue Dublette).
        for (var i = 0; i < tasks.Count && !SameName(current.Name, reverted.Name); i++)
        {
            if (i != index && tasks[i] is { } other && SameName(other.Name, reverted.Name))
            {
                fields.Add("name");
                break;
            }
        }
        return [.. fields];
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
