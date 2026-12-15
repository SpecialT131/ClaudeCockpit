// AutoTaskRunPolicy.cs – Entscheidungen des Ausführers: Waisen, Höchstdauer, Start, Folgen eines Starts, erlaubte Regeln
// Stand: 2026-12-13
using System.Globalization;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Was der Ausführer mit einem Lauf ohne Ende tut, den er beim Übernehmen findet.</summary>
public enum OrphanAction
{
    /// <summary>Der Prozess lebt: der Lauf gilt als der laufende (überwachen, Höchstdauer ab seinem Start).</summary>
    Adopt,

    /// <summary>Der Prozess ist weg: Ausgabe mit <c>exitCode</c> null lesen und <c>run.json</c> abschließen.</summary>
    Finish,
}

/// <summary>Was der Ausführer mit einem laufenden Lauf tut, dessen Aufgabe während des Starts gelöscht worden sein kann.</summary>
public enum RunTaskCheck
{
    /// <summary>Die Aufgabe steht in der lesbaren <c>tasks.json</c>, und <c>run.json</c> „läuft“ ist geschrieben: weiterlaufen
    /// lassen und nicht mehr prüfen (ein späteres Löschen sieht den Lauf über <c>Unfinished</c> und schickt „stop“).</summary>
    Keep,

    /// <summary>Die Aufgabe fehlt in der lesbaren <c>tasks.json</c> oder der Laufordner fehlt: beenden wie bei „Stoppen“.</summary>
    Stop,

    /// <summary>Noch nicht zu entscheiden (<c>tasks.json</c> unlesbar oder <c>run.json</c> noch nicht geschrieben): im
    /// nächsten Takt erneut prüfen.</summary>
    Recheck,
}

/// <summary>Entscheidungen des Ausführers. Regeln im Kopf der Datei.</summary>
public static class AutoTaskRunPolicy
{
    /// <summary>Feldfolge für die Fehlermeldung von <c>AllowRulesWithReason</c> (wie <c>AutoTaskLaunch.Create</c>).</summary>
    private static readonly string[] FieldOrder = ["name", "prompt", "folder", "schedule", "allowedTools", "model", "effort", "maxBudgetUsd", "maxMinutes"];

