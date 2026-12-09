// CentralArchiveSource.cs – Lesequelle des Archivfensters der Zentrale: Ablageorte nur lesend geöffnet, solange das Fenster offen ist
// Stand: 2026-12-05
using System.IO;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Central;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.App.Hosting;

internal sealed class CentralArchiveSource : IArchiveWindowSource, IAsyncDisposable
{
    private const string LinePrefix = "Zentrale: Archivfenster: "; // de: Protokoll

    private readonly FileLog _log;
    private readonly IReadOnlyList<ArchiveIndex> _indexes;   // die Indizes der gehaltenen Orte (fest ab dem Öffnen)
    private IReadOnlyList<ArchiveSite>? _sites;   // null nach dem Freigeben; Lesen und Tausch ohne Sperre (Volatile, Interlocked)

    private CentralArchiveSource(IReadOnlyList<ArchiveSite> sites, IReadOnlyList<ArchiveSiteFacts> facts, IReadOnlyList<string> claudeRoots,
        string defaultFolder, FileLog log)
    {
        _sites = sites;
        _indexes = sites.Select(s => s.Index!).ToList();
        _log = log;
        ClaudeRoots = claudeRoots;
        DefaultFolder = defaultFolder;
        Status = CentralArchive.ReadOnlyStatus(facts);
    }

    /// <summary>Öffnet alle <paramref name="folders"/> nur lesend auf dem Thread-Pool; null = kein Ort lesbar. Wirft nicht für
    /// einen einzelnen Ort (er fehlt dann), nur bei null-Argumenten. <paramref name="defaultFolder"/> = Standardort aus
    /// <c>StartupState.ArchiveDefaultFolder</c>.</summary>
    internal static Task<CentralArchiveSource?> OpenAsync(IReadOnlyList<string> folders, IReadOnlyList<string> claudeRoots, string defaultFolder,
        FileLog log)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(claudeRoots);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultFolder);
        ArgumentNullException.ThrowIfNull(log);
        return Task.Run(() => OpenPlaces(folders, claudeRoots, defaultFolder, log));
    }

    public IReadOnlyList<ArchiveIndex> LiveIndexes => Volatile.Read(ref _sites) is null ? [] : _indexes;

    public ArchiveStatus Status { get; }

    /// <summary>Kommt nie: der Stand der Zentrale ist fest (nur lesen, nichts zu tun).</summary>
    public event Action<ArchiveStatus>? StatusChanged
    {
        add { }
        remove { }
    }

    public string DefaultFolder { get; }

    /// <summary>Nie: die Zentrale liest nur und richtet nichts ein.</summary>
    public bool SetsUpDefault => false;

    public IReadOnlyList<string> ClaudeRoots { get; }

    /// <summary>Zahl der gehaltenen Orte (für das Protokoll der Zentrale).</summary>
    internal int Places => _indexes.Count;

    /// <summary>Gibt die Orte auf dem Thread-Pool frei; mehrfach aufrufbar. Nie auf dem UI-Thread abwarten.</summary>
    public ValueTask DisposeAsync()
    {
        var sites = Interlocked.Exchange(ref _sites, null);
        if (sites is null) return ValueTask.CompletedTask;
        var log = _log;
        return new ValueTask(Task.Run(() => ReleasePlaces(sites, log)));
    }

    // ── Thread-Pool ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Thread-Pool: je Ort nur lesend öffnen; behalten nur Read mit Index, die übrigen gleich hier freigeben. Ohne Quelle
    /// (kein Ort lesbar oder ein Fehler) gibt es alle schon geöffneten Orte hier wieder frei. Wirft nie.</summary>
    private static CentralArchiveSource? OpenPlaces(IReadOnlyList<string> folders, IReadOnlyList<string> claudeRoots, string defaultFolder,
        FileLog log)
    {
        var sites = new List<ArchiveSite>(folders.Count);
        CentralArchiveSource? source = null;
        try
        {
            foreach (var folder in folders)
            {
                ArchiveSite? site = null;
                try
                {
                    site = ArchiveSite.OpenReadOnly(folder, claudeRoots);
                    if (site.Access == ArchiveAccess.Read && site.Index is not null)
                    {
                        sites.Add(site);
                        site = null;
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException or InvalidOperationException
                                              or ArgumentException or NotSupportedException)
                {
                    // Ort nicht lesbar (wie die Suche in Gesprächen, CentralTalks.SearchPlaces): er fehlt in der Zählung
                }
                catch (Exception e)
                {
                    log.Warn($"{LinePrefix}Ort nicht lesbar ({e.GetType().Name}).");
                }
                try
                {
                    site?.Dispose();   // nicht lesbar (ohne Datenbank, anderer Schemastand, belegt): gleich wieder zu
                }
                catch (Exception e)
                {
                    log.Warn($"{LinePrefix}Orte nicht freigegeben ({e.GetType().Name}).");
                }
            }
            log.Info($"{LinePrefix}{sites.Count} von {folders.Count} Orten lesbar.");
            if (sites.Count > 0) source = new CentralArchiveSource(sites, sites.Select(s => FactsOf(s, log)).ToList(), claudeRoots, defaultFolder, log);
        }
        catch (Exception e)
        {
            log.Error($"{LinePrefix}Orte nicht geöffnet ({e.GetType().Name}).");
        }
        if (source is not null) return source;
        foreach (var site in sites)
        {
            try
            {
                site.Dispose();
            }
            catch (Exception e)
            {
                log.Warn($"{LinePrefix}Orte nicht freigegeben ({e.GetType().Name}).");
            }
        }
        return null;
    }

    /// <summary>Thread-Pool: Zahlen eines gehaltenen Orts für den Fuß (ohne freien Platz: die Zentrale schreibt nicht). Wirft nie;
    /// scheitert das Lesen, zählt der Ort mit 0.</summary>
    private static ArchiveSiteFacts FactsOf(ArchiveSite site, FileLog log)
    {
        try
        {
            return site.Facts(_ => null);
        }
        catch (Exception e)
        {
            log.Warn($"{LinePrefix}Zahlen nicht gelesen ({e.GetType().Name}).");
            return new ArchiveSiteFacts(site.Folder, site.Access, 0, 0, 0, 0, 1, null, 0);
        }
    }

    /// <summary>Thread-Pool: jeden Ort freigeben (wartet auf laufende Anfragen seines Index), je für sich. Wirft nie.</summary>
    private static void ReleasePlaces(IReadOnlyList<ArchiveSite> sites, FileLog log)
    {
        var failed = false;
        foreach (var site in sites)
        {
            try
            {
                site.Dispose();
            }
            catch (Exception e)
            {
                failed = true;
                log.Warn($"{LinePrefix}Orte nicht freigegeben ({e.GetType().Name}).");
            }
        }
        if (!failed && sites.Count > 0) log.Info($"{LinePrefix}Orte freigegeben.");
    }
}
