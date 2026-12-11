// SessionSwitchInputsBuilder.cs – Eingaben der Wechsel-Automatik aus den Fakten des Hosts
// Zweck: baut SessionSwitchInputs für SessionSwitchMachine.Tick, ScanDue und Co. auf dem
//        UI-Thread; kein Datei- und Ordnerzugriff (das Ergebnis der Ordnerprüfung kommt vom Worker). HooksOk =
//        HookSession.HooksActive und Tracker.SessionState().Hooks == „ok“ und ClaudeRunning und Tracker.SessionId ≠ null; fehlt
//        eine Angabe (kein HookSession), gelten die Hooks als nicht ok (nie „frei“). Minimized wörtlich:
//        Fenster minimiert und SessionSwitchLocks.LockWhenMinimized. BusyMemo merkt LastBusyAt, sobald der Zustand
//        der Hauptsitzung nicht Idle ist.
// Stand: 2026-12-11
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.SessionSwitch;

namespace ClaudeCockpit.App.Hosting;

/// <summary>Zeitpunkt, zu dem der Zustand der Hauptsitzung zuletzt nicht <c>Idle</c> war.</summary>
internal sealed class SessionSwitchBusyMemo
{
    /// <summary>Zeitpunkt der letzten Beobachtung mit Zustand ≠ Idle; null, solange keine war.</summary>
    public DateTimeOffset? LastBusyAt { get; private set; }

    /// <summary>Nach jedem <c>MainStatusTracker.Compute</c> (RefreshMainStatus) aufrufen.</summary>
    public void Note(MainState state, DateTimeOffset now)
    {
        if (state != MainState.Idle) LastBusyAt = now;
    }
}

internal static class SessionSwitchInputsBuilder
{
    /// <param name="hooks">Hook-Sitzung des Hauptfensters; null = keine Hooks.</param>
    /// <param name="claudeRunning">Merker <c>MainWindow.ClaudeRunning</c>.</param>
    /// <param name="mainState">Zustand der Hauptsitzung (<c>_lastStatus?.State ?? Idle</c>).</param>
    /// <param name="scan">Jüngstes Ergebnis des Workers (<see cref="SessionSwitchScanWorker.LatestScan"/>).</param>
    /// <param name="windowMinimized"><c>WindowState == WindowState.Minimized</c>.</param>
    public static SessionSwitchInputs Build(DateTimeOffset now, HookSession? hooks, bool claudeRunning, MainState mainState,
        SessionSwitchBusyMemo busy, HandoverScanResult? scan, bool windowMinimized)
    {
        ArgumentNullException.ThrowIfNull(busy);
        var sessionId = hooks?.Tracker.SessionId;
        var hooksOk = hooks is { HooksActive: true } && hooks.Tracker.SessionState().Hooks == "ok" && claudeRunning && sessionId is not null;
        return new SessionSwitchInputs(now, hooksOk, claudeRunning, sessionId, scan,
            hooks?.SwitchFacts.Snapshot() ?? SessionSwitchFacts.Empty,
            hooks?.Tracker.RunningMainAgentCount ?? 0, mainState, busy.LastBusyAt,
            hooks?.Tracker.Usage.MainUsedPercent,
            windowMinimized && SessionSwitchLocks.LockWhenMinimized);
    }
}
