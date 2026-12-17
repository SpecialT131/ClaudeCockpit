// McpTaskEdits.cs – Anlegen, Ändern, Pausieren und Fortsetzen durch Claude (create_task, update_task, set_task_active)
// Stand: 2026-12-17
using System.Collections.ObjectModel;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Eingabe von <c>create_task</c> (Takt schon nach <see cref="McpSchedules.Normalize"/>); null = Standard der
/// neuen Aufgabe (30 min, Hinweis aus, Claudes Modell und Effort).</summary>
public sealed record McpNewTask(string Name, string Prompt, AutoTaskSchedule Schedule, string? Model, string? Effort, int? MaxMinutes,
    bool? ToastOnDone, IReadOnlyList<string>? ProposedTools = null);

/// <summary>Eingabe von <c>update_task</c>: null = nicht genannt; bei Modell und Effort sagt <c>SetModel</c> bzw.
/// <c>SetEffort</c>, ob das Feld genannt ist (dann null oder "" = Claudes Standard).</summary>
public sealed record McpTaskChanges(string? Name, string? Prompt, AutoTaskSchedule? Schedule, bool SetModel, string? Model, bool SetEffort,
    string? Effort, int? MaxMinutes, bool? ToastOnDone, IReadOnlyList<string>? ProposedTools = null)
{
    /// <summary>Kein Feld genannt.</summary>
    public bool IsEmpty => Name is null && Prompt is null && Schedule is null && !SetModel && !SetEffort && MaxMinutes is null
                           && ToastOnDone is null && ProposedTools is null;
}

/// <summary>Ergebnis von <see cref="McpTaskEdits.Update"/>: <c>Task</c> = die gespeicherte Aufgabe, null, wenn nichts
/// gespeichert wurde (unbekannt, Fehler oder nichts geändert); <c>Found</c> false = unbekannte Kennung;
/// <c>PausedForReview</c> = dieser Aufruf hat den Auftrag einer Aufgabe mit Rechten geändert oder einen Vorschlag gespeichert (pausiert, „bitte prüfen“);
/// <c>Errors</c> = Feld → Satz (Schlüssel wie <c>AutoTask.Validate</c>, dazu <c>proposedTools</c>), leer = gespeichert oder nichts zu speichern;
/// <c>Proposed</c> = Zahl der in diesem Aufruf gespeicherten vorgeschlagenen Regeln (0 = keiner gespeichert);
/// <c>AllAlreadyAllowed</c> = ein Vorschlag kam, aber jede Regel war schon erlaubt.</summary>
public sealed record McpUpdateOutcome(AutoTask? Task, bool Found, bool PausedForReview, IReadOnlyDictionary<string, string> Errors,
    int Proposed = 0, bool AllAlreadyAllowed = false);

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
        var proposed = CheckProposal(input.ProposedTools, [], out var proposalErrors);
        if (proposalErrors.Count > 0)
        {
            created = null;
            errors = proposalErrors;
            return tasks;
        }
        var draft = new AutoTask(
            Id: "", Name: input.Name, Prompt: input.Prompt, Folder: folder, Schedule: input.Schedule, Model: Blank(input.Model),
            Effort: Blank(input.Effort), Approval: ApprovalMode.Default, AllowedTools: [], MaxBudgetUsd: null,
            MaxMinutes: input.MaxMinutes ?? AutoTask.DefaultMaxMinutes, ToastOnDone: input.ToastOnDone ?? false,
            Active: proposed.Count == 0,
            CreatedAt: now, ActiveSince: now, LastScheduledRun: null)
        {
            ClaudeChangedAt = WholeSecond(now),
            NeedsReview = proposed.Count > 0,
            ProposedTools = proposed,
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
        var rest = CheckProposal(changes.ProposedTools, old.AllowedTools, out var proposalErrors);
        if (proposalErrors.Count > 0)
        {
            outcome = new McpUpdateOutcome(null, Found: true, PausedForReview: false, proposalErrors);
            return tasks;
        }
        var propose = rest.Count > 0;
        var allAllowed = changes.ProposedTools is { Count: > 0 } && !propose;
        var edited = old with
        {
            Name = changes.Name ?? old.Name,
            Prompt = changes.Prompt ?? old.Prompt,
            Schedule = changes.Schedule ?? old.Schedule,
            Model = changes.SetModel ? Blank(changes.Model) : old.Model,
            Effort = changes.SetEffort ? Blank(changes.Effort) : old.Effort,
            MaxMinutes = changes.MaxMinutes ?? old.MaxMinutes,
            ToastOnDone = changes.ToastOnDone ?? old.ToastOnDone,
            ProposedTools = propose ? rest : old.ProposedTools,
        };
        if (edited == old)   // die Vermerke sind hier noch die alten – gleich heißt „nichts geändert“
        {
            outcome = new McpUpdateOutcome(null, Found: true, PausedForReview: false, NoErrors, AllAlreadyAllowed: allAllowed);
            return tasks;
        }

        // ein neuer Auftrag (ordinal) an einer Aufgabe mit Rechten → pausieren, „bitte prüfen“.
        // Werkzeug-Vorschläge: ein Vorschlag pausiert ebenso, auch bei einer Aufgabe ohne Rechte.
        var pause = (old.HasRights && !string.Equals(edited.Prompt, old.Prompt, StringComparison.Ordinal)) || propose;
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
        outcome = new McpUpdateOutcome(saved, Found: true, PausedForReview: saved is not null && pause, errors,
            Proposed: saved is not null && propose ? rest.Count : 0, AllAlreadyAllowed: allAllowed);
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
        if (name is not null && AutoTask.HasBidiControl(name)) (errors ??= new(StringComparer.Ordinal))["name"] = "Der Name enthält Steuerzeichen der Schreibrichtung.";
        if (prompt is not null && AutoTask.HasBidiControl(prompt)) (errors ??= new(StringComparer.Ordinal))["prompt"] = "Der Auftrag enthält Steuerzeichen der Schreibrichtung.";
        return errors is null ? NoErrors : errors;
    }

    /// <summary>Prüft einen Vorschlag: null = nicht genannt (leere Liste); je Regel <see cref="AutoTask.ProposedRuleError"/>, Doppel
    /// (ordinal) und schon <paramref name="allowed"/>e fallen weg, Summe mit <paramref name="allowed"/> höchstens
    /// <see cref="AutoTask.MaxRules"/>. Fehler unter „proposedTools“.</summary>
    private static IReadOnlyList<string> CheckProposal(IReadOnlyList<string>? proposal, IReadOnlyList<string> allowed,
        out IReadOnlyDictionary<string, string> errors)
    {
        errors = NoErrors;
        if (proposal is null || proposal.Count == 0) return [];
        var rest = new List<string>();
        var seen = new HashSet<string>(allowed, StringComparer.Ordinal);
        foreach (var rule in proposal)
        {
            var problem = rule is null ? "Eine vorgeschlagene Regel ist leer." : AutoTask.ProposedRuleError(rule);
            if (problem is not null)
            {
                errors = new Dictionary<string, string>(StringComparer.Ordinal) { ["proposedTools"] = problem };
                return [];
            }
            if (seen.Add(rule!)) rest.Add(rule!);
        }
        if (allowed.Count + rest.Count > AutoTask.MaxRules)
        {
            errors = new Dictionary<string, string>(StringComparer.Ordinal)
                { ["proposedTools"] = $"Höchstens {AutoTask.MaxRules} Regeln zusammen mit den schon erlaubten." };
            return [];
        }
        return rest;
    }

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
