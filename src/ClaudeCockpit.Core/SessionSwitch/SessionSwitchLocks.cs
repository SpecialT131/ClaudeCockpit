// SessionSwitchLocks.cs
// Stand: 2026-12-11
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.Core.SessionSwitch;

/// <summary>Ein Grund, warum nicht gewechselt wird (<paramref name="Code"/> trägt die Bedeutung).</summary>
public sealed record SessionSwitchReason(string Code, int? Count = null, DateTimeOffset? Until = null);

public sealed record SessionSwitchInputs(DateTimeOffset Now, bool HooksOk, bool ClaudeRunning, string? MainSessionId,
    HandoverScanResult? Scan, SessionSwitchFacts Facts, int RunningMainAgents, MainState MainState, DateTimeOffset? LastBusyAt,
    double? UsedPercent, bool Minimized);

/// <param name="Report"><c>none</c> | <c>present</c> | <c>marked</c> | <c>outdated</c>.</param>
public sealed record MarkState(string Report, DateTimeOffset? Modified);

public static class SessionSwitchLocks
{
    /// <summary>Ein minimiertes Fenster sperrt nicht.</summary>
    public static readonly bool LockWhenMinimized = false;

    /// <summary>Ältestes Ergebnis der Ordnerprüfung, das „Marke unverändert“ noch bestätigt.</summary>
    public static readonly TimeSpan ScanMaxAge = TimeSpan.FromSeconds(4);

    /// <summary>Maßgeblicher Bericht: der jüngste, der eine Marke der Hauptsitzung trägt oder auf <c>-‹sid8›.md</c> endet.</summary>
    public static MarkState Mark(SessionSwitchInputs i)
    {
        ArgumentNullException.ThrowIfNull(i);
        var main = i.MainSessionId;
        if (string.IsNullOrEmpty(main) || i.Scan is not { } scan) return new MarkState("none", null);
        var suffix = "-" + (main.Length > 8 ? main[..8] : main) + ".md";
        HandoverFile? best = null;
        foreach (var f in scan.Files)
        {
            var relevant = string.Equals(f.MarkSessionId, main, StringComparison.Ordinal)
                           || f.FileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
            if (relevant && (best is null || f.Modified > best.Modified)) best = f;
        }
        if (best is null) return new MarkState("none", null);
        if (!string.Equals(best.MarkSessionId, main, StringComparison.Ordinal)) return new MarkState("present", best.Modified);
        // Veraltet: jeder Prompt der Hauptsitzung (auch task-notification, Cron) und jede Verdichtung danach macht die Marke ungültig
        var prompt = i.Facts.LastPrompt;
        if (prompt is not null && prompt.SessionId == main && best.Modified <= prompt.At) return new MarkState("outdated", best.Modified);
        var compact = i.Facts.LastCompact;
        if (compact is not null && compact.SessionId == main && best.Modified <= compact.At) return new MarkState("outdated", best.Modified);
        return new MarkState("marked", best.Modified);
    }

    public static IReadOnlyList<SessionSwitchReason> Availability(SessionSwitchInputs i, SessionSwitchSettings s)
    {
        ArgumentNullException.ThrowIfNull(i);
        ArgumentNullException.ThrowIfNull(s);
        var list = new List<SessionSwitchReason>();
        if (!i.HooksOk || i.MainSessionId is null || i.Facts.LastSessionStart?.SessionId != i.MainSessionId)
            list.Add(new SessionSwitchReason("hooks-off"));
        if (!i.ClaudeRunning) list.Add(new SessionSwitchReason("claude-ended"));
        if (!s.HasLoader) list.Add(new SessionSwitchReason("no-loader"));
        if (i.Scan?.State == HandoverFolderState.Invalid) list.Add(new SessionSwitchReason("folder-invalid"));
        return list;
    }

    public static IReadOnlyList<SessionSwitchReason> Core(SessionSwitchInputs i, SessionSwitchSettings s, MarkState mark) =>
        Core(i, s, mark, LockWhenMinimized);

    internal static IReadOnlyList<SessionSwitchReason> Core(SessionSwitchInputs i, SessionSwitchSettings s, MarkState mark,
        bool lockWhenMinimized)
    {
        ArgumentNullException.ThrowIfNull(i);
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(mark);
        // ohne gültige Marke genau dieser Grund und sonst nichts
        if (mark.Report == "outdated") return [new SessionSwitchReason("mark-outdated")];
        if (mark.Report != "marked" || mark.Modified is not { } modified) return [new SessionSwitchReason("no-mark")];

        var list = new List<SessionSwitchReason>();
        var main = i.MainSessionId;

        // Stop der Hauptsitzung nach der Marke, Arrays ausdrücklich leer
        if (i.Facts.LastStop is not { } stop || stop.SessionId != main || stop.At <= modified)
        {
            list.Add(new SessionSwitchReason("no-stop"));
        }
        else
        {
            if (stop.BackgroundCount is null || stop.CronCount is null) list.Add(new SessionSwitchReason("tasks-unknown"));
            if (stop.BackgroundCount is > 0) list.Add(new SessionSwitchReason("background", stop.BackgroundCount));
            if (stop.CronCount is > 0) list.Add(new SessionSwitchReason("crons", stop.CronCount));
        }

        if (i.RunningMainAgents > 0) list.Add(new SessionSwitchReason("agents", i.RunningMainAgents));
        if (i.MainState == MainState.Working) list.Add(new SessionSwitchReason("claude-working"));
        if (i.MainState == MainState.Waiting) list.Add(new SessionSwitchReason("claude-waiting"));

        // jünger als quietSeconds ist Unruhe; ein zu altes Ergebnis der Ordnerprüfung bestätigt nichts
        var quiet = TimeSpan.FromSeconds(s.QuietSeconds);
        DateTimeOffset? lastBusy = i.Facts.LastWorkAt;
        if (i.LastBusyAt is { } busy && (lastBusy is null || busy > lastBusy)) lastBusy = busy;
        var busyRecently = lastBusy is { } b && i.Now - b < quiet;
        var markYoung = i.Now - modified < quiet;
        var scanStale = i.Scan is not { } scan || i.Now - scan.ScannedAt > ScanMaxAge;
        if (busyRecently || markYoung || scanStale) list.Add(new SessionSwitchReason("quiet"));

        if (lockWhenMinimized && i.Minimized) list.Add(new SessionSwitchReason("minimized"));
        return list;
    }
}
