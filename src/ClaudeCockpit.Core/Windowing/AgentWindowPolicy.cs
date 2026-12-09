// AgentWindowPolicy.cs – Regeln der Automatik des Agentenfensters: Zählung aktiver Agenten (AgentWindowAutomation) und
//                        Zustände zu / auto offen / von Hand offen / gesperrt (AgentWindowPolicy); reine Logik, ohne
//                        Fenster, ohne Uhr, ohne Protokoll
// Stand: 2026-11-03
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Teams;

namespace ClaudeCockpit.Core.Windowing;

/// <summary>Zählung eines Takts für die Automatik.</summary>
/// <param name="Active">Agenten mit Zustand <c>running</c> oder <c>waiting</c>.</param>
/// <param name="HoldsOpen">true hält ein automatisch geöffnetes Fenster offen.</param>
/// <param name="RunningRuns">Schlüssel der Läufe <c>running</c>, Reihenfolge des Schnappschusses, ohne Doppelte.</param>
public sealed record AutomationCounts(int Active, bool HoldsOpen, IReadOnlyList<string> RunningRuns);

/// <summary>Zählt aktive Agenten, laufende Läufe und ob etwas das Fenster offen hält.</summary>
public static class AgentWindowAutomation
{
    /// <summary>Zählung aus Schnappschuss des Trackers und Teams (<c>AgentTracker.GetTeams().Teams</c>).</summary>
    public static AutomationCounts Count(TrackerSnapshot snapshot, IReadOnlyList<TeamDto> teams)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(teams);

        var active = 0;
        foreach (var agent in snapshot.Agents)
            if (agent.State is "running" or "waiting") active++;

        List<string>? runs = null;
        foreach (var run in snapshot.Workflows)
        {
            if (run.State != "running") continue;
            runs ??= [];
            if (!runs.Contains(run.Key, StringComparer.Ordinal)) runs.Add(run.Key);
        }
        IReadOnlyList<string> running = runs ?? (IReadOnlyList<string>)[];

        var holds = active > 0 || running.Count > 0 || AnyTeamHoldsOpen(teams, snapshot.Agents);
        return new AutomationCounts(active, holds, running);
    }

    private static bool AnyTeamHoldsOpen(IReadOnlyList<TeamDto> teams, IReadOnlyList<AgentSummary> agents)
    {
        Dictionary<string, string>? states = null;
        foreach (var team in teams)
        {
            if (team.Ended) continue;
            foreach (var member in team.Members)
            {
                if (string.Equals(member.Name, TeamReader.LeadName, StringComparison.Ordinal)) continue;
                states ??= StatesById(agents);
                if (!states.TryGetValue(member.AgentId, out var state) || !IsFinal(state)) return true;
            }
        }
        return false;
    }

    private static Dictionary<string, string> StatesById(IReadOnlyList<AgentSummary> agents)
    {
        var states = new Dictionary<string, string>(agents.Count, StringComparer.Ordinal);
        foreach (var agent in agents) states.TryAdd(agent.Id, agent.State);   // doppelte Kennung: der erste gilt
        return states;
    }

    private static bool IsFinal(string state) => state is "done" or "error" or "stopped" or "ended";
}

/// <summary>Zustand des Agentenfensters aus Sicht der Automatik.</summary>
public enum AgentWindowMode
{
    /// <summary>zu</summary>
    Closed,

    /// <summary>automatisch geöffnet; schließt nach der Frist</summary>
    AutoOpen,

    /// <summary>von Hand geöffnet oder von Hand übernommen; schließt nie selbst</summary>
    ManualOpen,

    /// <summary>automatisch geöffnet und von Hand geschlossen</summary>
    Locked,
}

/// <summary>Einstellungen der Automatik.</summary>
/// <param name="Threshold"><c>monitor.thresholdAgents</c>; ≤ 0 = nie über die Zahl.</param>
/// <param name="OpenOnWorkflow"><c>monitor.openOnWorkflow</c>.</param>
/// <param name="IdleClose"><c>monitor.idleCloseSeconds</c> als Frist.</param>
public sealed record AutomationSettings(int Threshold, bool OpenOnWorkflow, TimeSpan IdleClose)
{
    /// <summary>Werte aus der Konfiguration.</summary>
    public static AutomationSettings From(CockpitConfig c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new AutomationSettings(c.MonitorThresholdAgents, c.MonitorOpenOnWorkflow,
                                      TimeSpan.FromSeconds(c.MonitorIdleCloseSeconds));
    }
}

