// ArtifactCatalogSchedule.cs – wann der Dienst des Artefakt-Verzeichnisses Claudes Protokolle eines Projekts liest und wann
//                              er den Fortschritt an die Seite gibt
// Zweck: Die Regeln des Dienstes der App (ArtifactCatalogService) ohne Uhr, Thread und Dateien, damit sie testbar sind.
// Stand: 2026-11-19
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Artifacts;

public sealed class ArtifactCatalogSchedule
{
    /// <summary>Höchstens so oft liest der Dienst die Protokolle, solange die Gruppe sichtbar bleibt.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);

    /// <summary>Erste Sperre nach einem Fehler des Verzeichnisses.</summary>
    public static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(10);

    /// <summary>Längste Sperre nach Fehlern in Folge.</summary>
    public static readonly TimeSpan MaxRetry = TimeSpan.FromMinutes(5);

    /// <summary>So lange nach seinem Start zeigt ein weiterer Lauf im selben Zeitraum der Sichtbarkeit noch keinen Lesestand.</summary>
    public static readonly TimeSpan QuietStart = TimeSpan.FromMilliseconds(500);

    private static readonly string[] NoAliases = [];

    private readonly UpdateThrottle _progressThrottle = new(UpdateThrottle.Default);
    private long? _scanned;        // Zeitraum der Sichtbarkeit des letzten Laufs
    private TimeSpan? _finished;   // Ende des letzten Laufs
    private bool _running;
    private int? _sentPercent;
    private int _runs;             // Läufe seit dem Anlegen bzw. Reset
    private TimeSpan? _retryAt;    // Store gesperrt bis
    private TimeSpan _nextRetry = FirstRetry;
    private TimeSpan _startedAt;   // Start des laufenden bzw. letzten Laufs
    private bool _quietStart;      // der Lauf ist ein weiterer im selben Zeitraum der Sichtbarkeit
    private IReadOnlyList<CatalogArtifact>? _sentList;   // zuletzt an die Seite gegebene Liste (null = noch keine)

    /// <summary>Der laufende bzw. letzte Lauf ist der erste seit dem Anlegen bzw. seit <see cref="Reset"/> (Kopf, „Protokoll“).</summary>
    public bool FirstRun => _runs == 1;

    /// <summary>Schreibt der Lauf seine Zeilen? Der erste immer, ein Folgelauf nur mit neuen Bezügen, nach
    /// Abbruch oder Fehler. <paramref name="summary"/> null = der Lauf kam zu keinem Ergebnis.</summary>
    public bool LogsRun(CatalogScanSummary? summary, bool failed) =>
        FirstRun || failed || summary is { Cancelled: true } || summary is { NewRefs: > 0 };

    /// <summary>Verbleibende Sperre des Stores nach Fehlern (Kopf); null = frei.</summary>
    public TimeSpan? StoreWait(TimeSpan now) => _retryAt is { } at && at > now ? at - now : null;

    /// <summary>Ein Fehler des Verzeichnisses zur Zeit <paramref name="now"/>: Sperre 10 s, in Folge doppelt, höchstens 5 min.</summary>
    public void StoreFailed(TimeSpan now)
    {
        _retryAt = now + _nextRetry;
        var doubled = _nextRetry + _nextRetry;
        _nextRetry = doubled < MaxRetry ? doubled : MaxRetry;
    }

    /// <summary>Der Store hat gearbeitet: Sperre weg, der nächste Fehler beginnt wieder bei 10 s.</summary>
    public void StoreSucceeded()
    {
        _retryAt = null;
        _nextRetry = FirstRetry;
    }

    /// <summary>Ist ein Lauf fällig (Kopf)? <paramref name="visibility"/> = Kennung des Zeitraums der Sichtbarkeit, null = nicht
    /// sichtbar.</summary>
    public bool IsDue(long? visibility, TimeSpan now) => Wait(visibility, now) == TimeSpan.Zero;

