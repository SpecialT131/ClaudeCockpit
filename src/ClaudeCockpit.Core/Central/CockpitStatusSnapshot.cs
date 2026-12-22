// CockpitStatusSnapshot.cs – Statusdatei eines Cockpits aus seinen vorhandenen Zuständen (rein) und die Zeiten since/seen
// Zweck: Das Hauptfenster sammelt bei jedem Anlass (Zustandswechsel, OSC
//        7501, Agenten-Takt mit SessionStart und Statuszeile, Aktivierung eines Fensters, Ende von Claude) die Fakten in
//        CockpitStatusFacts; From bildet daraus den Eintrag, den CockpitStatusWriter (App) gedrosselt schreibt.
//        CockpitStatusTimes führt die Zeiten since (letzter Zustandswechsel) und seen (zuletzt irgendein Fenster des
//        Cockpits aktiv) für DeriveState.
// Stand: 2026-12-22
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Central;

/// <summary>Was das Cockpit für seine Statusdatei weiß (Regeln im Kopf der Datei).</summary>
/// <param name="Pid">Prozessnummer des Cockpits.</param>
/// <param name="Started">Startzeit des Prozesses in Unix-Millisekunden (UTC).</param>
/// <param name="Hwnd">Handle des Hauptfensters.</param>
/// <param name="Cwd">Arbeitsordner der Sitzung.</param>
/// <param name="SessionId">Hauptsitzung des Trackers (folgt SessionStart, /clear, /resume); null ohne Hooks.</param>
/// <param name="ProjectDir">Claudes Projektordner der Hauptsitzung.</param>
/// <param name="Title">Titel der Hauptsitzung.</param>
/// <param name="Main">Zustand der Hauptsitzung (<c>MainStatusTracker.Compute</c>).</param>
/// <param name="ClaudeEnded">Claude ist beendet (Ende-Anzeige) bzw. kann nicht starten.</param>
/// <param name="Attention">Wartende des letzten Takts (ohne Hooks null).</param>
/// <param name="ProgramWaitKind">Art des Wartens aus OSC 7501, solange die letzte Meldung blocked ist.</param>
/// <param name="Since">Zeit des letzten Zustandswechsels (<see cref="CockpitStatusTimes"/>).</param>
/// <param name="Seen">Zeit, zu der zuletzt ein Fenster des Cockpits aktiv war (<see cref="CockpitStatusTimes"/>).</param>
/// <param name="Session">Sitzungszustand des Trackers (Modell, Effort); null ohne Hooks.</param>
/// <param name="Usage">Balken „Woche“ und „Kontext“ (<c>UsageState.Snapshot</c>); null ohne Hooks.</param>
/// <param name="Tracker">Letzter Schnappschuss des Trackers (Agenten, Hintergrund-Sitzungen); null ohne Tracker bzw. vor
/// dem ersten Handschlag (auch ein angehängtes Cockpit hat einen, dann ohne Agenten).</param>
/// <param name="EndHint">Hinweis des letzten Endes (<c>TerminalSessionController.EndHint</c>).</param>
/// <param name="ClaudePid">Nummer des <c>claude.exe</c> dieses Cockpits, auch nach dem Ende.</param>
/// <param name="Now">Zeit des Schnappschusses.</param>
/// <param name="DoneHeld">Der Tracker hält „fertig“ wegen laufender Agenten der Hauptsitzung zurück; ohne Tracker false.</param>
/// <param name="AttachedTo">Kurzkennung aus <c>attach ‹id›</c> der Claude-Argumente, sonst null.</param>
/// <param name="Frame">Lage im Rahmen der Zentrale, sonst null.</param>
/// <param name="ClaudeArgs">Das Cockpit hat eigene Claude-Argumente; <c>From</c> schreibt das Feld nur bei <c>true</c>.</param>
/// <param name="LastInput">Letzte Eingabe des Nutzers in Unix-Millisekunden, sonst null.</param>
/// <param name="PromptEmpty">Eingabezeile leer; null = unbekannt.</param>
public sealed record CockpitStatusFacts(
    int Pid,
    long Started,
    long Hwnd,
    string? Cwd,
    string? SessionId,
    string? ProjectDir,
    string? Title,
    MainState Main,
    bool ClaudeEnded,
    AttentionSnapshot? Attention,
    string? ProgramWaitKind,
    DateTimeOffset? Since,
    DateTimeOffset? Seen,
    SessionStateDto? Session,
    UsageBarsDto? Usage,
    TrackerSnapshot? Tracker,
    string? EndHint,
    int? ClaudePid,
    DateTimeOffset Now,
    bool DoneHeld = false,
    string? AttachedTo = null,
    string? Frame = null,
    bool ClaudeArgs = false,
    long? LastInput = null,
    bool? PromptEmpty = null);

/// <summary>Eintrag der Statusdatei aus den Fakten eines Cockpits (Regeln im Kopf der Datei).</summary>
public static class CockpitStatusSnapshot
{
    /// <summary>Höchstlänge des Titels in der Statusdatei.</summary>
    public const int MaxTitleChars = 200;

