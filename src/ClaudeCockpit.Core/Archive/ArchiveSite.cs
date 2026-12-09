// ArchiveSite.cs – ein geöffneter Ablageort des Archivdienstes: Sperre, Datenbank, Index
// Zweck: Entscheidet beim Öffnen, was dieses Cockpit an einem Ort darf (ArchiveAccess):
//        - in Claudes Ordner (ClaudeHome.Contains) → Unreachable, nichts angefasst (auch keine Sperrdatei);
//        - archive.lock frei → Write: die Sperre bleibt gehalten, bis der Ort schließt; beim Öffnen räumt ArchivePacker.Recover auf;
//        - archive.lock belegt (anderes Cockpit) und archive.db vorhanden → Read: Datenbank mit Mode=ReadOnly, ohne Schema, Index nur zum Suchen; ohne Datenbank → Busy (später erneut, nichts angelegt); anderer
//          Schemastand (user_version) → OtherVersion, der Ort bleibt aus;
//        - Fehler an Ordner, Sperre oder Datenbank → Unreachable.
//        OpenReadOnly öffnet frühere Ablageorte nie mit Sperre und nur lesend; fehlt dort die
//        Datenbank, gilt der Ort als nicht erreichbar. TryUpgrade holt die Sperre später (anderes Cockpit beendet), Reopen
//        öffnet Datenbank und Index bei gehaltener Sperre neu,
//        CloseKeepLock schließt beides für den Mover. Facts liefert die Zahlen für ArchiveSchedule.Compose. Alles auf dem
//        Thread des Schreibers (Archivdienst); nur Index (Lesen) ist von anderen Threads nutzbar.
// Stand: 2026-11-06
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Archive;

public sealed class ArchiveSite : IDisposable
{
    private ArchiveLock? _lock;

    private ArchiveSite(string folder) => Folder = folder;

    /// <summary>Ablageort (voller Pfad ohne Trenner am Ende).</summary>
    public string Folder { get; }

    public ArchiveAccess Access { get; private set; } = ArchiveAccess.Unreachable;

    /// <summary>Datenbank des Orts bei <see cref="ArchiveAccess.Write"/> und <see cref="ArchiveAccess.Read"/>, sonst null.</summary>
    public ArchiveStore? Store { get; private set; }

    /// <summary>Index über die Rohkopien (<c>&lt;ort&gt;\sessions</c>) bei Write und Read, sonst null.</summary>
    public ArchiveIndex? Index { get; private set; }

    public bool HoldsLock => _lock is not null;

    /// <summary>Nicht löschbare Reste aus <see cref="ArchivePacker.Recover"/> beim Öffnen mit Sperre.</summary>
    public int Leftovers { get; private set; }

    /// <param name="claudeRoots">Claudes Ordner (<see cref="ClaudeHome.RootOf"/>; mit eigener Quelle auch der übliche),
    /// leer = unbekannt.</param>
    /// <param name="freeBytes">Freier Platz eines Orts für <see cref="ArchivePacker"/> (null = unbekannt).</param>
    public static ArchiveSite Open(string folder, IReadOnlyList<string> claudeRoots, Func<string, long?> freeBytes)
    {
        ArgumentNullException.ThrowIfNull(freeBytes);
        var site = Create(folder, claudeRoots);
        if (site is null) return Unreachable(folder);
        try
        {
            site._lock = ArchiveLock.TryAcquire(site.Folder);
            if (site._lock is null)
            {
                site.OpenReadOnlyStore(missing: ArchiveAccess.Busy);
                return site;
            }
            site.OpenWritable(freeBytes);
            return site;
        }
        catch (Exception e) when (IsLocationError(e))
        {
            site.Dispose();
            site.Access = ArchiveAccess.Unreachable;
            return site;
        }
    }

    /// <summary>Früherer Ablageort: nie mit Sperre, nur lesend; ohne Datenbank nicht erreichbar.</summary>
    public static ArchiveSite OpenReadOnly(string folder, IReadOnlyList<string> claudeRoots)
    {
        var site = Create(folder, claudeRoots);
        if (site is null) return Unreachable(folder);
        try
        {
            site.OpenReadOnlyStore(missing: ArchiveAccess.Unreachable);
        }
        catch (Exception e) when (IsLocationError(e))
        {
            site.Dispose();
            site.Access = ArchiveAccess.Unreachable;
        }
        return site;
    }

    /// <summary>Read oder Busy → Write, wenn die Sperre jetzt frei ist (mit Recover). true = jetzt schreibend.</summary>
    public bool TryUpgrade(Func<string, long?> freeBytes)
    {
        ArgumentNullException.ThrowIfNull(freeBytes);
        if (Access is not (ArchiveAccess.Read or ArchiveAccess.Busy)) return Access == ArchiveAccess.Write;
        try
        {
            _lock = ArchiveLock.TryAcquire(Folder);
            if (_lock is null) return false;
            CloseKeepLock();   // die nur lesende Verbindung
            OpenWritable(freeBytes);
            return true;
        }
        catch (Exception e) when (IsLocationError(e))
        {
            Dispose();
            Access = ArchiveAccess.Unreachable;
            return false;
        }
    }

