// CentralOverviewSchedule.cs – Zeitplanung der Übersicht des Bereichs „Artefakte“ der Zentrale und Regel des Lesestands
// Zweck: Die App verdrahtet nur; was
//        wann geschieht, steht hier und ist ohne Fenster und Datei getestet.
// Stand: 2026-11-23
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Central;

/// <summary>Was die Zentrale jetzt für die Übersicht tun soll (Kopf).</summary>
public enum OverviewAction
{
    /// <summary>Nichts.</summary>
    None,

    /// <summary>Die Datenversion lesen und <see cref="CentralOverviewSchedule.VersionChecked"/> melden.</summary>
    CheckVersion,

    /// <summary>Die Übersicht lesen und <see cref="CentralOverviewSchedule.OverviewRead"/> bzw.
    /// <see cref="CentralOverviewSchedule.OverviewFailed"/> melden.</summary>
    ReadOverview,
}

/// <summary>Zeitplanung der Übersicht (Kopf).</summary>
public sealed class CentralOverviewSchedule
{
    /// <summary>Mindestabstand zweier Übersichten, solange ein Durchgang läuft.</summary>
    public static readonly TimeSpan RunningMinGap = TimeSpan.FromSeconds(2);

    private bool _running;
    private long? _knownVersion;
    private DateTimeOffset? _lastCheck;
    private DateTimeOffset? _lastOverview;
    private long _wishes, _wishesAtRead;   // Zähler der Wünsche; beim Beginn des Lesens (Next) gemerkt

    /// <summary>Gesetzte Stufe; nach dem Anlegen <see cref="ArtifactsStage.Off"/>.</summary>
    public ArtifactsStage Stage { get; private set; } = ArtifactsStage.Off;

    /// <summary>Eine neue Übersicht ist gewünscht und noch nicht gelesen.</summary>
    public bool Wanted { get; private set; }

    private void Want()
    {
        _wishes++;
        Wanted = true;
    }

    /// <summary>Neue Stufe. Ein Wechsel nach Watch oder Live prüft sofort die Datenversion und wünscht nur dann eine Übersicht,
    /// wenn sich die Version seit der letzten geändert hat oder noch keine gelesen ist; die gleiche Stufe nichts.</summary>
    public void SetStage(ArtifactsStage stage)
    {
        if (stage == Stage) return;
        Stage = stage;
        if (stage == ArtifactsStage.Off) return;
        if (_knownVersion is null) Want();
        else _lastCheck = null;
    }

    /// <summary>Wunsch nach einer neuen Übersicht (eigener Commit, Handschlag, <c>RequestOverview</c>); in Off bleibt er stehen.</summary>
    public void Request() => Want();

    /// <summary>Ein Durchgang über Claudes Protokolle läuft bzw. ist beendet.</summary>
    public void SetRunning(bool running) => _running = running;

    /// <summary>Was jetzt zu tun ist (Kopf); liefert es <see cref="OverviewAction.ReadOverview"/>, gilt der Wunsch als „in
    /// Arbeit“: ein <see cref="Request"/> danach, vor <see cref="OverviewRead"/>, bleibt stehen.</summary>
    public OverviewAction Next(DateTimeOffset now)
    {
        if (Stage == ArtifactsStage.Off) return OverviewAction.None;
        if (Wanted)
        {
            var wait = _running && _lastOverview is { } last && now - last < RunningMinGap;
            if (wait) return OverviewAction.None;
            _wishesAtRead = _wishes;
            return OverviewAction.ReadOverview;
        }
        var every = CentralArtifacts.PollFor(Stage);
        if (every is null) return OverviewAction.None;
        return _lastCheck is not { } check || now - check >= every ? OverviewAction.CheckVersion : OverviewAction.None;
    }

    /// <summary>Zeit bis <see cref="Next"/> wieder etwas zu tun hat (Kopf): <see cref="TimeSpan.Zero"/> = jetzt, null = nichts
    /// geplant (Off). Spiegelt <see cref="Next"/> ohne dessen Merker zu setzen.</summary>
    public TimeSpan? Wait(DateTimeOffset now)
    {
        if (Stage == ArtifactsStage.Off) return null;
        if (Wanted)
        {
            if (!_running || _lastOverview is not { } last) return TimeSpan.Zero;
            var gap = last + RunningMinGap - now;
            return gap > TimeSpan.Zero ? gap : TimeSpan.Zero;
        }
        if (CentralArtifacts.PollFor(Stage) is not { } every) return null;
        if (_lastCheck is not { } check) return TimeSpan.Zero;
        var left = check + every - now;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>Die Datenversion wurde gelesen; true = sie weicht vom gelesenen Stand ab (oder dieser ist unbekannt) – dann ist
    /// eine neue Übersicht gewünscht.</summary>
    public bool VersionChecked(long version, DateTimeOffset now)
    {
        _lastCheck = now;
        if (_knownVersion == version) return false;
        Want();
        return true;
    }

    /// <summary>Die Übersicht wurde gelesen; <paramref name="versionBeforeRead"/> ist die Datenversion von vor dem Lesen.</summary>
    public void OverviewRead(long versionBeforeRead, DateTimeOffset now)
    {
        _knownVersion = versionBeforeRead;
        _lastOverview = now;
        _lastCheck = now;
        Wanted = _wishes != _wishesAtRead;
    }

    /// <summary>Das Lesen der Übersicht scheiterte: der Stand ist unbekannt, ein neuer Versuch folgt erst mit der nächsten
    /// Prüfung der Datenversion (nie in einer Schleife).</summary>
    public void OverviewFailed(DateTimeOffset now)
    {
        _knownVersion = null;
        _lastOverview = now;
        _lastCheck = now;
        Wanted = _wishes != _wishesAtRead;
    }

    /// <summary>Lesestand für die Zeile im Kopf des Bereichs: <paramref name="last"/> der letzte Stand des
    /// Durchgangs, <paramref name="running"/> er läuft, <paramref name="finished"/> er ist fertig,
    /// <paramref name="multiProject"/> er geht über mehrere Projekte, <paramref name="areaShown"/> der Bereich „Artefakte“ ist
    /// gezeigt, <paramref name="minimized"/> die Zentrale ist minimiert. null = nichts zeigen.</summary>
    public static CentralReading? ReadingFor(CentralReading? last, bool running, bool finished, bool multiProject, bool areaShown, bool minimized)
    {
        if (last is null || finished) return null;
        if (running) return last with { Paused = false };
        return multiProject && areaShown && !minimized ? last with { Paused = true } : null;
    }
}