    /// <summary>Eintrag der Art <see cref="CockpitStatusKinds.Session"/> aus <paramref name="facts"/> und dem Raum des
    /// Archivdienstes <paramref name="archiveRoom"/>;
    /// rein, wirft nur bei null.</summary>
    public static CockpitStatus From(CockpitStatusFacts facts, ArchiveRoom? archiveRoom = null)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var state = CockpitStatusRules.DeriveState(facts.Main, facts.ClaudeEnded, facts.Since, facts.Seen, facts.DoneHeld);
        return new CockpitStatus(
            Kind: CockpitStatusKinds.Session,
            Pid: facts.Pid,
            Started: facts.Started,
            Hwnd: facts.Hwnd,
            Cwd: facts.Cwd,
            ProjectDir: facts.ProjectDir,
            SessionId: NullIfBlank(facts.SessionId),
            Title: ClipTitle(facts.Title),
            State: state,
            WaitingFor: state == CockpitStates.Waiting ? WaitingFor(facts.Attention, facts.ProgramWaitKind) : null,
            Since: facts.Since,
            Seen: facts.Seen,
            Model: NullIfBlank(facts.Session?.Model) ?? NullIfBlank(facts.Session?.ModelId),
            Effort: NullIfBlank(facts.Session?.Effort),
            Context: facts.Usage?.Context is { Tokens: { } used } context ? new StatusContext(used, context.WindowSize) : null,
            Agents: Agents(facts.Tracker),
            Background: facts.Tracker?.Background?.Sessions.Count ?? 0,
            Quota: CentralQuota.FromUsageBars(facts.Usage, facts.Now),
            EndHint: facts.ClaudeEnded ? NullIfBlank(facts.EndHint) : null,
            Updated: facts.Now,
            ClaudePid: facts.ClaudePid is > 0 ? facts.ClaudePid : null,
            AttachedTo: HookOrigin.IsValidJobId(facts.AttachedTo) ? facts.AttachedTo : null,
            Frame: facts.Frame is CockpitFrameStates.Framed or CockpitFrameStates.Detached ? facts.Frame : null,
            ArchiveRoom: archiveRoom is { } room ? new StatusArchiveRoom(room.Drive, room.FreeBytes, room.NeededBytes) : null,
            ClaudeArgs: facts.ClaudeArgs ? true : null,
            LastInput: facts.LastInput,
            PromptEmpty: facts.PromptEmpty,
            Ultracode: facts.Session?.Ultracode == true ? true : null);
    }

    /// <summary>Art des Wartens: OSC 7501, dann die jüngste Freigabe der Hauptsitzung, dann die älteste übrige.</summary>
    private static string? WaitingFor(AttentionSnapshot? attention, string? programKind)
    {
        if (NullIfBlank(programKind) is { } fromOsc) return fromOsc;
        AttentionItem? main = null;
        AttentionItem? other = null;
        foreach (var item in attention?.Items ?? [])
        {
            if (item.AgentId is null)
            {
                if (main is null || item.Since >= main.Since) main = item;
            }
            else if (other is null || item.Since < other.Since)
            {
                other = item;
            }
        }
        return NullIfBlank(main?.Kind) ?? NullIfBlank(other?.Kind);
    }

    private static StatusAgents? Agents(TrackerSnapshot? tracker)
    {
        if (tracker is null) return null;
        int running = 0, waiting = 0;
        foreach (var agent in tracker.Agents)
        {
            if (agent.State == "running") running++;
            else if (agent.State == "waiting") waiting++;
        }
        return new StatusAgents(running, waiting);
    }

    private static string? ClipTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        return title.Length <= MaxTitleChars ? title : TextUtil.Clip(title, MaxTitleChars);
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>Zeiten <c>since</c> und <c>seen</c> der Statusdatei. Nur ein Thread.</summary>
public sealed class CockpitStatusTimes
{
    private const int EndedPhase = -1;
    private int? _phase;
    private bool _active;

    /// <summary>Zeit des letzten Zustandswechsels; null, solange keiner beobachtet wurde.</summary>
    public DateTimeOffset? Since { get; private set; }

    /// <summary>Zeit, zu der zuletzt ein Fenster des Cockpits aktiv war (aktiv geworden, nicht mehr aktiv, Wechsel während
    /// es aktiv war); null, solange keins aktiv war.</summary>
    public DateTimeOffset? Seen { get; private set; }

    /// <summary>Stand jetzt: Zustand der Hauptsitzung <paramref name="main"/>, Ende von Claude und ob irgendein Fenster des
    /// Cockpits aktiv ist. <paramref name="doneHeld"/> wie bei <see cref="CockpitStatusRules.DeriveState"/>: eine ruhende
    /// Hauptsitzung, deren „fertig“ der Tracker zurückhält, zählt als arbeitend.</summary>
    public void Observe(MainState main, bool claudeEnded, bool anyWindowActive, DateTimeOffset now, bool doneHeld = false)
    {
        var phase = claudeEnded ? EndedPhase : (int)CockpitStatusRules.EffectiveMain(main, doneHeld);
        if (_phase is { } previous && previous != phase)
        {
            Since = now;
            if (anyWindowActive) Seen = now;
        }
        _phase = phase;
        if (anyWindowActive != _active) Seen = now;
        _active = anyWindowActive;
    }
}
