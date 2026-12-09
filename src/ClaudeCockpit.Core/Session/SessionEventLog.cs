// SessionEventLog.cs – Verlauf der Sitzung: die Ereignisse des SessionEventDetector als Einträge für den Reiter „Verlauf“
//                      des Agentenfensters
// Zweck: Der Host schickt strukturierte Einträge (HistoryItemDto), die Seite
//        formatiert sie (history-format.js) und zeigt die neuesten oben.
// Stand: 2026-11-02
namespace ClaudeCockpit.Core.Session;

/// <summary>Ein Eintrag des Verlaufs. Felder wie
/// <see cref="SessionEvent"/>, gesetzt je nach <see cref="Kind"/>.</summary>
/// <param name="Id">fortlaufend ab 1.</param>
/// <param name="At">Zeit des Ereignisses (bei <c>wait</c> der Beginn).</param>
/// <param name="Kind"><c>agent-ended</c>, <c>run-started</c>, <c>gate-done</c>, <c>run-ended</c>, <c>wait</c>,
/// <c>main-done</c> oder <c>main-failed</c>.</param>
/// <param name="EndedAt">Ende des Wartens (nur <c>wait</c>, sobald erledigt), sonst null.</param>
/// <param name="DurationMs">Dauer des Agenten bzw. Laufs; bei <c>wait</c> die Dauer des Wartens, sobald erledigt.</param>
public sealed record HistoryItemDto(
    int Id, DateTimeOffset At, string Kind, string? AgentId, string? Name, string? AgentKind, string? State, string? RunKey,
    string? RunName, int? GateIndex, string? GateTitle, int? Done, int? Total, string? WaitKind, string? Tool, string? Summary,
    DateTimeOffset? EndedAt, long? DurationMs, string? Reason);

/// <summary>Verlauf für die Seite: <paramref name="Items"/> älteste zuerst, <paramref name="Dropped"/> = Zahl der
/// weggefallenen ältesten Einträge, <paramref name="Version"/> = <see cref="SessionEventLog.Version"/>.</summary>
public sealed record HistoryDto(IReadOnlyList<HistoryItemDto> Items, int Dropped, int Version);

/// <summary>Verlauf der Sitzung aus den Ereignissen des <see cref="SessionEventDetector"/> (Regeln im Kopf der Datei).</summary>
/// <param name="max">Höchstzahl der Einträge (mindestens 1; Standard 2000).</param>
public sealed class SessionEventLog(int max = 2000)
{
    private readonly int _max = max >= 1 ? max : throw new ArgumentOutOfRangeException(nameof(max), max, "Mindestens ein Eintrag.");
    private readonly List<HistoryItemDto> _items = [];
    private int _nextId = 1;
    private int _dropped;
    private HistoryDto? _snapshot;

    /// <summary>Steigt mit jeder Änderung (neuer Eintrag oder Ende eines Wartens); 0 = noch nichts.</summary>
    public int Version { get; private set; }

    /// <summary>Nimmt die Ereignisse eines Aufrufs von <see cref="SessionEventDetector.Next"/> in ihrer Reihenfolge auf.</summary>
    public void Add(IEnumerable<SessionEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var changed = false;
        foreach (var e in events)
        {
            if (e.Kind == SessionEventKind.WaitEnded)
            {
                changed |= EndWait(e);
                continue;
            }
            if (KindName(e) is not { } kind) continue;
            _items.Add(new HistoryItemDto(_nextId++, e.At, kind, e.AgentId, e.Name, e.AgentKind, e.State, e.RunKey, e.RunName,
                                          e.GateIndex, e.GateTitle, e.Done, e.Total, e.WaitKind, e.Tool, e.Summary, EndedAt: null,
                                          e.Kind == SessionEventKind.WaitStarted ? null : e.DurationMs, e.Reason));
            changed = true;
        }
        if (!changed) return;
        if (_items.Count > _max)
        {
            var drop = _items.Count - _max;
            _items.RemoveRange(0, drop);
            _dropped += drop;
        }
        Version++;
        _snapshot = null;
    }

    /// <summary>Stand des Verlaufs; je <see cref="Version"/> dasselbe Objekt.</summary>
    public HistoryDto Snapshot() => _snapshot ??= new HistoryDto(_items.ToArray(), _dropped, Version);

    /// <summary>Art in kebab-case; null für Ereignisse, die keine Zeile bekommen.</summary>
    private static string? KindName(SessionEvent e) => e.Kind switch
    {
        SessionEventKind.AgentEnded => "agent-ended",
        SessionEventKind.RunStarted => "run-started",
        SessionEventKind.GateDone => "gate-done",
        SessionEventKind.RunEnded => "run-ended",
        SessionEventKind.WaitStarted when e.AgentId is null => "wait",
        SessionEventKind.MainDone => "main-done",
        SessionEventKind.MainFailed => "main-failed",
        _ => null,
    };

    /// <summary>Ende eines Wartens der Hauptsitzung: <c>EndedAt</c> und <c>DurationMs</c> an der jüngsten offenen Zeile
    /// <c>wait</c> mit derselben <c>AgentId</c>. true, wenn es eine gab.</summary>
    private bool EndWait(SessionEvent e)
    {
        if (e.AgentId is not null) return false;                     // Warten von Agenten nicht im Verlauf
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            var item = _items[i];
            if (item.Kind != "wait" || item.EndedAt is not null || !string.Equals(item.AgentId, e.AgentId, StringComparison.Ordinal))
                continue;
            _items[i] = item with { EndedAt = e.At, DurationMs = e.DurationMs };
            return true;
        }
        return false;
    }
}
