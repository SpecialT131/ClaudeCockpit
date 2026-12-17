// AutoTaskView.cs – Zustand und Detail für das Fenster „Aufgaben“ (tasks-state, task-run-detail, task-preview-result,
//                   task-prefill) als reine Abbildung
// Stand: 2026-12-17
using System.Globalization;
using System.Text.Json.Serialization;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Wer die Aufgaben ausführt: dieses Cockpit, ein anderes, keines, oder hier ausgeschaltet
/// (<c>tasks.enabled</c> = false und kein anderes hält den Mutex).</summary>
public enum AutoTaskRunnerState { Self, Other, None, Off }

/// <summary>Ein Lauf als Eingabe: <c>run.json</c>, ob er gesehen ist, das Ergebnis eines beendeten Laufs (vorher gelesen,
/// <c>AutoTaskOutputReader.Read</c>) und während des Laufs das letzte Werkzeug (<c>AutoTaskOutputReader.LastTool</c>).</summary>
public sealed record AutoTaskRunInput(AutoTaskRunRecord Run, bool Seen, AutoTaskOutcome? Outcome = null, string? LastTool = null);

/// <summary>Eine Aufgabe als Eingabe: ihre Läufe (neueste zuerst), die Zahl der verpassten Termine
/// und der geerbte Freigabemodus ihres Ordners
/// (<c>PermissionDefaults.FindDefaultMode</c>; null = nicht ermittelt).</summary>
public sealed record AutoTaskInput(AutoTask Task, IReadOnlyList<AutoTaskRunInput> Runs, int Missed = 0, PermissionDefault? Permission = null);

/// <summary>Takt in der Form von <c>tasks.json</c>; nicht gesetzte Felder null.</summary>
public sealed record AutoTaskScheduleView(string Kind, int Interval, IReadOnlyList<string>? Times, string? StartDate, string? StartTime,
    IReadOnlyList<int>? Days, int? DayOfMonth, string? OnceAt, string? Cron);

/// <summary>Felder einer Aufgabe, wie das Formular sie braucht (Form von <c>tasks.json</c>); <c>Id</c> null = neu
/// (<c>task-prefill</c>).</summary>
public sealed record AutoTaskDefinitionView(string? Id, string Name, string Prompt, string Folder, AutoTaskScheduleView Schedule,
    string? Model, string? Effort, string Approval, IReadOnlyList<string> AllowedTools, decimal? MaxBudgetUsd, int MaxMinutes,
    bool ToastOnDone, bool Active);

/// <summary>Ein Lauf in der Liste (ohne Ergebnistext).</summary>
public sealed record AutoTaskRunView(string? RunId, string? Scheduled, string? Started, string? Ended, string State, string? Summary,
    decimal? CostUsd, long? DurationMs, bool CatchUp, bool Manual, bool Seen, string? LastTool, string? Detail,
    [property: JsonIgnore] IReadOnlyList<AutoTaskRunNote>? Notes = null);

/// <summary>Stand vor Claudes Änderung: die sieben Felder, die Claude ändern darf, mit Takt in der
/// Form von <c>tasks.json</c>, <c>Describe</c> = Beschreibung des Takts und dem Aktivzustand von damals.</summary>
public sealed record AutoTaskBeforeClaudeView(string Name, string Prompt, AutoTaskScheduleView Schedule, string Describe,
    string? Model, string? Effort, int MaxMinutes, bool ToastOnDone, bool Active);

/// <summary>Eine Aufgabe im Zustand des Fensters: Definition, Termine, geerbter Modus, Läufe; dazu die Vermerke:
/// <c>ClaudeChangedAt</c> „von Claude“ als ISO in Ortszeit auf die Sekunde (null = kein Vermerk), <c>NeedsReview</c>
/// „bitte prüfen“, <c>Proposal</c> die Einstufung der vorgeschlagenen Werkzeuge (null = kein Vorschlag).</summary>
public sealed record AutoTaskTaskView(string Id, string Name, string Prompt, string Folder, AutoTaskScheduleView Schedule,
    string? Model, string? Effort, string Approval, IReadOnlyList<string> AllowedTools, decimal? MaxBudgetUsd, int MaxMinutes,
    bool ToastOnDone, bool Active, string Describe, IReadOnlyList<string> NextRuns, string? InheritedMode, int Missed,
    string? MissedNote, IReadOnlyList<AutoTaskRunView> Runs, string? ClaudeChangedAt = null, bool NeedsReview = false,
    AutoTaskBeforeClaudeView? BeforeClaude = null, IReadOnlyList<AutoTaskRuleHint>? Proposal = null);