/// <summary>Entscheidung eines Takts.</summary>
/// <param name="Action"><see cref="NoneAction"/>, <see cref="OpenAction"/> oder <see cref="CloseAction"/>.</param>
/// <param name="Reason">bei <c>open</c>: <see cref="WorkflowReason"/> oder <see cref="ThresholdReason"/>; sonst null.</param>
/// <param name="RunKey">bei <c>open</c>/<c>workflow</c>: Schlüssel des neuen Laufs (Ziel); sonst null.</param>
public sealed record AutomationDecision(string Action, string? Reason, string? RunKey)
{
    public const string NoneAction = "none";
    public const string OpenAction = "open";
    public const string CloseAction = "close";
    public const string WorkflowReason = "workflow";
    public const string ThresholdReason = "threshold";

    /// <summary>nichts tun (gemeinsame Instanz)</summary>
    public static AutomationDecision None { get; } = new(NoneAction, null, null);

    /// <summary>automatisch geöffnetes Fenster schließen (gemeinsame Instanz)</summary>
    public static AutomationDecision Close { get; } = new(CloseAction, null, null);

    /// <summary>öffnen, weil die Schwelle erreicht ist (gemeinsame Instanz)</summary>
    public static AutomationDecision OpenForThreshold { get; } = new(OpenAction, ThresholdReason, null);

    /// <summary>öffnen bzw. bei offenem Fenster nur das Ziel setzen: neuer Lauf <paramref name="runKey"/>.</summary>
    public static AutomationDecision OpenForRun(string runKey) => new(OpenAction, WorkflowReason, runKey);
}

/// <summary>Zustandsmaschine der Automatik (Regeln im Kopf der Datei).</summary>
public sealed class AgentWindowPolicy(AutomationSettings settings)
{
    /// <summary>So lange muss die Zahl über der Schwelle bleiben, bevor sie öffnet.</summary>
    public static readonly TimeSpan EdgeHold = TimeSpan.FromSeconds(1);

    private AutomationSettings _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly HashSet<string> _runs = new(StringComparer.Ordinal);   // Läufe running im vorigen Tick
    private bool _baselined;
    private int _lastActive;
    private bool _armed;              // die Zahl lag seit der letzten Flanke unter der Schwelle
    private TimeSpan? _edgeSince;     // Beginn einer Flanke, die noch nicht EdgeHold gehalten ist
    private TimeSpan? _idleSince;     // Beginn der Frist zum Schließen (nur auto offen)
    private bool _closeSent;          // close dieser Ruhephase schon geliefert

    /// <summary>Aktueller Zustand.</summary>
    public AgentWindowMode Mode { get; private set; } = AgentWindowMode.Closed;

    /// <summary>Zählt jeden Wechsel des Zustands: jede Meldung des Hosts (Opened, ClosedByHand, MadeManual, Closed) und
    /// jeden Wechsel im Takt (gesperrt → zu). Einstellungen zählen nicht (Kopf, „Wartendes Öffnen“).</summary>
    public int Version { get; private set; }

    /// <summary>true, wenn ein <c>open</c> mit Grund <paramref name="reason"/>, geliefert bei <see cref="Version"/> =
    /// <paramref name="version"/>, noch gilt: seitdem kein Wechsel des Zustands, und der Schalter seines Grunds ist noch
    /// an (Lauf: OpenOnWorkflow; Schwelle: Threshold &gt; 0). Ein anderer Grund → false.</summary>
    public bool StillWants(string? reason, int version) =>
        version == Version && reason switch
        {
            AutomationDecision.WorkflowReason => _settings.OpenOnWorkflow,
            AutomationDecision.ThresholdReason => _settings.Threshold > 0,
            _ => false,
        };

    /// <summary>Ein Takt: <paramref name="pointerOrFocusInside"/> = Maus über dem Agentenfenster oder es ist aktiv;
    /// <paramref name="now"/> = monotone Zeit des Hosts.</summary>
    public AutomationDecision Tick(AutomationCounts counts, bool pointerOrFocusInside, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(counts);
        var newRun = NewRun(counts.RunningRuns);
        var edge = Edge(counts.Active, now);
        _baselined = true;

        switch (Mode)
        {
            case AgentWindowMode.Closed:
                return OpenFromClosed(newRun, edge);

            case AgentWindowMode.Locked:
                if (newRun is not null)
                {
                    if (_settings.OpenOnWorkflow) return AutomationDecision.OpenForRun(newRun);
                    SetMode(AgentWindowMode.Closed);
                    return OpenFromClosed(null, edge);
                }
                if (counts.RunningRuns.Count == 0 && (_settings.Threshold <= 0 || counts.Active < _settings.Threshold))
                    SetMode(AgentWindowMode.Closed);
                return AutomationDecision.None;

            case AgentWindowMode.AutoOpen:
                if (IdleElapsed(counts.HoldsOpen, pointerOrFocusInside, now)) return AutomationDecision.Close;
                return newRun is not null && _settings.OpenOnWorkflow
                    ? AutomationDecision.OpenForRun(newRun)   // Ziel setzen (5.1)
                    : AutomationDecision.None;

            default:   // ManualOpen: schließt nie selbst, ein neuer Lauf ändert das Ziel nicht
                return AutomationDecision.None;
        }
    }

