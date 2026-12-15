// McpTaskEdits.cs – Anlegen, Ändern, Pausieren und Fortsetzen durch Claude (create_task, update_task, set_task_active)
// Stand: 2026-12-12
using System.Collections.ObjectModel;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Eingabe von <c>create_task</c> (Takt schon nach <see cref="McpSchedules.Normalize"/>); null = Standard der
/// neuen Aufgabe (30 min, Hinweis aus, Claudes Modell und Effort).</summary>
public sealed record McpNewTask(string Name, string Prompt, AutoTaskSchedule Schedule, string? Model, string? Effort, int? MaxMinutes,
    bool? ToastOnDone);

/// <summary>Eingabe von <c>update_task</c>: null = nicht genannt; bei Modell und Effort sagt <c>SetModel</c> bzw.
/// <c>SetEffort</c>, ob das Feld genannt ist (dann null oder "" = Claudes Standard).</summary>
public sealed record McpTaskChanges(string? Name, string? Prompt, AutoTaskSchedule? Schedule, bool SetModel, string? Model, bool SetEffort,
    string? Effort, int? MaxMinutes, bool? ToastOnDone)
{
    /// <summary>Kein Feld genannt.</summary>
    public bool IsEmpty => Name is null && Prompt is null && Schedule is null && !SetModel && !SetEffort && MaxMinutes is null
                           && ToastOnDone is null;
}

/// <summary>Ergebnis von <see cref="McpTaskEdits.Update"/>: <c>Task</c> = die gespeicherte Aufgabe, null, wenn nichts
/// gespeichert wurde (unbekannt, Fehler oder nichts geändert); <c>Found</c> false = unbekannte Kennung;
/// <c>PausedForReview</c> = dieser Aufruf hat den Auftrag einer Aufgabe mit Rechten geändert (pausiert, „bitte prüfen“);
/// <c>Errors</c> = Feld → Satz (Schlüssel wie <c>AutoTask.Validate</c>), leer = gespeichert oder nichts zu speichern.</summary>
public sealed record McpUpdateOutcome(AutoTask? Task, bool Found, bool PausedForReview, IReadOnlyDictionary<string, string> Errors);

/// <summary>Ergebnis von <see cref="McpTaskEdits.SetActive"/>.</summary>
public enum McpSetActiveResult { Done, Unchanged, NotFound, NeedsReview }

