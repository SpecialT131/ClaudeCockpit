// ArtifactsProjectFeed.cs – Reihenfolge der Nachrichten artifacts-project an die Hauptseite und was eine neu geladene Seite
//                           bekommt
// Zweck: Eine Nachricht trägt entweder die Einträge (Liste) samt Lesestand oder nur den Lesestand (entries null = unverändert,
//        reine Fortschrittsmeldung). Die App serialisiert sie in Reihenfolge; diese Regel sichert zusätzlich, dass eine
//        kleine Fortschrittsmeldung nie eine neuere Liste fallen lässt und eine ältere Meldung den Stand nicht zurückdreht.
// Stand: 2026-11-19
namespace ClaudeCockpit.Core.Bridge;

public sealed class ArtifactsProjectFeed
{
    private long _listSeq;      // 0 = noch keine Liste
    private long _stateSeq;     // Nummer des zuletzt gezeigten Lesestands (auch der einer Liste)
    private string? _list;
    private string? _state;     // zuletzt gezeigter Lesestand ohne Liste, wenn er neuer ist als die Liste

    /// <summary>Nimmt die Nachricht <paramref name="seq"/> an (Kopf); liefert, was in dieser Reihenfolge an die Seite geht
    /// (leer = verworfen).</summary>
    public IReadOnlyList<string> Offer(long seq, bool hasEntries, string json)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(seq, 1);
        ArgumentNullException.ThrowIfNull(json);
        if (hasEntries)
        {
            if (seq <= _listSeq) return [];
            _listSeq = seq;
            _list = json;
            if (seq > _stateSeq)
            {
                _stateSeq = seq;
                _state = null;
                return [json];
            }
            return _state is { } newer ? [json, newer] : [json];
        }
        if (seq <= _stateSeq) return [];   // _stateSeq ≥ _listSeq gilt immer: auch älter als die Liste fällt weg
        _stateSeq = seq;
        _state = json;
        return [json];
    }

    /// <summary>Für eine neu geladene Seite (Kopf): letzte Liste, dann der neuere Lesestand; ohne Liste nichts.</summary>
    public IReadOnlyList<string> Handshake() =>
        _list is null ? [] : _state is { } newer && _stateSeq > _listSeq ? [_list, newer] : [_list];
}
