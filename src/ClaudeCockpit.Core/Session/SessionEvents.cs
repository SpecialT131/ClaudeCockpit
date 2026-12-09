// SessionEvents.cs – Ereignisse der Sitzung aus dem Vergleich aufeinanderfolgender Schnappschüsse des Trackers
// Zweck: Agent beendet, Lauf gestartet/beendet, Gate abgeschlossen, Warten begonnen/beendet,
//        Claude fertig bzw. mit Fehler. Daraus speisen sich Verlauf, Windows-Benachrichtigungen
//        und die Automatik des Agentenfensters. Der Tracker bleibt unverändert: Der Detektor
//        vergleicht nur, was TrackerSnapshot, AttentionSnapshot und die Hinweise aus TakeNotices zeigen.
// Stand: 2026-11-02
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Session;

/// <summary>Art eines Ereignisses der Sitzung.</summary>
public enum SessionEventKind { AgentEnded, RunStarted, GateDone, RunEnded, WaitStarted, WaitEnded, MainDone, MainFailed }

/// <summary>Ein Ereignis der Sitzung; welche Felder gesetzt sind, hängt von <see cref="Kind"/> ab
/// (<see cref="SessionEventDetector"/>). Texte stammen aus Claudes Daten (Namen, Zusammenfassungen, Gründe) und gehören
/// nie ins Protokoll.</summary>
/// <param name="Kind">Art.</param>
/// <param name="At">Zeit: <c>TrackerSnapshot.At</c>; bei <c>AgentEnded</c> <c>AgentSummary.Finished</c>, falls gesetzt.</param>
/// <param name="AgentId">Agent (<c>AgentEnded</c>) bzw. Wartender (<c>WaitStarted</c>/<c>WaitEnded</c>; null = Hauptsitzung).</param>
/// <param name="Name">Anzeigename des Agenten bzw. Wartenden („Hauptsitzung“).</param>
/// <param name="AgentKind"><c>AgentSummary.Kind</c> (<c>AgentEnded</c>).</param>
/// <param name="State">Endzustand des Agenten (<c>AgentEnded</c>) bzw. des Laufs (<c>RunEnded</c>).</param>
/// <param name="RunKey">Lauf (<c>RunStarted</c>, <c>GateDone</c>, <c>RunEnded</c>; bei <c>AgentEnded</c> der Lauf des Agenten).</param>
/// <param name="RunName">Name des Laufs im selben Schnappschuss.</param>
/// <param name="GateIndex">aktueller Index des Gates (<c>GateDone</c>).</param>
/// <param name="GateTitle">Titel des Gates (<c>GateDone</c>).</param>
/// <param name="Done">fertige Agenten des Gates bzw. Laufs.</param>
/// <param name="Total">Agenten des Gates bzw. Laufs.</param>
/// <param name="NextGate">Titel des nächsten Gates mit Agenten (<c>GateDone</c>), sonst null.</param>
/// <param name="WaitKind"><c>AttentionItem.Kind</c> (<c>permission</c>, <c>question</c>).</param>
/// <param name="Tool">Werkzeug des Wartens.</param>
/// <param name="Summary">Kurzform der Eingabe bzw. die Frage.</param>
/// <param name="DurationMs">Dauer des Agenten, des Laufs bzw. des Wartens (<c>WaitEnded</c>).</param>
/// <param name="Reason">Grund (<c>MainFailed</c>; <c>AgentEnded</c> mit Fehler, falls ein Hinweis <c>agent-error</c> ihn nennt).</param>
public sealed record SessionEvent(
    SessionEventKind Kind, DateTimeOffset At, string? AgentId = null, string? Name = null, string? AgentKind = null,
    string? State = null, string? RunKey = null, string? RunName = null, int? GateIndex = null, string? GateTitle = null,
    int? Done = null, int? Total = null, string? NextGate = null, string? WaitKind = null, string? Tool = null,
    string? Summary = null, long? DurationMs = null, string? Reason = null);

/// <summary>
/// Erzeugt Ereignisse der Sitzung aus aufeinanderfolgenden Schnappschüssen (Regeln im Kopf der Datei). Hält je Agent
/// den letzten Zustand, je Lauf Zustand, Name und die Gates (Schlüssel Titel), je Warten den Schlüssel.
/// </summary>
public sealed class SessionEventDetector
{
    private const string Running = "running";
    /// <summary>Höchstlänge des Grundes eines Agentenfehlers.</summary>
    private const int MaxReason = 200;
    private const char DuplicateSeparator = (char)0x1F;   // Schlüssel eines doppelten Gate-Titels: Titel, Trenner, Vorkommen

    private sealed class RunTrack
    {
        public string State = "";
        public string Name = "";
        public Dictionary<string, bool> Gates = new(StringComparer.Ordinal);       // Schlüssel → war "done"
        public Dictionary<string, bool> GatesNext = new(StringComparer.Ordinal);
    }

