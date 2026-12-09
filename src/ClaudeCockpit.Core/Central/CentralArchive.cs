// CentralArchive.cs – Stand des Archivfensters der Zentrale im Lesemodus
// Stand: 2026-12-04
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Central;

public static class CentralArchive
{
    /// <summary>Ruhender Stand mit den Zahlen der lesbaren Orte <paramref name="places"/> (leer = aus). Zugang, freier Platz und
    /// Reste der Orte zählen nicht: Die Zentrale liest nur.</summary>
    public static ArchiveStatus ReadOnlyStatus(IReadOnlyList<ArchiveSiteFacts> places)
    {
        ArgumentNullException.ThrowIfNull(places);
        var status = ArchiveStatus.Empty(places.Count > 0, invalidSource: null);
        if (places.Count == 0) return status;
        return status with
        {
            Completeness = places.Min(p => p.Completeness),
            Sessions = places.Sum(p => p.Sessions),
            Bytes = places.Sum(p => p.Bytes),
            PackedCount = places.Sum(p => p.PackedCount),
            PackedBytes = places.Sum(p => p.PackedBytes),
        };
    }

    /// <summary>Zu wenig Platz am Standardort, wie ihn laufende Cockpits in ihren Statusdateien melden (Kopf); keiner → null.
    /// Nur Art <see cref="CockpitStatusKinds.Session"/>; mehrere → kleinster freier Platz.</summary>
    public static StatusArchiveRoom? RoomOf(IEnumerable<CockpitStatus> statuses)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        StatusArchiveRoom? best = null;
        foreach (var status in statuses)
        {
            if (status?.Kind != CockpitStatusKinds.Session || status.ArchiveRoom is not { } room) continue;
            if (best is null || Smaller(room, best)) best = room;
        }
        return best;
    }

    /// <summary>Weniger frei; bei Gleichstand mehr nötig; dann das Laufwerk ordinal (null zuerst).</summary>
    private static bool Smaller(StatusArchiveRoom a, StatusArchiveRoom b)
    {
        if (a.FreeBytes != b.FreeBytes) return a.FreeBytes < b.FreeBytes;
        if (a.NeededBytes != b.NeededBytes) return a.NeededBytes > b.NeededBytes;
        return string.CompareOrdinal(a.Drive, b.Drive) < 0;
    }
}

/// <summary>Nachsehen der Zentrale, ob am Standardort ein Archiv entstanden ist (Kopf, „DefaultProbe“). Nur UI-Thread (keine
/// Sperre); die Prüfung der Datei selbst macht der Aufrufer auf dem Thread-Pool.</summary>
public sealed class CentralArchiveDefaultProbe
{
    /// <summary>Höchstens so oft: der Rückfall-Takt der Statusdateien.</summary>
    public static readonly TimeSpan MinGap = CentralPollSchedule.StatusFallback;

    private bool? _known;          // archive.db am Standardort beim letzten Lesen der Orte bzw. der letzten Prüfung; null = noch nie gelesen
    private TimeSpan? _begunAt;    // Beginn der letzten Prüfung (monotone Zeit)

    /// <summary>Eine Prüfung ist freigegeben und noch nicht beendet.</summary>
    public bool Running { get; private set; }

    /// <summary>Ein Lesen der Orte hat am Standardort ein <c>archive.db</c> gesehen (<paramref name="hasArchive"/>) oder nicht.</summary>
    public void Seen(bool hasArchive) => _known = hasArchive;

    /// <summary>true = jetzt prüfen (Kopf), danach <see cref="End"/>: Archiv an, ohne <c>archive.folder</c>, das letzte Lesen sah
    /// keinen Standardort, Stufe Poll (nicht minimiert), keine Prüfung läuft, die letzte begann vor mindestens <see cref="MinGap"/>.</summary>
    public bool TryBegin(CockpitConfig config, CentralReadStages stages, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (Running || _known != false || !stages.Poll || !config.ArchiveEnabled || !string.IsNullOrWhiteSpace(config.ArchiveFolder)) return false;
        if (_begunAt is { } begun && now - begun < MinGap) return false;
        _begunAt = now;
        Running = true;
        return true;
    }

    /// <summary>Ergebnis der Prüfung (ein Fehler zählt wie „nicht vorhanden“). true genau beim Wechsel von „nicht gesehen“ auf
    /// „vorhanden“: dann die Orte einmal neu lesen. Sah ein Lesen der Orte ihn inzwischen schon, false.</summary>
    public bool End(bool hasArchive)
    {
        Running = false;
        if (!hasArchive || _known != false) return false;
        _known = true;
        return true;
    }
}