/// <summary>Zustand des Fensters (<c>tasks-state</c>); <c>Warnings</c> = Warnungen der Aufgaben-Datei
/// (<see cref="AutoTaskFile.Warnings"/>, ohne Inhalte der Aufgaben). <c>CockpitFolder</c> = Arbeitsordner dieses Cockpits, <c>Suggestions</c> = Vorschläge für Modell und Effort; beides
/// setzt der Host (<c>with</c>), die Abbildung kennt sie nicht.</summary>
public sealed record AutoTaskStateView(string Runner, string? NextRun, IReadOnlyList<AutoTaskTaskView> Tasks, IReadOnlyList<string> Warnings,
    string CockpitFolder = "", AutoTaskSuggestions? Suggestions = null);

/// <summary>Eine Ablehnung mit den vorgeschlagenen Regeln: <c>Rules</c> je Teil des
/// Befehls (auch leer), <c>Suggestion</c> die erste (null ohne Regel), <c>Command</c> der Befehl ohne Steuerzeichen (höchstens
/// 300 Zeichen; null ohne Befehl), <c>FolderChange</c> = der Befehl wechselt irgendwo den Ordner. <c>BroadRules</c> (breite
/// Vorschläge), <c>Hints</c> (Einstufung je Regel aus <c>Rules</c>, dann <c>BroadRules</c>), <c>CoveredBy</c> (Regel des Laufs, die das Werkzeug
/// schon abdeckt), <c>Connector</c>, <c>Reason</c>/<c>ReasonType</c> (Begründung von Claude, nur Daten).</summary>
public sealed record AutoTaskDenialView(string Tool, string? Detail, string? Suggestion, string? Command, IReadOnlyList<string> Rules,
    bool FolderChange, IReadOnlyList<string>? BroadRules = null, IReadOnlyList<AutoTaskRuleHint>? Hints = null,
    string? CoveredBy = null, bool Connector = false, string? Reason = null, string? ReasonType = null);

/// <summary>Detail eines Laufs (<c>task-run-detail</c>, Antwort auf <c>task-detail</c>).</summary>
public sealed record AutoTaskRunDetailView(string TaskId, string RunId, string State, string? Scheduled, string? Started, string? Ended,
    bool CatchUp, bool Manual, string? Summary, decimal? CostUsd, long? DurationMs, string? LastTool, string? Detail,
    string? ResultText, string? ErrorText, IReadOnlyList<AutoTaskDenialView> Denials, IReadOnlyList<AutoTaskMcpServer> McpServers,
    string? Model, string? PermissionMode, bool CanContinue, string? ClaudeError = null, string? SessionId = null,
    string? FolderHint = null, bool NotStarted = false,
    [property: JsonIgnore] IReadOnlyList<AutoTaskRunNote>? Notes = null);

/// <summary>Vorschau eines Takts (<c>task-preview-result</c>); <c>InheritedMode</c> = geerbter Freigabemodus des Ordners der
/// Anfrage, setzt der Host (<c>with</c>).</summary>
public sealed record AutoTaskPreviewView(IReadOnlyList<string> Next, string? Describe, string? Error, string? InheritedMode = null);

/// <summary>Reine Abbildung für das Fenster „Aufgaben“ (Regeln im Kopf der Datei).</summary>
public static class AutoTaskView
{
    /// <summary>Zahl der nächsten Termine je Aufgabe und in der Vorschau.</summary>
    public const int NextRunCount = 3;

    /// <summary>Läufe je Aufgabe in <c>tasks-state</c> und beim Lesen der Ausgaben: die neuesten; ältere bleiben im
    /// Ordner (<c>tasks.keepRuns</c> bestimmt das Löschen).</summary>
    public const int MaxRunsShown = 50;

    private const int MaxModeChars = 64;

    /// <summary>Fix Aufgaben-Ablehnungen: hinter „Nachfragen“ (wirksames default oder manual [Alias] oder nichts eingetragen) – ein Lauf
    /// mit -p fragt nie, er lehnt ab.</summary>
    private const string InRunSuffix = "; im Lauf wie „Nur erlaubte Werkzeuge“";

