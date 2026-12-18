// UpdateWindowList.cs – Liste der Fenster für die erweiterte Ansicht des Update-Dialogs
// Stand: 2026-12-17
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Update;

/// <summary>Ein Fenster der Liste (Kind „session“ oder „central“; State = working, waiting, done, idle oder ended).</summary>
public sealed record UpdateWindowRow(string Kind, string Name, string State, bool NewSession, bool NoStartArgs, bool Attached);

/// <summary>Tatsachen der erweiterten Ansicht: Fenster, Hintergrund-Sitzungen, laufende Läufe automatischer Aufgaben.</summary>
public sealed record UpdateDialogFacts(IReadOnlyList<UpdateWindowRow> Windows, int BackgroundSessions, int TaskRuns);

public static class UpdateWindowList
{
    public static UpdateDialogFacts Build(IReadOnlyList<CockpitStatus> living, int taskRuns)
    {
        ArgumentNullException.ThrowIfNull(living);
        var rows = new List<UpdateWindowRow>(living.Count);
        var background = 0;
        foreach (var status in living.Where(s => s.Kind != CockpitStatusKinds.Central).OrderBy(s => s.Started))
        {
            var ended = string.Equals(status.State, CockpitStates.Ended, StringComparison.Ordinal);
            var attached = status.AttachedTo is { Length: > 0 };
            rows.Add(new UpdateWindowRow(CockpitStatusKinds.Session, HostTexts.FolderName(status.Cwd), status.State,
                NewSession: !attached && !ended && !HandoffArguments.IsSessionId(status.SessionId),
                NoStartArgs: !ended && status.ClaudeArgs == true, attached));
            background += Math.Max(0, status.Background);
        }
        foreach (var status in living.Where(s => s.Kind == CockpitStatusKinds.Central).OrderBy(s => s.Started))
        {
            rows.Add(new UpdateWindowRow(CockpitStatusKinds.Central, "", status.State, NewSession: false, NoStartArgs: false, Attached: false));
            background += Math.Max(0, status.Background);
        }
        return new UpdateDialogFacts(rows.AsReadOnly(), background, Math.Max(0, taskRuns));
    }
}