    /// <summary>Bei gehaltener Sperre Datenbank und Index neu öffnen (nach <see cref="CloseKeepLock"/>); die Sperre gibt es
    /// in der Zwischenzeit nie ab. true = wieder schreibend; sonst nicht erreichbar, Sperre frei.</summary>
    public bool Reopen(Func<string, long?> freeBytes)
    {
        ArgumentNullException.ThrowIfNull(freeBytes);
        if (_lock is null) return false;
        try
        {
            CloseKeepLock();
            OpenWritable(freeBytes);
            return true;
        }
        catch (Exception e) when (IsLocationError(e))
        {
            Dispose();
            Access = ArchiveAccess.Unreachable;
            return false;
        }
    }

    /// <summary>Schließt Index und Datenbank (Vorbedingung des Movers), die Sperre bleibt gehalten.</summary>
    public void CloseKeepLock()
    {
        Index?.Dispose();
        Index = null;
        Store?.Dispose();
        Store = null;
    }

    /// <summary>Zahlen für den Status: Sitzungen im Index, Rohkopien (files), Zips in <c>gepackt</c>, Vollständigkeit und
    /// freier Platz. Liest nur; Fehler zählen als 0 bzw. unbekannt.</summary>
    public ArchiveSiteFacts Facts(Func<string, long?> freeBytes)
    {
        ArgumentNullException.ThrowIfNull(freeBytes);
        if (Store is null || Index is null)
            return new ArchiveSiteFacts(Folder, Access, 0, 0, 0, 0, 1, null, Leftovers);
        var sessions = 0;
        var bytes = 0L;
        var completeness = 1.0;
        try
        {
            sessions = (int)Scalar("SELECT count(*) FROM sessions;");
            bytes = Scalar("SELECT coalesce(sum(size), 0) FROM files;");
            completeness = Index.Completeness;
        }
        catch (SqliteException)
        {
        }
        var (packedCount, packedBytes) = PackedZips();
        long? free;
        try
        {
            free = freeBytes(Folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            free = null;
        }
        return new ArchiveSiteFacts(Folder, Access, sessions, bytes, packedCount, packedBytes, completeness, free, Leftovers);
    }

    public void Dispose()
    {
        CloseKeepLock();
        _lock?.Dispose();
        _lock = null;
    }

    private static ArchiveSite? Create(string folder, IReadOnlyList<string> claudeRoots)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(claudeRoots);
        var site = new ArchiveSite(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
        return claudeRoots.Any(root => ClaudeHome.Contains(root, site.Folder)) ? null : site;
    }

    private static ArchiveSite Unreachable(string folder) =>
        new(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))) { Access = ArchiveAccess.Unreachable };

    private void OpenWritable(Func<string, long?> freeBytes)
    {
        Store = ArchiveStore.Open(Folder);
        Index = new ArchiveIndex(Store, new DirectorySource(Store.SessionsRoot));
        Leftovers = new ArchivePacker(Store, Index, freeBytes).Recover();
        Access = ArchiveAccess.Write;
    }

    private void OpenReadOnlyStore(ArchiveAccess missing)
    {
        var db = Path.Combine(Folder, ArchiveStore.DatabaseFileName);
        if (!File.Exists(db))
        {
            Access = missing;
            return;
        }
        try
        {
            Store = ArchiveStore.OpenReadOnly(db);
            Index = new ArchiveIndex(Store, new DirectorySource(Store.SessionsRoot));
            Access = ArchiveAccess.Read;
        }
        catch (ArchiveVersionException)
        {
            CloseKeepLock();
            Access = ArchiveAccess.OtherVersion;
        }
        catch (FileNotFoundException)
        {
            Access = missing;   // gerade gelöscht oder verschoben
        }
    }

    private long Scalar(string sql)
    {
        using var cmd = Store!.Connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar() is long n ? n : 0;
    }

    private (int Count, long Bytes) PackedZips()
    {
        var count = 0;
        var bytes = 0L;
        try
        {
            var dir = new DirectoryInfo(Path.Combine(Folder, ArchivePacker.PackedFolderName));
            if (!dir.Exists) return (0, 0);
            foreach (var zip in dir.EnumerateFiles("*.zip", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
            {
                if (!zip.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;   // Muster *.zip träfe auch *.zipx
                count++;
                bytes += zip.Length;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return (count, bytes);
    }

    private static bool IsLocationError(Exception e) =>
        e is IOException or UnauthorizedAccessException or SqliteException or System.Security.SecurityException;
}