    /// <summary>Zustand für <c>tasks-state</c> (Regeln im Kopf der Datei).</summary>
    public static AutoTaskStateView State(IReadOnlyList<AutoTaskInput> tasks, IReadOnlyList<PlannedRun> queued, AutoTaskRunnerState runner,
        IReadOnlyList<string> warnings, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(queued);
        ArgumentNullException.ThrowIfNull(warnings);
        ArgumentNullException.ThrowIfNull(zone);
        var runnerName = RunnerName(runner);
        var showQueue = runner is AutoTaskRunnerState.Self or AutoTaskRunnerState.Other;
        var views = new List<AutoTaskTaskView>(tasks.Count);
        DateTimeOffset? first = null;
        foreach (var input in tasks)
        {
            if (input?.Task is not { } task) continue;
            var next = task.Active ? task.Schedule.NextN(now, zone, NextRunCount) : [];
            if (next.Count > 0 && (first is null || next[0] < first)) first = next[0];

            var given = (input.Runs ?? []).Where(r => r?.Run is not null).ToList();
            var runs = new List<AutoTaskRunView>(given.Count);
            if (showQueue) runs.AddRange(Waiting(task.Id, given, queued, zone));
            runs.AddRange(given.Select(r => RunView(r, zone)));

            var d = Definition(task);
            views.Add(new AutoTaskTaskView(task.Id, d.Name, d.Prompt, d.Folder, d.Schedule, d.Model, d.Effort, d.Approval,
                d.AllowedTools, d.MaxBudgetUsd, d.MaxMinutes, d.ToastOnDone, d.Active, task.Schedule.Describe(),
                next.Select(t => Iso(t, zone)).ToArray(),
                task.Approval == ApprovalMode.Inherit ? InheritedModeText(input.Permission) : null,
                input.Missed, AutoTaskRunPolicy.MissedNote(input.Missed), runs.ToArray(),
                IsoOf(task.ClaudeChangedAt, zone), task.NeedsReview, BeforeView(task.BeforeClaude),
                task.ProposedTools.Count > 0 ? AutoTaskRuleHints.Of(task.ProposedTools) : null));
        }
        return new AutoTaskStateView(runnerName, first is { } f ? Iso(f, zone) : null, views.ToArray(), warnings.ToArray());
    }

