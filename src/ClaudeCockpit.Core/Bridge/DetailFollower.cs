// DetailFollower.cs – verfolgt den Agenten, dessen Detailansicht die Oberfläche geöffnet hat, und liefert agent-detail
// Stand: 2026-10-24
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Bridge;

public sealed class DetailFollower(AgentTracker tracker, Func<TimeSpan> clock)
{
    /// <summary>Mindestabstand zwischen zwei agent-detail desselben Agenten.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMilliseconds(500);

    private readonly AgentTracker _tracker = tracker ?? throw new ArgumentNullException(nameof(tracker));
    private readonly Func<TimeSpan> _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <summary>Version im zuletzt gesendeten agent-detail; null = der Agent war dabei unbekannt.</summary>
    private int? _sentVersion;
    /// <summary>Zuletzt gesehene Version (Snapshot oder Senden); null = noch nicht gesehen.</summary>
    private int? _seenVersion;
    private TimeSpan _sentAt;

    /// <summary>Kennung des geöffneten Agenten; null = keine Detailansicht offen.</summary>
    public string? OpenId { get; private set; }

    /// <summary>
    /// Öffnet die Detailansicht für <paramref name="id"/> und liefert sofort <c>agent-detail</c> (mit <c>detail</c> null
    /// für eine unbekannte Kennung). Leer oder nur Leerraum schließt die Ansicht und liefert null.
    /// </summary>
    public string? Open(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            Close();
            return null;
        }
        var detail = _tracker.GetDetail(id);
        OpenId = id;
        _sentVersion = _seenVersion = detail?.Summary.Version;
        _sentAt = _clock();
        return HostMessages.Detail(detail, id);
    }

    /// <summary>
    /// Je Takt: <paramref name="agents"/> = Agenten eines neuen Snapshots oder null (kein neuer Snapshot). Liefert
    /// <c>agent-detail</c>, wenn die Version des geöffneten Agenten sich seit dem letzten Senden geändert hat und
    /// <see cref="MinInterval"/> vergangen ist; sonst null.
    /// </summary>
    public string? Update(IEnumerable<AgentSummary>? agents)
    {
        if (OpenId is not { } id) return null;
        if (agents is not null && agents.FirstOrDefault(a => a.Id == id) is { } summary)
            _seenVersion = summary.Version;
        if (_seenVersion is not { } seen || seen == _sentVersion) return null;

        var now = _clock();
        if (now - _sentAt < MinInterval) return null;
        var detail = _tracker.GetDetail(id);
        // Die Detaildaten können neuer sein als der Snapshot; ihre Version gilt als gesendet.
        _sentVersion = _seenVersion = detail?.Summary.Version ?? seen;
        _sentAt = now;
        return HostMessages.Detail(detail, id);
    }

    /// <summary>Schließt die Detailansicht: keine Aktualisierungen mehr bis zum nächsten <see cref="Open"/>.</summary>
    public void Close()
    {
        OpenId = null;
        _sentVersion = _seenVersion = null;
    }
}
