// CentralConfigChange.cs – was eine neue config.json für die Leser der Zentrale ändert: Pfad von Claude und Orte des Archivs
// Stand: 2026-11-21
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Central;

/// <summary>Wann die Zentrale die Orte des Archivs nach einer Änderung von config.json neu liest.</summary>
public enum CentralArchiveReload
{
    /// <summary>Nicht (keine Änderung an archive.* oder das Fenster schließt).</summary>
    None,

    /// <summary>Sofort (Stufe Poll).</summary>
    Now,

    /// <summary>Beim nächsten Wiederherstellen (minimiert).</summary>
    OnRestore,
}

/// <summary>Was sich für die Leser der Zentrale geändert hat (Regeln im Kopf der Datei).</summary>
public sealed record CentralConfigChange(bool ClaudePath, bool Archive)
{
    /// <summary>Vergleich der vorigen mit der neuen Konfiguration.</summary>
    public static CentralConfigChange Of(CockpitConfig before, CockpitConfig after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return new CentralConfigChange(
            !string.Equals(PathText(before.ClaudePath), PathText(after.ClaudePath), StringComparison.OrdinalIgnoreCase),
            !Equals(ArchiveKey(before), ArchiveKey(after)));
    }

    /// <summary>Wann die Orte des Archivs neu gelesen werden (Kopf).</summary>
    public static CentralArchiveReload ArchiveReload(CentralConfigChange change, CentralReadStages stages)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (!change.Archive || !stages.Watch) return CentralArchiveReload.None;
        return stages.Poll ? CentralArchiveReload.Now : CentralArchiveReload.OnRestore;
    }

    private static string? PathText(string? path) => string.IsNullOrWhiteSpace(path) ? null : path.Trim();

    // Wie ArchiveWorker.ArchiveKey, dazu archive.syncMinutes (alle Schlüssel archive.*); ValueList vergleicht nach Inhalt.
    private static object ArchiveKey(CockpitConfig c) =>
        (c.ArchiveEnabled, c.ArchiveFolder, c.ArchiveProjects, c.ArchiveSyncMinutes, c.ArchiveFormerFolders);
}