    /// <summary>Detail eines Laufs für <c>task-run-detail</c>; <paramref name="outcome"/> null = noch kein Ergebnis gelesen
    /// (läuft oder ohne Ausgabe). <paramref name="stderrHead"/> = Anfang von stderr.log: <c>ClaudeError</c> nur
    /// bei beendetem Lauf ohne Ergebnis, sonst null – die Abbildung bleibt rein, den Text liest der Aufrufer.</summary>
    public static AutoTaskRunDetailView Detail(AutoTaskRunRecord run, AutoTaskOutcome? outcome, TimeZoneInfo zone, string? lastTool = null,
        string? stderrHead = null, AutoTask? task = null)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(zone);
        var view = RunView(new AutoTaskRunInput(run, true, outcome, lastTool), zone);
        var denials = (outcome?.Denials ?? []).Where(d => d is not null)
            .Select(d => DenialView(d, run.AllowedTools)).ToArray();
        var servers = (outcome?.McpServers ?? []).Where(s => s is not null).ToArray();
        return new AutoTaskRunDetailView(run.TaskId, run.RunId, view.State, view.Scheduled, view.Started, view.Ended, run.CatchUp,
            run.Manual, view.Summary, view.CostUsd, view.DurationMs, view.LastTool, view.Detail, outcome?.ResultText,
            outcome?.ErrorText, denials, servers, outcome?.Model, outcome?.PermissionMode,
            run.Ended is not null && HandoffArguments.IsSessionId(outcome?.SessionId),
            run.Ended is not null && outcome is not { HasResult: true } ? stderrHead : null,
            HandoffArguments.IsSessionId(outcome?.SessionId) ? outcome!.SessionId : null,
            AutoTaskFolderHint.Build(run.TaskId, task, run.Started, zone, outcome?.Denials ?? []),
            run.Pid is null && run.State == AutoTaskRunState.Error, run.Notes);
    }

    private static AutoTaskDenialView DenialView(AutoTaskDenial d, IReadOnlyList<string>? allowedTools)
    {
        var advice = AutoTaskRules.For(d);
        var hints = AutoTaskRuleHints.Of(advice.Rules.Concat(advice.Broad));
        return new AutoTaskDenialView(d.Tool, d.Detail, advice.Rules.Count > 0 ? advice.Rules[0] : null,
            d.Command is null ? null : AutoTaskFolderHint.CleanCommand(d.Command, AutoTaskFolderHint.CommandMax, "\n"),
            advice.Rules, advice.FolderChange, advice.Broad, hints, AutoTaskRuleHints.Covering(d.Tool, allowedTools),
            AutoTaskRuleHints.IsConnectorTool(d.Tool), d.Reason, d.ReasonType);
    }

    /// <summary>Vorschau für <c>task-preview-result</c>: <paramref name="readError"/> aus dem Leser, sonst der Satz von
    /// Validate, sonst Termine und Beschreibung.</summary>
    public static AutoTaskPreviewView Preview(AutoTaskSchedule? schedule, string? readError, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (readError is not null) return new AutoTaskPreviewView([], null, readError);
        if (schedule is null) return new AutoTaskPreviewView([], null, "Der Takt fehlt.");
        if (schedule.Validate() is { } error) return new AutoTaskPreviewView([], null, error);
        return new AutoTaskPreviewView(schedule.NextN(now, zone, NextRunCount).Select(t => Iso(t, zone)).ToArray(), schedule.Describe(), null);
    }

    /// <summary>Felder der Aufgabe in der Form von <c>tasks.json</c>; ohne <paramref name="withId"/> mit <c>Id</c> null
    /// (Vorschlag einer neuen Aufgabe, <c>task-prefill</c>).</summary>
    public static AutoTaskDefinitionView Definition(AutoTask task, bool withId = true)
    {
        ArgumentNullException.ThrowIfNull(task);
        return new AutoTaskDefinitionView(withId ? task.Id : null, task.Name, task.Prompt, task.Folder, ScheduleView(task.Schedule),
            task.Model, task.Effort, AutoTaskStore.ApprovalName(task.Approval), task.AllowedTools.ToArray(), task.MaxBudgetUsd,
            task.MaxMinutes, task.ToastOnDone, task.Active);
    }

    /// <summary>Text neben „Wie deine Sitzungen“ (Regeln im Kopf der Datei).</summary>
    public static string InheritedModeText(PermissionDefault? permission)
    {
        if (permission is null) return "bei dir: unbekannt";
        if (permission.Mode is not { } mode) return "bei dir: Nachfragen (nichts eingetragen)" + InRunSuffix;
        var word = ModeWord(mode);
        var inRun = mode is "default" or "manual" ? InRunSuffix : "";
        if (permission.Configured is { } configured)
        {
            var why = permission.Source is PermissionDefaults.SourceLocal or PermissionDefaults.SourceProject
                ? "wirkt im Projekt nicht"
                : "von der Verwaltung gesperrt";
            return $"bei dir: {word ?? Clean(mode)} (eingetragen ist {Clean(configured)}, {why}){inRun}";
        }
        var source = permission.Source switch
        {
            PermissionDefaults.SourceManaged => "von der Verwaltung vorgegeben",
            PermissionDefaults.SourceLocal => "im Projekt lokal eingetragen",
            PermissionDefaults.SourceProject => "im Projekt eingetragen",
            _ => null,
        };
        if (word is not null) return source is null ? $"bei dir: {word} ({mode}){inRun}" : $"bei dir: {word} ({mode}, {source}){inRun}";
        return source is null ? $"bei dir: {Clean(mode)}" : $"bei dir: {Clean(mode)} ({source})";
    }

    /// <summary>Wert von <c>runner</c>: <c>self</c>, <c>other</c>, <c>none</c>, <c>off</c>.</summary>
    public static string RunnerName(AutoTaskRunnerState runner) => runner switch
    {
        AutoTaskRunnerState.Self => "self",
        AutoTaskRunnerState.Other => "other",
        AutoTaskRunnerState.None => "none",
        AutoTaskRunnerState.Off => "off",
        _ => throw new ArgumentOutOfRangeException(nameof(runner)),
    };

    // ---------------------------------------------------------------------------------------------------------------

    private static IEnumerable<AutoTaskRunView> Waiting(string taskId, IReadOnlyList<AutoTaskRunInput> runs, IReadOnlyList<PlannedRun> queued,
        TimeZoneInfo zone)
    {
        var waiting = AutoTaskRunRecord.StateName(AutoTaskRunState.Waiting);
        foreach (var planned in queued)
        {
            if (planned is null || !string.Equals(planned.TaskId, taskId, StringComparison.Ordinal)) continue;
            // Lauf zu diesem Termin steht schon in run.json. Für „von Hand“ gibt es diese Regel nicht mehr: Der Ausführer schreibt queue.json vor dem Start, ein wartendes „Jetzt starten“ ist
            // also immer ein weiteres – es zu verbergen, ließ das zweite Strg+Enter unsichtbar.
            if (!planned.Manual && planned.Scheduled is { } at && runs.Any(r => r.Run.Scheduled == at))
                continue;
            yield return new AutoTaskRunView(null, IsoOf(planned.Scheduled, zone), null, null, waiting, null, null, null,
                planned.CatchUp, planned.Manual, Seen: true, null, null);
        }
    }

    private static AutoTaskRunView RunView(AutoTaskRunInput input, TimeZoneInfo zone)
    {
        var run = input.Run;
        var outcome = input.Outcome;
        return new AutoTaskRunView(run.RunId, IsoOf(run.Scheduled, zone), IsoOf(run.Started, zone), IsoOf(run.Ended, zone),
            AutoTaskRunRecord.StateName(run.State), outcome?.Summary, outcome?.CostUsd, outcome?.DurationMs ?? Span(run),
            run.CatchUp, run.Manual, input.Seen, outcome?.LastTool ?? input.LastTool,
            AutoTaskRunNotes.Display(run.Notes, run.Detail, NoteSurface.Window), run.Notes);
    }

    /// <summary>Ende − Start in Millisekunden, wenn beide da sind und das Ende nicht vor dem Start liegt.</summary>
    private static long? Span(AutoTaskRunRecord run) =>
        run is { Started: { } start, Ended: { } end } && end >= start ? (long)(end - start).TotalMilliseconds : null;

    private static AutoTaskBeforeClaudeView? BeforeView(AutoTaskBeforeClaude? b) => b is null ? null : new(
        b.Name, b.Prompt, ScheduleView(b.Schedule), b.Schedule.Describe(), b.Model, b.Effort, b.MaxMinutes, b.ToastOnDone, b.Active);

    private static AutoTaskScheduleView ScheduleView(AutoTaskSchedule s) => new(
        AutoTaskStore.KindName(s.Kind), s.Interval, s.Times?.Select(AutoTaskStore.ClockText).ToArray(),
        s.StartDate is { } date ? AutoTaskStore.DateText(date) : null, s.StartTime is { } time ? AutoTaskStore.ClockText(time) : null,
        s.Days?.Select(day => (int)day).ToArray(), s.DayOfMonth, s.OnceAt is { } once ? AutoTaskStore.OnceAtText(once) : null, s.Cron);

    private static string? ModeWord(string mode) => mode switch
    {
        "default" or "manual" => "Nachfragen", // manual: Alias für default (https://code.claude.com/docs/en/permission-modes, „Available modes“; …/cli-reference, --permission-mode)
        "acceptEdits" => "Dateien ändern erlaubt",
        "plan" => "nur planen",
        "auto" => "Auto mit Claudes Prüfer",
        "dontAsk" => "nur erlaubte Werkzeuge",
        "bypassPermissions" => "volle Rechte ohne Rückfrage",
        _ => null,
    };

    /// <summary>Wert aus einer Einstellungsdatei zum Anzeigen: Steuerzeichen als Leerzeichen, höchstens 64 Zeichen.</summary>
    private static string Clean(string text)
    {
        var clean = string.Create(text.Length, text, static (span, t) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = char.IsControl(t[i]) ? ' ' : t[i];
        });
        return clean.Length <= MaxModeChars ? clean : clean[..(MaxModeChars - 1)] + "…";
    }

    private static string Iso(DateTimeOffset time, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(time, zone).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static string? IsoOf(DateTimeOffset? time, TimeZoneInfo zone) => time is { } t ? Iso(t, zone) : null;
}