    /// <summary>Waise übernehmen oder abschließen; nur für Läufe ohne <see cref="AutoTaskRunRecord.Ended"/>.</summary>
    public static OrphanAction Orphan(AutoTaskRunRecord run, bool alive)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Ended is not null)
            throw new ArgumentException("Ein beendeter Lauf ist keine Waise.", nameof(run));
        return alive && run.Pid is > 0 && run.ProcessCreatedUtcTicks is not null ? OrphanAction.Adopt : OrphanAction.Finish;
    }

    public static bool IsOverTime(AutoTaskRunRecord run, int maxMinutes, bool testing, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(run);
        return IsOverTime(RunTimeAtAdoption(run, now), maxMinutes, testing);
    }

    /// <summary>Darf <paramref name="next"/> jetzt starten? Nie, solange ein Lauf läuft.</summary>
    public static bool CanStart(bool runRunning, PlannedRun? next) => !runRunning && next is not null;

    /// <summary>Die Aufgabe des geplanten Laufs aus <paramref name="tasks"/> oder null (übergehen). Regeln im Kopf.</summary>
    public static AutoTask? Resolve(PlannedRun run, IReadOnlyList<AutoTask> tasks)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(tasks);
        var task = tasks.FirstOrDefault(t => t is not null && string.Equals(t.Id, run.TaskId, StringComparison.Ordinal));
        if (task is null || task.NeedsReview) return null;   // „bitte prüfen“ nie, auch nicht „Jetzt starten“
        if (run.Manual) return task;
        if (!task.Active || run.Scheduled is not { } scheduled) return null;
        var lower = task.LastScheduledRun is { } last && last > task.ActiveSince ? last : task.ActiveSince;
        return scheduled > lower ? task : null;
    }

    /// <summary>Die Aufgabe nach dem Start von <paramref name="run"/>. Regeln im Kopf der Datei.</summary>
    public static AutoTask AfterStart(AutoTask task, PlannedRun run)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(run);
        if (!string.Equals(task.Id, run.TaskId, StringComparison.Ordinal))
            throw new ArgumentException("Der Lauf gehört zu einer anderen Aufgabe.", nameof(run));
        if (run.Manual) return task;
        if (run.Scheduled is not { } scheduled)
            throw new ArgumentException("Ein zeitlicher Lauf braucht einen Termin.", nameof(run));

        var last = task.LastScheduledRun is { } previous && previous > scheduled ? previous : scheduled;
        var active = task.Active && task.Schedule.Kind != ScheduleKind.Once;
        return task with { LastScheduledRun = last, Active = active };
    }

    /// <summary>Die Aufgabe mit den neuen Regeln aus <paramref name="rules"/>; bei <paramref name="error"/> ≠ null
    /// unverändert. Regeln im Kopf der Datei.</summary>
    /// <param name="runStarted">Start des Laufs, in dessen Detail „Erlauben …“ steht; null = unbekannt.</param>
    public static AutoTask AllowRules(AutoTask task, IReadOnlyList<string> rules, DateTimeOffset? runStarted, out string? error) =>
        AllowRules(task, rules, approval: null, runStarted, out error);

    /// <summary>Wie <see cref="AllowRules(AutoTask, IReadOnlyList{string}, DateTimeOffset?, out string?)"/>, dazu der
    /// Freigabemodus <paramref name="approval"/>. Regeln im Kopf der Datei.</summary>
    public static AutoTask AllowRules(AutoTask task, IReadOnlyList<string> rules, ApprovalMode? approval, DateTimeOffset? runStarted,
                                      out string? error)
    {
        // Hülle für die Anzeige: „bitte prüfen“ und „veraltet“ als Satz in der Sprache des Prozesses, bei
        // ungültigen Regeln der rohe Fehlertext.
        var allowed = AllowRulesWithReason(task, rules, approval, runStarted, out var rejection);
        error = rejection is null ? null
            : rejection.Code == AutoTaskRunNoteCodes.RulesRejected ? rejection.Values?["error"] ?? ""
            : AutoTaskRunNotes.Text(rejection, NoteSurface.Window);
        return allowed;
    }

    /// <summary>Wie <see cref="AllowRules(AutoTask, IReadOnlyList{string}, DateTimeOffset?, out string?)"/>, aber der Grund
    /// einer Ablehnung kommt als Code: <c>needsReview</c>, <c>allowStale</c> oder <c>rulesRejected</c> mit
    /// <c>error</c>; sonst null. Das Verhalten ist dasselbe.</summary>
    public static AutoTask AllowRulesWithReason(AutoTask task, IReadOnlyList<string> rules, DateTimeOffset? runStarted, out AutoTaskRunNote? rejection) =>
        AllowRulesWithReason(task, rules, approval: null, runStarted, out rejection);

    /// <summary>Wie <see cref="AllowRulesWithReason(AutoTask, IReadOnlyList{string}, DateTimeOffset?, out AutoTaskRunNote?)"/>,
    /// dazu der Freigabemodus <paramref name="approval"/> (null = der Modus der Aufgabe bleibt) mit denselben Prüfungen in
    /// derselben Reihenfolge. Ein undefinierter Wert → <see cref="ArgumentOutOfRangeException"/>. Regeln im Kopf der Datei.</summary>
    public static AutoTask AllowRulesWithReason(AutoTask task, IReadOnlyList<string> rules, ApprovalMode? approval, DateTimeOffset? runStarted,
                                                out AutoTaskRunNote? rejection)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(rules);
        if (approval is { } requested && !Enum.IsDefined(requested))
            throw new ArgumentOutOfRangeException(nameof(approval), requested, "Unbekannter Freigabemodus.");   // ließe sich nicht speichern
        rejection = null;
        if (task.NeedsReview)
        {
            rejection = AutoTaskRunNote.NeedsReview();   // erst prüfen und aktivieren
            return task;
        }
        if (task.ClaudeChangedAt is { } claudeChange && !ChangedBefore(claudeChange, runStarted))
        {
            rejection = AutoTaskRunNote.AllowStale();
            return task;
        }

        var mode = approval ?? task.Approval;
        var known = new HashSet<string>(task.AllowedTools, StringComparer.Ordinal);
        var added = new List<string>();
        foreach (var rule in rules)
        {
            if (known.Add(rule)) added.Add(rule);
        }
        if (added.Count == 0 && mode == task.Approval)
            return task.ClaudeChangedAt is null ? task : task with { ClaudeChangedAt = null };

        // Regeln und Modus gemeinsam oder gar nicht: Validate prüft das Ergebnis, eine Ablehnung lässt beides weg.
        var changed = task with { AllowedTools = [.. task.AllowedTools, .. added], Approval = mode, ClaudeChangedAt = null };
        var errors = changed.Validate();
        if (errors.Count == 0) return changed;

        if (errors.TryGetValue("allowedTools", out var ruleError))
        {
            rejection = AutoTaskRunNote.RulesRejected(ruleError);
        }
        else
        {
            var field = FieldOrder.FirstOrDefault(errors.ContainsKey) ?? errors.Keys.Order(StringComparer.Ordinal).First();
            rejection = AutoTaskRunNote.RulesRejected($"Aufgabe ungültig: {field}: {errors[field]}");
        }
        return task;
    }

    /// <summary>Liegt Claudes Änderung <paramref name="changed"/> in einer früheren
    /// ganzen Sekunde als der Start des Laufs? Laufkennung und Vermerk tragen nur ganze Sekunden, deshalb gilt dieselbe
    /// Sekunde als später (≥ → abgelehnt). Ohne Start nie.</summary>
    private static bool ChangedBefore(DateTimeOffset changed, DateTimeOffset? runStarted) =>
        runStarted is { } started && changed.UtcTicks / TimeSpan.TicksPerSecond < started.UtcTicks / TimeSpan.TicksPerSecond;

    /// <summary>Vorprüfung von „▶ Jetzt starten“ im Fenster gegen die frisch gelesene Liste:
    /// <c>HostTexts.TaskNeedsReview</c> bei „bitte prüfen“, sonst null – auch
    /// für eine unbekannte Aufgabe (der Ausführer übergeht sie wie bisher).</summary>
    public static string? RunNowCheck(IReadOnlyList<AutoTask> tasks, string taskId)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(taskId);
        var task = tasks.FirstOrDefault(t => t is not null && string.Equals(t.Id, taskId, StringComparison.Ordinal));
        return task is { NeedsReview: true } ? HostTexts.TaskNeedsReview : null;
    }

    /// <summary>Detail des sichtbaren Laufs „Fehler“, wenn der Ausführer „Erlauben …“ ablehnt: bei „bitte prüfen“
    /// (<c>HostTexts.TaskNeedsReview</c>) und einer Änderung durch Claude ab dem Start des Laufs
    /// (<c>HostTexts.TaskAllowStale</c>) der Satz allein – die Regeln sind dann nicht ungültig –, sonst
    /// <see cref="RulesRejectedDetail"/>.</summary>
    public static string AllowRejectedDetail(string error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error is HostTexts.TaskNeedsReview or HostTexts.TaskAllowStale ? error : RulesRejectedDetail(error);
    }

    /// <summary>Text „‹n› ältere Termine verpasst“ in der Sprache des Prozesses; n ≤ 0 → null. Hülle über
    /// <see cref="AutoTaskRunNote.Missed"/>.</summary>
    public static string? MissedNote(int missed) =>
        AutoTaskRunNote.Missed(missed) is { } note ? AutoTaskRunNotes.Text(note, NoteSurface.Window) : null;

    // ── Teil B: Datensätze, Detail, Beenden, Abgeben (Regeln im Kopf, „Teil B“) ──────────────────────────────────────

    /// <summary>Trenner zwischen einem vorhandenen und einem neuen <c>Detail</c>.</summary>
    public const string DetailSeparator = " · ";

    /// <summary><c>run.json</c> eines eben gestarteten Laufs: Zustand <c>Running</c> mit Prozess und Startzeit.</summary>
    public static AutoTaskRunRecord Started(PlannedRun planned, string runId, DateTimeOffset now, int pid, long createdUtcTicks, string? detail,
                                            IReadOnlyList<AutoTaskRunNote>? notes = null, IReadOnlyList<string>? allowedTools = null)
    {
        CheckIds(planned, runId);
        ArgumentOutOfRangeException.ThrowIfLessThan(pid, 1);
        return new AutoTaskRunRecord(planned.TaskId, runId, planned.Scheduled, planned.CatchUp, planned.Manual, Started: now,
                                     Ended: null, AutoTaskRunState.Running, ExitCode: null, Pid: pid,
                                     ProcessCreatedUtcTicks: createdUtcTicks, JoinDetail(detail, null), notes is { Count: > 0 } ? notes : null,
                                     allowedTools is { Count: > 0 } ? allowedTools : null);
    }

    /// <summary><c>run.json</c> eines Laufs ohne Prozess (Startfehler, abgelehnte Regeln): <c>Error</c>, Start = Ende =
    /// <paramref name="now"/>, <c>Detail</c> = <paramref name="detail"/> und dahinter <paramref name="error"/>.</summary>
    public static AutoTaskRunRecord NotStarted(PlannedRun planned, string runId, DateTimeOffset now, string? detail, string error)
    {
        CheckIds(planned, runId);
        ArgumentNullException.ThrowIfNull(error);
        return new AutoTaskRunRecord(planned.TaskId, runId, planned.Scheduled, planned.CatchUp, planned.Manual, Started: now,
                                     Ended: now, AutoTaskRunState.Error, ExitCode: null, Pid: null, ProcessCreatedUtcTicks: null,
                                     JoinDetail(detail, error));
    }

    /// <summary>Wie oben mit dem Hinweis als Code: <c>Detail</c> = <paramref name="detail"/> und dahinter der
    /// Text von <paramref name="error"/> in der Sprache dieses Prozesses, <c>Notes</c> = <paramref name="notes"/> und
    /// <paramref name="error"/>.</summary>
    public static AutoTaskRunRecord NotStarted(PlannedRun planned, string runId, DateTimeOffset now, string? detail,
                                               IReadOnlyList<AutoTaskRunNote>? notes, AutoTaskRunNote error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return NotStarted(planned, runId, now, detail, AutoTaskRunNotes.Text(error, NoteSurface.Window))
            with { Notes = AutoTaskRunNotes.Join(notes, error) };
    }

    /// <summary>Hängt einen Hinweis an einen Lauf: <c>Detail</c> bekommt den Text in der Sprache
    /// dieses Prozesses dahinter, <c>Notes</c> den Code. Hat der Lauf ein <c>Detail</c>, aber kein <c>Notes</c>, deckten Codes nur den neuen Teil ab: <c>Notes</c> bleibt dann null,
    /// und die Leser zeigen das zusammengesetzte <c>Detail</c>.</summary>
    public static AutoTaskRunRecord WithNote(AutoTaskRunRecord run, AutoTaskRunNote note)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(note);
        var detailWithoutCodes = run.Notes is null && !string.IsNullOrWhiteSpace(run.Detail);
        return run with
        {
            Detail = JoinDetail(run.Detail, AutoTaskRunNotes.Text(note, NoteSurface.Window)),
            Notes = detailWithoutCodes ? null : AutoTaskRunNotes.Join(run.Notes, note),
        };
    }

    /// <summary>Der Lauf nach seinem Ende: Ende, Zustand, Exit-Code; <c>Detail</c> bleibt. Nur für Läufe ohne Ende
    /// und nur mit einem Endzustand (nicht <c>Waiting</c>/<c>Running</c>).</summary>
    public static AutoTaskRunRecord Finished(AutoTaskRunRecord run, AutoTaskRunState state, int? exitCode, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Ended is not null)
            throw new ArgumentException("Ein beendeter Lauf wird nicht noch einmal beendet.", nameof(run));
        if (state is AutoTaskRunState.Waiting or AutoTaskRunState.Running || !Enum.IsDefined(state))
            throw new ArgumentOutOfRangeException(nameof(state), state, "Kein Endzustand.");
        return run with { Ended = now, State = state, ExitCode = exitCode };
    }

    /// <summary>ein vorhandener Text bleibt vorn, ein neuer kommt mit „ · “ dahinter; leer oder nur Leerzeichen zählt
    /// als fehlend; beides fehlt → null.</summary>
    public static string? JoinDetail(string? existing, string? added)
    {
        var hasExisting = !string.IsNullOrWhiteSpace(existing);
        var hasAdded = !string.IsNullOrWhiteSpace(added);
        return (hasExisting, hasAdded) switch
        {
            (true, true) => existing + DetailSeparator + added,
            (true, false) => existing,
            (false, true) => added,
            _ => null,
        };
    }

    /// <summary>Zustand nach dem Beenden durch den Ausführer – <paramref name="requested"/> (nur <c>Stopped</c> oder
    /// <c>TimeLimit</c>), wenn der Prozess vorher noch lief und KillTree ihn beendet hat; sonst null (das gelesene Ergebnis
    /// gilt).</summary>
    public static AutoTaskRunState? StateAfterKill(AutoTaskRunState requested, bool wasRunning, bool killed)
    {
        if (requested is not (AutoTaskRunState.Stopped or AutoTaskRunState.TimeLimit))
            throw new ArgumentOutOfRangeException(nameof(requested), requested, "Nur „gestoppt“ oder „Zeitlimit“.");
        return wasRunning && killed ? requested : null;
    }

    /// <summary>Zustand eines Laufs nach seinem Ende. <paramref name="forced"/> = Ergebnis von
    /// <see cref="StateAfterKill"/> (null = nicht vom Ausführer beendet); hat die Ausgabe eine Ergebnisnachricht, gilt das
    /// gelesene Ergebnis.</summary>
    public static AutoTaskRunState FinalState(AutoTaskRunState? forced, AutoTaskOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (forced is { } state && state is not (AutoTaskRunState.Stopped or AutoTaskRunState.TimeLimit))
            throw new ArgumentOutOfRangeException(nameof(forced), forced, "Nur „gestoppt“ oder „Zeitlimit“.");
        return forced is { } requested && !outcome.HasResult ? requested : outcome.State;
    }

    /// <summary>Gilt nach <see cref="FinalState"/> das gelesene Ergebnis, obwohl der Ausführer den Lauf beendet hat
    /// (Claude wartete nach dem Ergebnis noch auf Hintergrundarbeit), sagt dieser Text es für <c>Detail</c>; sonst null.</summary>
    public static string? ForcedNote(AutoTaskRunState? forced, AutoTaskOutcome outcome) =>
        ForcedNoteCode(forced, outcome) is { } note ? AutoTaskRunNotes.Text(note, NoteSurface.Window) : null;

    /// <summary>Wie <see cref="ForcedNote"/>, aber als Code für <c>notes</c>.</summary>
    public static AutoTaskRunNote? ForcedNoteCode(AutoTaskRunState? forced, AutoTaskOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (!outcome.HasResult) return null;
        return forced switch
        {
            AutoTaskRunState.Stopped => AutoTaskRunNote.ForcedStopped(),
            AutoTaskRunState.TimeLimit => AutoTaskRunNote.ForcedTimeLimit(),
            _ => null,
        };
    }

    /// <summary>Ausführung abgeben, wenn <c>tasks.enabled</c> hier aus ist, kein Lauf mehr läuft und
    /// nichts mehr zu schreiben ist (<c>run.json</c>, Termin als gelaufen vermerken).</summary>
    public static bool ShouldRelease(bool enabled, bool runRunning, bool writesPending) => !enabled && !runRunning && !writesPending;

    /// <summary>Ein Ausführer, bei dem <c>tasks.enabled</c> aus ist, holt nur „stop“ ab; „run-now“ und „allow-and-run“
    /// bleiben liegen (das Fenster nimmt sie nach 10 s zurück und zeigt den Hinweis; ein Verwerfen ließe den Wunsch still
    /// verschwinden).</summary>
    public static bool TakesRequest(string kind, bool enabled) => enabled || kind == AutoTaskRequest.Stop;

    /// <summary>Gibt es die Aufgabe des laufenden Laufs noch? <paramref name="tasks"/> = frisch
    /// gelesene <c>tasks.json</c>, <paramref name="folderExists"/> = der Laufordner besteht, <paramref name="recordWritten"/>
    /// = <c>run.json</c> „läuft“ steht auf der Platte (nicht mehr ausstehend). Regeln im Kopf, „CheckRunTask“.</summary>
    public static RunTaskCheck CheckRunTask(string taskId, AutoTaskFile tasks, bool folderExists, bool recordWritten)
    {
        ArgumentNullException.ThrowIfNull(taskId);
        ArgumentNullException.ThrowIfNull(tasks);
        if (!folderExists) return RunTaskCheck.Stop;
        if (tasks.Unreadable) return RunTaskCheck.Recheck;   // nie wegen einer unlesbaren Datei beenden
        if (!tasks.Tasks.Any(t => t is not null && string.Equals(t.Id, taskId, StringComparison.Ordinal))) return RunTaskCheck.Stop;
        return recordWritten ? RunTaskCheck.Keep : RunTaskCheck.Recheck;
    }

    /// <summary>Ein Abstand zwischen zwei Takten über dieser Grenze zählt nicht zur Laufzeit (Ruhezustand,
    /// vorgestellte Uhr).</summary>
    public static readonly TimeSpan MaxTickGap = TimeSpan.FromSeconds(30);

    /// <summary>Laufzeit nach einem Takt – <paramref name="runTime"/> plus der Abstand seit
    /// <paramref name="previous"/>, wenn er zwischen 0 und <see cref="MaxTickGap"/> liegt; sonst unverändert (Ruhezustand,
    /// Uhrsprung vor oder zurück).</summary>
    public static TimeSpan AddRunTime(TimeSpan runTime, DateTimeOffset previous, DateTimeOffset now)
    {
        var step = now - previous;
        return step >= TimeSpan.Zero && step <= MaxTickGap ? runTime + step : runTime;
    }

    /// <summary>Hat der Lauf mit <paramref name="runTime"/> seine Höchstdauer erreicht? <paramref name="testing"/>
    /// = Sekunden statt Minuten. Erreicht = überschritten.</summary>
    public static bool IsOverTime(TimeSpan runTime, int maxMinutes, bool testing)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxMinutes, 1);
        var limit = testing ? TimeSpan.FromSeconds(maxMinutes) : TimeSpan.FromMinutes(maxMinutes);
        return runTime >= limit;
    }

    /// <summary>Laufzeit einer Waise, die der Ausführer übernimmt: die Wanduhr seit <c>Started</c> (ohne Start
    /// oder bei zurückgestellter Uhr 0); danach zählt er je Takt (<see cref="AddRunTime"/>).</summary>
    public static TimeSpan RunTimeAtAdoption(AutoTaskRunRecord run, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.Started is { } started && now > started ? now - started : TimeSpan.Zero;
    }

    /// <summary><c>Detail</c> eines Laufs, dessen Regeln <c>AllowRulesWithReason</c> abgelehnt hat.</summary>
    public static string RulesRejectedDetail(string error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return AutoTaskRunNotes.Text(AutoTaskRunNote.RulesRejected(error), NoteSurface.Window);
    }

    public static string RulesNotSavedDetail => AutoTaskRunNotes.Text(AutoTaskRunNote.RulesNotSaved(), NoteSurface.Window);

    /// <summary>Text, wenn Windows den Prozess nicht starten konnte (Code der <c>Win32Exception</c>; null = kein
    /// Code, z. B. ungültige Angaben), in der Sprache des Prozesses.</summary>
    public static string StartFailedDetail(int? win32Error, string? executable = null) =>
        AutoTaskRunNotes.Text(AutoTaskRunNote.StartFailed(win32Error, executable), NoteSurface.Window);

    /// <summary>true bei Windows-Fehler 2 oder 3 (Datei bzw. Pfad nicht gefunden).</summary>
    public static bool IsProgramNotFound(int? win32Error) => win32Error is 2 or 3;

    /// <summary>Höchstdauer eines übernommenen Laufs: aus der Aufgabe, wenn es sie noch gibt und der Wert in 5–240 liegt,
    /// sonst <see cref="AutoTask.DefaultMaxMinutes"/>.</summary>
    public static int MaxMinutesOf(AutoTask? task) =>
        task is { MaxMinutes: >= AutoTask.MinMaxMinutes and <= AutoTask.MaxMaxMinutes } ? task.MaxMinutes : AutoTask.DefaultMaxMinutes;

    /// <summary>Wort für den Zustand fürs Protokoll; ein unbekannter Wert als Zahl.</summary>
    public static string StateWord(AutoTaskRunState state) => state switch
    {
        AutoTaskRunState.Waiting => "wartet",
        AutoTaskRunState.Running => "läuft",
        AutoTaskRunState.Done => "fertig",
        AutoTaskRunState.ToolDenied => "Werkzeug abgelehnt",
        AutoTaskRunState.QuotaExhausted => "Kontingent erschöpft",
        AutoTaskRunState.Error => "Fehler",
        AutoTaskRunState.BudgetLimit => "Kostengrenze",
        AutoTaskRunState.TimeLimit => "Zeitlimit",
        AutoTaskRunState.Stopped => "gestoppt",
        AutoTaskRunState.Aborted => "abgebrochen",
        _ => ((int)state).ToString(CultureInfo.InvariantCulture),
    };

    private static void CheckIds(PlannedRun planned, string runId)
    {
        ArgumentNullException.ThrowIfNull(planned);
        if (!AutoTask.IsValidId(planned.TaskId))
            throw new ArgumentException("Ungültige Kennung der Aufgabe.", nameof(planned));
        if (!AutoTaskRunFolders.IsRunId(runId))
            throw new ArgumentException("Ungültige Kennung des Laufs.", nameof(runId));
    }
}
