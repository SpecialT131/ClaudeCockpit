// CentralTasks.cs – reine Regeln der Zentrale für ihren Bereich „Aufgaben“
// Zweck: Stufe des Lesens nach Bereich und Lage der Zentrale,
//        Vorschläge für Modell und Effort aus den Statusdateien der Cockpits, Wortlaut der Hosttexte in der Zentrale.
// Stand: 2026-12-05
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Central;

/// <summary>Regeln des Bereichs „Aufgaben“ der Zentrale.</summary>
public static class CentralTasks
{
    /// <summary>Höchstzahl der Modell-Vorschläge.</summary>
    public const int MaxModels = 8;

    public static bool ReleasesContinueGuard(CentralActionOutcome? outcome) =>
        outcome is not (CentralActionOutcome.Started or CentralActionOutcome.BroughtToFront);

    /// <summary>Stufe des Lesens: minimiert Off; Bereich „Aufgaben“ gezeigt und Zentrale aktiv Full; sonst Events.</summary>
    public static TasksPageStage StageFor(string area, bool minimized, bool active)
    {
        if (minimized) return TasksPageStage.Off;
        return active && string.Equals(area, CentralAreas.Tasks, StringComparison.Ordinal)
            ? TasksPageStage.Full
            : TasksPageStage.Events;
    }

    /// <summary>Modelle (jüngste Sitzung zuerst, ohne Doppel, höchstens <see cref="MaxModels"/>) und Effort der jüngsten
    /// Sitzung mit Effort, aus den lebenden Sitzungen der Statusdateien.</summary>
    public static (IReadOnlyList<string> Models, string? Effort) Suggestions(IReadOnlyList<CockpitStatus> cockpits)
    {
        var live = (cockpits ?? [])
            .Where(c => c is not null
                && string.Equals(c.Kind, CockpitStatusKinds.Session, StringComparison.Ordinal)
                && !string.Equals(c.State, CockpitStates.Ended, StringComparison.Ordinal))
            .OrderByDescending(c => c.Updated)
            .ToList();
        var models = live
            .Select(c => c.Model?.Trim())
            .Where(m => !string.IsNullOrEmpty(m))
            .Select(m => m!)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxModels)
            .ToList();
        var effort = live
            .Select(c => c.Effort?.Trim())
            .FirstOrDefault(e => !string.IsNullOrEmpty(e));
        return (models, effort);
    }

    public static string Wording(string hostText)
    {
        if (string.IsNullOrEmpty(hostText)) return hostText;
        return hostText
            .Replace(HostTexts.TaskNeedsReview, HostTexts.CentralTaskNeedsReview, StringComparison.Ordinal)
            .Replace(HostTexts.TaskNeedsReviewBefore, HostTexts.CentralTaskNeedsReview, StringComparison.Ordinal)
            .Replace(HostTexts.TaskReviewStale, HostTexts.CentralTaskReviewStale, StringComparison.Ordinal)
            .Replace(HostTexts.TaskReviewStaleBefore, HostTexts.CentralTaskReviewStale, StringComparison.Ordinal);
    }

    /// <summary>Wortlaut der Zentrale auch für den gespeicherten Text eines Laufs (<c>run.json</c>, <c>detail</c>) im Zustand. Das Fenster „Aufgaben“ ruft das nicht. Läufe mit <c>notes</c> bildet die Zentrale
    /// aus den Codes neu.</summary>
    public static AutoTaskStateView Wording(AutoTaskStateView state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Tasks.Any(t => t.Runs.Any(r => NeedsWording(r.Detail, r.Notes)))) return state;
        return state with
        {
            Tasks = state.Tasks.Select(t => t with
            {
                Runs = t.Runs.Select(r => NeedsWording(r.Detail, r.Notes) ? r with { Detail = Wording(r.Detail!, r.Notes) } : r).ToArray(),
            }).ToArray(),
        };
    }

    private static bool NeedsWording(string? text, IReadOnlyList<AutoTaskRunNote>? notes) =>
        text is not null && Wording(text, notes) != text;

    /// <summary>Text eines Laufs in der Zentrale: mit <c>notes</c> aus den Codes (Fläche Central; unbekannt → der gespeicherte Text
    /// mit der Ersetzung der zwei Sätze), sonst nur die Ersetzung.</summary>
    private static string Wording(string text, IReadOnlyList<AutoTaskRunNote>? notes) =>
        notes is { Count: > 0 } ? Wording(AutoTaskRunNotes.Display(notes, text, NoteSurface.Central)!) : Wording(text);

    /// <summary>Wie <see cref="Wording(AutoTaskStateView)"/> für das Detail eines Laufs.</summary>
    public static AutoTaskRunDetailView Wording(AutoTaskRunDetailView detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        return NeedsWording(detail.Detail, detail.Notes) ? detail with { Detail = Wording(detail.Detail!, detail.Notes) } : detail;
    }
}
