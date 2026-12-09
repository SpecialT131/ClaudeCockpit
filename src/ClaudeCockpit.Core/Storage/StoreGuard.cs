// StoreGuard.cs – Store eines Hintergrund-Threads samt Fehlersperre: öffnen, nach Fehlern schließen (belegt ausgenommen, während
//                 eines Laufs erst danach), Fehlerzeilen nach einer Schranke, Sperre über ArtifactCatalogSchedule
// Stand: 2026-11-24
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Logging;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Storage;

/// <summary>Regeln ohne Store-Typ (Kopf).</summary>
public static class StoreGuard
{
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;

    /// <summary>Ein Fehler des Stores (Kopf): SQLite, Datei, Rechte oder ein schon geschlossener Store.</summary>
    public static bool IsFailure(Exception ex) =>
        ex is SqliteException or IOException or UnauthorizedAccessException or ObjectDisposedException;

    /// <summary>Belegt (SQLITE_BUSY, SQLITE_LOCKED, auch mit erweitertem Code): der Store bleibt offen.</summary>
    public static bool IsBusy(Exception ex) =>
        ex is SqliteException { SqliteErrorCode: var code } && (code & 0xFF) is SqliteBusy or SqliteLocked;
}

/// <summary>Store eines Hintergrund-Threads samt Fehlersperre (Kopf).</summary>
public sealed class StoreGuard<TStore> where TStore : class, IDisposable
{
    private readonly Func<TStore> _open;
    private readonly ArtifactCatalogSchedule _schedule;
    private readonly Action<string> _error;
    private readonly FailureLogGate _failures = new();
    private bool _closeAfterScan;                   // ein Fehler während des Laufs: Store nach dessen Ende schließen
    private bool _touched;                          // in diesem Schritt mit dem Store gearbeitet (Sperre aufheben)

    /// <param name="open">Öffnet den Store (legt die Datei an, eine kaputte oder fremde neu, mit den Zeilen des Dienstes).</param>
    /// <param name="schedule">Plan des Dienstes; hier nur seine Sperre nach Fehlern.</param>
    /// <param name="error">Schreibt die feste Zeile „Fehler (‹Typ›)“ des Dienstes; bekommt den Namen des Ausnahmetyps.</param>
    public StoreGuard(Func<TStore> open, ArtifactCatalogSchedule schedule, Action<string> error)
    {
        _open = open ?? throw new ArgumentNullException(nameof(open));
        _schedule = schedule ?? throw new ArgumentNullException(nameof(schedule));
        _error = error ?? throw new ArgumentNullException(nameof(error));
    }

    /// <summary>Der offene Store; null = keiner (geschlossen oder nie geöffnet).</summary>
    public TStore? Current { get; private set; }

    /// <summary>Ein Lauf des Lesers hält den Store (Fehler schließen ihn erst mit <see cref="CloseAfterScan"/>).</summary>
    public bool Scanning { get; set; }

    /// <summary>Den offenen Store liefern oder über die Fabrik öffnen (Kopf).</summary>
    public TStore Open()
    {
        _touched = true;
        if (Current is { } open) return open;
        var store = _open();
        Current = store;
        return store;
    }

    /// <summary>Ein Fehler des Stores (Kopf): Zeile nach der Schranke (<paramref name="log"/>); außer bei „belegt“ den Store
    /// schließen – während eines Laufs erst nach dessen Ende.</summary>
    public void StoreFailed(Exception ex, bool log)
    {
        ArgumentNullException.ThrowIfNull(ex);
        if (log) Fail(ex);
        if (StoreGuard.IsBusy(ex)) return;
        if (Scanning) _closeAfterScan = true;
        else Close();
    }

    /// <summary>Nach dem Lauf: hat ein Fehler währenddessen das Schließen verlangt, jetzt schließen.</summary>
    public void CloseAfterScan()
    {
        if (!_closeAfterScan) return;
        _closeAfterScan = false;
        Close();
    }

    /// <summary>Die Zeile „Fehler (‹Typ›)“, wenn die Schranke sie zulässt.</summary>
    public void Fail(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        if (_failures.ShouldLog()) _error(ex.GetType().Name);
    }

    /// <summary>Einen Fehler in der Schranke zählen; true, wenn seine Zeile ins Protokoll soll.</summary>
    public bool ShouldLog() => _failures.ShouldLog();

    /// <summary>Sperre nach einem Fehler setzen und ihre Dauer liefern.</summary>
    public TimeSpan Failed(TimeSpan now)
    {
        _schedule.StoreFailed(now);
        return _schedule.StoreWait(now) ?? ArtifactCatalogSchedule.FirstRetry;
    }

    /// <summary>Beginn eines Schritts: „berührt“ vergessen.</summary>
    public void StartStep() => _touched = false;

    /// <summary>Der Schritt gelang: hat er mit dem Store gearbeitet, ist die Sperre weg.</summary>
    public void StepSucceeded()
    {
        if (_touched) _schedule.StoreSucceeded();
    }

    /// <summary>Still schließen (schon kaputt: das nächste Öffnen versucht es neu).</summary>
    public void Close()
    {
        try
        {
            Current?.Dispose();
        }
        catch (Exception)
        {
            // schon kaputt: das nächste Open versucht es neu
        }
        Current = null;
    }

    /// <summary>Ende des Threads: schließen, ein Fehler dabei kommt ohne Schranke ins Protokoll.</summary>
    public void Release()
    {
        try
        {
            Current?.Dispose();
        }
        catch (Exception ex)
        {
            _error(ex.GetType().Name);
        }
        Current = null;
    }
}