/// <summary>Änderungen durch Claude (Regeln im Kopf der Datei).</summary>
public static class McpTaskEdits
{
    /// <summary>Neue Aufgabe aus <paramref name="input"/> im Ordner <paramref name="folder"/> (Regeln im Kopf).</summary>
    /// <param name="created">Die angelegte Aufgabe; null bei Fehlern.</param>
    /// <param name="errors">Feld → Satz; leer = angelegt.</param>
    public static IReadOnlyList<AutoTask> Create(IReadOnlyList<AutoTask> tasks, McpNewTask input, string folder, DateTimeOffset now,
        out AutoTask? created, out IReadOnlyDictionary<string, string> errors)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(folder);
        // Steuerzeichen der Schreibrichtung nur bei Eingaben von Claude – nichts geändert, Liste dieselbe Instanz.
        if (BidiErrors(input.Name, input.Prompt) is { Count: > 0 } bidi)
        {
            created = null;
            errors = bidi;
            return tasks;
        }
        var draft = new AutoTask(
            Id: "", Name: input.Name, Prompt: input.Prompt, Folder: folder, Schedule: input.Schedule, Model: Blank(input.Model),
            Effort: Blank(input.Effort), Approval: ApprovalMode.Default, AllowedTools: [], MaxBudgetUsd: null,
            MaxMinutes: input.MaxMinutes ?? AutoTask.DefaultMaxMinutes, ToastOnDone: input.ToastOnDone ?? false, Active: true,
            CreatedAt: now, ActiveSince: now, LastScheduledRun: null)
        {
            ClaudeChangedAt = WholeSecond(now),
        };
        // Prüfung, eindeutiger Name, Kennung und Einsetzen wie beim Speichern im Fenster.
        return AutoTaskEdits.Save(tasks, null, draft, now, out created, out errors);
    }

    /// <summary>Ändert die genannten Felder der Aufgabe <paramref name="taskId"/> (Regeln im Kopf).</summary>
    public static IReadOnlyList<AutoTask> Update(IReadOnlyList<AutoTask> tasks, string taskId, McpTaskChanges changes, DateTimeOffset now,
        out McpUpdateOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(taskId);
        ArgumentNullException.ThrowIfNull(changes);
        var index = IndexOf(tasks, taskId);
        if (index < 0)
        {
            outcome = new McpUpdateOutcome(null, Found: false, PausedForReview: false, NoErrors);
            return tasks;
        }

        if (BidiErrors(changes.Name, changes.Prompt) is { Count: > 0 } bidi)
        {
            outcome = new McpUpdateOutcome(null, Found: true, PausedForReview: false, bidi);
            return tasks;
        }

        var old = tasks[index];
        var edited = old with
        {
            Name = changes.Name ?? old.Name,
            Prompt = changes.Prompt ?? old.Prompt,
            Schedule = changes.Schedule ?? old.Schedule,
            Model = changes.SetModel ? Blank(changes.Model) : old.Model,
            Effort = changes.SetEffort ? Blank(changes.Effort) : old.Effort,
            MaxMinutes = changes.MaxMinutes ?? old.MaxMinutes,
            ToastOnDone = changes.ToastOnDone ?? old.ToastOnDone,
        };
        if (edited == old)   // die Vermerke sind hier noch die alten – gleich heißt „nichts geändert“
        {
            outcome = new McpUpdateOutcome(null, Found: true, PausedForReview: false, NoErrors);
            return tasks;
        }

        // ein neuer Auftrag (ordinal) an einer Aufgabe mit Rechten → pausieren, „bitte prüfen“.
        var pause = old.HasRights && !string.Equals(edited.Prompt, old.Prompt, StringComparison.Ordinal);
        var draft = edited with
        {
            Active = old.Active && !pause,
            ClaudeChangedAt = WholeSecond(now),
            NeedsReview = old.NeedsReview || pause,
            // Vorstand nur beim Übergang zu „bitte prüfen“; sonst bleibt der vorhandene.
            BeforeClaude = pause && !old.NeedsReview ? AutoTaskBeforeClaude.Of(old) : old.BeforeClaude,
        };
        // ForSave behält Id, CreatedAt, LastScheduledRun und setzt ActiveSince nur bei neuem Takt.
        var result = AutoTaskEdits.Save(tasks, taskId, draft, now, out var saved, out var errors);
        outcome = new McpUpdateOutcome(saved, Found: true, PausedForReview: saved is not null && pause, errors);
        return result;
    }

    /// <summary>Pausieren (<paramref name="active"/> false) oder Fortsetzen durch Claude (Regeln im Kopf).</summary>
    public static IReadOnlyList<AutoTask> SetActive(IReadOnlyList<AutoTask> tasks, string taskId, bool active, DateTimeOffset now,
        out McpSetActiveResult result)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(taskId);
        var index = IndexOf(tasks, taskId);
        if (index < 0)
        {
            result = McpSetActiveResult.NotFound;
            return tasks;
        }
        var task = tasks[index];
        if (active && task.NeedsReview)
        {
            result = McpSetActiveResult.NeedsReview;
            return tasks;
        }
        if (task.Active == active)
        {
            result = McpSetActiveResult.Unchanged;
            return tasks;
        }
        var list = tasks.ToList();
        list[index] = task.WithActive(active, now) with { ClaudeChangedAt = WholeSecond(now) };
        result = McpSetActiveResult.Done;
        return list;
    }

    private static IReadOnlyDictionary<string, string> BidiErrors(string? name, string? prompt)
    {
        Dictionary<string, string>? errors = null;
        if (name is not null && HasBidiControl(name)) (errors ??= new(StringComparer.Ordinal))["name"] = "Der Name enthält Steuerzeichen der Schreibrichtung.";
        if (prompt is not null && HasBidiControl(prompt)) (errors ??= new(StringComparer.Ordinal))["prompt"] = "Der Auftrag enthält Steuerzeichen der Schreibrichtung.";
        return errors is null ? NoErrors : errors;
    }

    private static bool HasBidiControl(string text) =>
        text.Any(c => c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'));

    private static readonly IReadOnlyDictionary<string, string> NoErrors = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>„von Claude“ auf ganze Sekunden.</summary>
    private static DateTimeOffset WholeSecond(DateTimeOffset now) => now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

    /// <summary>null oder "" = Claudes Standard.</summary>
    private static string? Blank(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static int IndexOf(IReadOnlyList<AutoTask> tasks, string taskId)
    {
        for (var i = 0; i < tasks.Count; i++)
        {
            if (tasks[i] is { } task && string.Equals(task.Id, taskId, StringComparison.Ordinal)) return i;
        }
        return -1;
    }
}