    private readonly record struct WaitKey(string AgentId, DateTimeOffset Since);

    private bool _hasBaseline;
    private Dictionary<string, RunTrack> _runs = new(StringComparer.Ordinal);
    private Dictionary<string, RunTrack> _runsNext = new(StringComparer.Ordinal);
    private Dictionary<string, string> _agents = new(StringComparer.Ordinal);       // Kennung → Zustand
    private Dictionary<string, string> _agentsNext = new(StringComparer.Ordinal);
    private HashSet<WaitKey> _waitKeys = [];
    private HashSet<WaitKey> _waitKeysNext = [];
    private List<AttentionItem> _waitItems = [];                                     // vorige Wartende in ihrer Reihenfolge
    private List<AttentionItem> _waitItemsNext = [];

    public IReadOnlyList<SessionEvent> Next(TrackerSnapshot snapshot, AttentionSnapshot attention, IReadOnlyList<TrackerNotice> notices)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(attention);
        ArgumentNullException.ThrowIfNull(notices);

        var baseline = !_hasBaseline;
        _hasBaseline = true;
        var at = snapshot.At;
        List<SessionEvent>? runStarted = null, agentEnded = null, gateDone = null, runEnded = null;
        List<SessionEvent>? waitEnded = null, waitStarted = null, main = null;

        // Läufe und Gates (zuerst: AgentEnded braucht den Namen des Laufs aus diesem Schnappschuss)
        _runsNext.Clear();
        foreach (var run in snapshot.Workflows)
        {
            if (_runsNext.ContainsKey(run.Key)) continue;                 // doppelter Schlüssel: nur der erste zählt
            var known = _runs.Remove(run.Key, out var track);
            track ??= new RunTrack();
            if (!baseline)
            {
                if (!known || (run.State == Running && track.State != Running))
                    Add(ref runStarted, new SessionEvent(SessionEventKind.RunStarted, at, RunKey: run.Key, RunName: run.Name));
                if (run.State != Running && (!known || track.State != run.State))
                    Add(ref runEnded, new SessionEvent(SessionEventKind.RunEnded, at, State: run.State, RunKey: run.Key, RunName: run.Name,
                                                       Done: run.DoneCount, Total: run.AgentCount, DurationMs: run.DurationMs));
            }
            TrackGates(run, track, baseline, at, ref gateDone);
            track.State = run.State;
            track.Name = run.Name;
            _runsNext[run.Key] = track;
        }
        _runs.Clear();                                                    // übrig: verschwundene Läufe
        (_runs, _runsNext) = (_runsNext, _runs);

        // Agenten
        _agentsNext.Clear();
        foreach (var a in snapshot.Agents)
        {
            if (!_agentsNext.TryAdd(a.Id, a.State)) continue;
            if (baseline || !IsFinalAgent(a.State)) continue;
            if (_agents.TryGetValue(a.Id, out var previous) && previous == a.State) continue;
            var runName = a.WorkflowKey is { } key && _runs.TryGetValue(key, out var track) ? track.Name : null;
            long? duration = a.Finished is { } f ? Math.Max(0, (long)(f - a.Started).TotalMilliseconds) : null;
            var reason = a.State == "error" ? AgentErrorReason(notices, a.Id) : null;
            InsertByTime(agentEnded ??= [], new SessionEvent(SessionEventKind.AgentEnded, a.Finished ?? at, AgentId: a.Id, Name: a.Name,
                                                             AgentKind: a.Kind, State: a.State, RunKey: a.WorkflowKey,
                                                             RunName: runName, DurationMs: duration, Reason: reason));
        }
        (_agents, _agentsNext) = (_agentsNext, _agents);

        // Warten
        _waitKeysNext.Clear();
        _waitItemsNext.Clear();
        foreach (var item in attention.Items)
        {
            var key = new WaitKey(item.AgentId ?? "", item.Since);
            if (!_waitKeysNext.Add(key)) continue;
            _waitItemsNext.Add(item);
            if (!baseline && !_waitKeys.Contains(key))
                Add(ref waitStarted, new SessionEvent(SessionEventKind.WaitStarted, at, AgentId: item.AgentId, Name: item.Name,
                                                      WaitKind: item.Kind, Tool: item.Tool, Summary: item.Summary));
        }
        if (!baseline)
        {
            foreach (var item in _waitItems)
            {
                if (_waitKeysNext.Contains(new WaitKey(item.AgentId ?? "", item.Since))) continue;
                Add(ref waitEnded, new SessionEvent(SessionEventKind.WaitEnded, at, AgentId: item.AgentId, Name: item.Name,
                                                    WaitKind: item.Kind, Tool: item.Tool, Summary: item.Summary,
                                                    DurationMs: Math.Max(0, (long)(at - item.Since).TotalMilliseconds)));
            }
        }
        (_waitKeys, _waitKeysNext) = (_waitKeysNext, _waitKeys);
        (_waitItems, _waitItemsNext) = (_waitItemsNext, _waitItems);