    /// <summary>Der Host hat das Fenster geöffnet: <paramref name="automatic"/> nach einem <c>open</c> der Policy, sonst
    /// von Hand (Knopf, Toast, Kachel).</summary>
    public void Opened(bool automatic)
    {
        Report(automatic && Mode != AgentWindowMode.ManualOpen ? AgentWindowMode.AutoOpen : AgentWindowMode.ManualOpen);
    }

    public void ClosedByHand()
    {
        Report(Mode switch
        {
            AgentWindowMode.AutoOpen or AgentWindowMode.ManualOpen => AgentWindowMode.Locked,
            _ => Mode,
        });
    }

    public void MadeManual() => Report(AgentWindowMode.ManualOpen);

    /// <summary>Das Fenster ist zu: nach <c>close</c> der Policy oder wenn der Host nicht öffnen konnte.</summary>
    public void Closed() => Report(AgentWindowMode.Closed);

    /// <summary>Neue Einstellungen gelten sofort (Regeln im Kopf der Datei).</summary>
    public void Apply(AutomationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var thresholdChanged = settings.Threshold != _settings.Threshold;
        _settings = settings;
        if (thresholdChanged && _baselined)
        {
            _armed = settings.Threshold > 0 && _lastActive < settings.Threshold;
            _edgeSince = null;
        }
    }

    private AutomationDecision OpenFromClosed(string? newRun, bool edge)
    {
        if (newRun is not null && _settings.OpenOnWorkflow) return AutomationDecision.OpenForRun(newRun);
        return edge ? AutomationDecision.OpenForThreshold : AutomationDecision.None;
    }

    /// <summary>Jüngster neuer Lauf dieses Takts (null in der Grundlinie); merkt die Läufe für den nächsten Takt.</summary>
    private string? NewRun(IReadOnlyList<string> running)
    {
        string? newest = null;
        if (_baselined)
            foreach (var key in running)
                if (!_runs.Contains(key)) newest = key;
        _runs.Clear();
        foreach (var key in running) _runs.Add(key);
        return newest;
    }

    /// <summary>true, wenn in diesem Takt eine Flanke der Schwelle EdgeHold gehalten ist (einmal je Flanke).</summary>
    private bool Edge(int active, TimeSpan now)
    {
        _lastActive = active;
        var threshold = _settings.Threshold;
        if (threshold <= 0)
        {
            _edgeSince = null;
            return false;
        }
        if (!_baselined || active < threshold)
        {
            _armed = active < threshold;
            _edgeSince = null;
            return false;
        }
        if (!_armed) return false;
        _edgeSince ??= now;
        if (now - _edgeSince.Value < EdgeHold) return false;
        _armed = false;
        _edgeSince = null;
        return true;
    }

    /// <summary>Frist zum Schließen: true einmal je Ruhephase, wenn sie abgelaufen ist.</summary>
    private bool IdleElapsed(bool holdsOpen, bool inside, TimeSpan now)
    {
        if (holdsOpen || inside)
        {
            ResetIdle();
            return false;
        }
        _idleSince ??= now;
        if (_closeSent || now - _idleSince.Value < _settings.IdleClose) return false;
        _closeSent = true;
        return true;
    }

    /// <summary>Meldung des Hosts: neuer Zustand, Frist zurück; zählt immer als Wechsel (<see cref="Version"/>).</summary>
    private void Report(AgentWindowMode mode)
    {
        Mode = mode;
        Version++;
        ResetIdle();
    }

    /// <summary>Wechsel im Takt; zählt nur, wenn sich der Zustand ändert.</summary>
    private void SetMode(AgentWindowMode mode)
    {
        if (Mode == mode) return;
        Mode = mode;
        Version++;
    }

    private void ResetIdle()
    {
        _idleSince = null;
        _closeSent = false;
    }
}