    /// <summary>Zeit bis zur nächsten Fälligkeit (Kopf); <see cref="TimeSpan.Zero"/> = jetzt, null = keine absehbar.</summary>
    public TimeSpan? Wait(long? visibility, TimeSpan now)
    {
        if (visibility is not { } current || _running) return null;
        if (_scanned != current || _finished is not { } end) return TimeSpan.Zero;
        var left = end + Interval - now;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>Ein Lauf beginnt zur Zeit <paramref name="now"/> im Zeitraum <paramref name="visibility"/>; der Fortschritt beginnt
    /// neu. Gab es in diesem Zeitraum schon einen Lauf, zeigt dieser seinen Lesestand erst nach <see cref="QuietStart"/>.</summary>
    public void Started(long visibility, TimeSpan now)
    {
        _quietStart = _scanned == visibility && _finished is not null;
        _startedAt = now;
        _scanned = visibility;
        _running = true;
        if (_runs < int.MaxValue) _runs++;
        _sentPercent = null;
        _progressThrottle.Reset();
    }

    /// <summary>Der Lauf ist zu Ende (fertig, abgebrochen oder gescheitert).</summary>
    public void Finished(TimeSpan now)
    {
        _running = false;
        _finished = now;
    }

    /// <summary>Alles zum Projekt vergessen (ein anderes Projekt): Bei Sichtbarkeit ist sofort ein Lauf fällig, und er gilt als
    /// erster. Die Sperre nach Fehlern bleibt (sie gehört zur Datei).</summary>
    public void Reset()
    {
        _scanned = null;
        _finished = null;
        _running = false;
        _sentPercent = null;
        _runs = 0;
        _quietStart = false;
        _sentList = null;
        _progressThrottle.Reset();
    }

    /// <summary>Darf der laufende Lauf zur Zeit <paramref name="now"/> „liest nach …“ zeigen? Der erste Lauf eines
    /// Zeitraums der Sichtbarkeit sofort, ein weiterer erst <see cref="QuietStart"/> nach seinem Start; ohne Lauf nie.</summary>
    public bool ShowsReading(TimeSpan now) => _running && (!_quietStart || now - _startedAt >= QuietStart);

    /// <summary>Unterscheidet sich <paramref name="entries"/> von der zuletzt gesendeten Liste (oder ging noch keine)? Merkt
    /// nichts (dafür <see cref="ListSent"/>).</summary>
    public bool ListDue(IReadOnlyList<CatalogArtifact> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return _sentList is not { } sent || !SameList(sent, entries);
    }

    /// <summary>Die Liste <paramref name="entries"/> ging an die Seite.</summary>
    public void ListSent(IReadOnlyList<CatalogArtifact> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _sentList = entries;
    }

    /// <summary>Gleiche Länge und Eintrag für Eintrag gleiche Werte (der Vergleich des Records über alle Felder, die Aliase als
    /// Folge; ein neues Feld des Records zählt so von selbst mit).</summary>
    private static bool SameList(IReadOnlyList<CatalogArtifact> a, IReadOnlyList<CatalogArtifact> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            var x = a[i];
            var y = b[i];
            if (ReferenceEquals(x, y)) continue;
            if (x is null || y is null || !x.Aliases.SequenceEqual(y.Aliases, StringComparer.Ordinal)
                || x with { Aliases = NoAliases } != y with { Aliases = NoAliases })
                return false;
        }
        return true;
    }

    /// <summary>Anteil 0–100 der gelesenen Bytes, abgerundet; ohne zu lesende Bytes 0.</summary>
    public static int Percent(CatalogProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        if (progress.BytesTotal <= 0 || progress.BytesDone <= 0) return 0;
        if (progress.BytesDone >= progress.BytesTotal) return 100;
        return (int)Math.Clamp((decimal)progress.BytesDone * 100 / progress.BytesTotal, 0, 100);
    }

    /// <summary>Soll der Anteil <paramref name="percent"/> an die Seite (Kopf)? Nie, solange der Lauf noch keinen Lesestand zeigt
    /// (<see cref="ShowsReading"/>; ohne laufenden Lauf gilt nur Anteil und Drossel).</summary>
    public bool ProgressDue(int percent, TimeSpan now) =>
        (!_running || ShowsReading(now)) && percent != _sentPercent && _progressThrottle.IsDue(now);

    /// <summary>Der Anteil <paramref name="percent"/> ging zur Zeit <paramref name="now"/> an die Seite (auch mit neuen Einträgen).</summary>
    public void ProgressSent(int percent, TimeSpan now)
    {
        _sentPercent = percent;
        _progressThrottle.MarkSent(now);
    }
}