        // Hinweise der Hauptsitzung (auch in der Grundlinie)
        foreach (var notice in notices)
        {
            if (notice.Kind == "done") Add(ref main, new SessionEvent(SessionEventKind.MainDone, at));
            else if (notice.Kind == "main-error") Add(ref main, new SessionEvent(SessionEventKind.MainFailed, at, Reason: notice.Reason));
        }

        var count = Count(runStarted) + Count(agentEnded) + Count(gateDone) + Count(runEnded)
                    + Count(waitEnded) + Count(waitStarted) + Count(main);
        if (count == 0) return [];
        var result = new List<SessionEvent>(count);
        Append(result, runStarted);
        Append(result, agentEnded);
        Append(result, gateDone);
        Append(result, runEnded);
        Append(result, waitEnded);
        Append(result, waitStarted);
        Append(result, main);
        return result;
    }

    /// <summary>Gates eines Laufs: merkt sich je Titel, ob es fertig war, und meldet den Wechsel auf "done" (nicht in der
    /// Grundlinie, nie für „Ohne Gate“).</summary>
    private static void TrackGates(WorkflowSummary run, RunTrack track, bool baseline, DateTimeOffset at, ref List<SessionEvent>? gateDone)
    {
        track.GatesNext.Clear();
        var gates = run.Gates;
        for (var i = 0; i < gates.Count; i++)
        {
            var gate = gates[i];
            if (gate.Index < 0) continue;                                 // „Ohne Gate“
            var key = GateKey(track.GatesNext, gate.Title);
            var done = gate.State == "done";
            track.GatesNext[key] = done;
            if (baseline || !done || (track.Gates.TryGetValue(key, out var wasDone) && wasDone)) continue;
            Add(ref gateDone, new SessionEvent(SessionEventKind.GateDone, at, RunKey: run.Key, RunName: run.Name, GateIndex: gate.Index,
                                               GateTitle: gate.Title, Done: gate.Done, Total: gate.Total, NextGate: NextGateTitle(gates, i)));
        }
        (track.Gates, track.GatesNext) = (track.GatesNext, track.Gates);
    }

    /// <summary>Schlüssel eines Gates: der Titel; kommt er im Lauf schon vor, Titel, Trenner und Vorkommen (2, 3, …).</summary>
    private static string GateKey(Dictionary<string, bool> seen, string title)
    {
        if (!seen.ContainsKey(title)) return title;
        for (var n = 2; ; n++)
        {
            var key = string.Concat(title, DuplicateSeparator.ToString(), n.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (!seen.ContainsKey(key)) return key;
        }
    }

    /// <summary>Titel des nächsten Gates nach Position <paramref name="position"/> mit Agenten (ohne „Ohne Gate“), sonst null.</summary>
    private static string? NextGateTitle(IReadOnlyList<GateSummary> gates, int position)
    {
        for (var j = position + 1; j < gates.Count; j++)
            if (gates[j].Index >= 0 && gates[j].Total > 0) return gates[j].Title;
        return null;
    }

    private static bool IsFinalAgent(string state) => state is "done" or "error" or "stopped" or "ended";

    /// <summary>Grund eines Agentenfehlers: <c>Reason</c> des letzten Hinweises <c>agent-error</c> dieses Aufrufs mit
    /// derselben Kennung (ordinal), ohne Steuerzeichen und höchstens <see cref="MaxReason"/> Zeichen; sonst null.</summary>
    private static string? AgentErrorReason(IReadOnlyList<TrackerNotice> notices, string agentId)
    {
        for (var i = notices.Count - 1; i >= 0; i--)
        {
            var n = notices[i];
            if (n.Kind != "agent-error" || !string.Equals(n.AgentId, agentId, StringComparison.Ordinal)) continue;
            var reason = TextUtil.CleanLine(n.Reason, MaxReason);
            return reason.Length == 0 ? null : reason;
        }
        return null;
    }

    private static void Add(ref List<SessionEvent>? list, SessionEvent e) => (list ??= []).Add(e);

    /// <summary>Einfügen nach <c>At</c>; bei gleicher Zeit bleibt die Reihenfolge des Schnappschusses.</summary>
    private static void InsertByTime(List<SessionEvent> list, SessionEvent e)
    {
        var i = list.Count;
        while (i > 0 && list[i - 1].At > e.At) i--;
        list.Insert(i, e);
    }

    private static int Count(List<SessionEvent>? list) => list?.Count ?? 0;

    private static void Append(List<SessionEvent> result, List<SessionEvent>? part)
    {
        if (part is not null) result.AddRange(part);
    }
}
