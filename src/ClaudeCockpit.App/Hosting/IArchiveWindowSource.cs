// IArchiveWindowSource.cs – was das Archivfenster liest (IArchiveWindowSource) und was es tut (IArchiveWindowActions)
// Stand: 2026-12-04
using ClaudeCockpit.Core.Archive;

namespace ClaudeCockpit.App.Hosting;

/// <summary>Was das Archivfenster liest: lesbare Indizes, Stand, Standardort, Claudes Ordner.</summary>
internal interface IArchiveWindowSource
{
    /// <summary>Indizes der lesbaren Orte, vor jeder Anfrage neu gelesen; von jedem Thread aus nutzbar.</summary>
    IReadOnlyList<ArchiveIndex> LiveIndexes { get; }

    /// <summary>Stand für archive-state.</summary>
    ArchiveStatus Status { get; }

    /// <summary>Neuer Stand; auf einem Thread des Thread-Pools, der jeweils neueste.</summary>
    event Action<ArchiveStatus>? StatusChanged;

    /// <summary>Standardort des Archivs aus <c>StartupState.ArchiveDefaultFolder</c>: <c>%LOCALAPPDATA%\ClaudeCockpit\archiv</c>
    /// bzw. der Ordner von <c>--cockpit-archive-default</c>.</summary>
    string DefaultFolder { get; }

    /// <summary>Richtet dieser Archivdienst den Standardort ein, sobald der Platz reicht (<c>ArchiveWorker.SetsUpDefault</c>)? Die
    /// Zentrale nie (nur lesen). Für den Zustand der Standardort-Zeile; von jedem Thread aus.</summary>
    bool SetsUpDefault { get; }

    /// <summary>Claudes Ordner, in denen das Cockpit nie etwas anlegt (Prüfung von Ordner- und Zip-Wahl).</summary>
    IReadOnlyList<string> ClaudeRoots { get; }
}

/// <summary>Die Werkzeuge des Archivfensters: nur der Archivdienst eines Cockpits.</summary>
internal interface IArchiveWindowActions
{
    /// <summary>Wartet auf den Arbeits-Thread – nie auf dem UI-Thread aufrufen.</summary>
    PackPreview Preview(DateOnly from, DateOnly to);

    Task<IReadOnlyList<PackResult>> PackAsync(DateOnly from, DateOnly to);

    void CancelPack();

    Task<ArchiveMoveResult> MoveAsync(string from, string to, CancellationToken ct = default);

    Task<PackedArchive> OpenPackedAsync(string zipPath, CancellationToken ct = default);

    void RequestRebuild();
}
