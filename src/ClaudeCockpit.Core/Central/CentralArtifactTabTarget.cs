// CentralArtifactTabTarget.cs – Reiter, den ein Wunsch aus einem Cockpit in der Zentrale öffnet
// Zweck: Die Zentrale holt den Wunsch
//        (CentralArtifactRequest.TryTake, Link schon normalisiert) und schlägt ihn in der Tabelle ihres Verzeichnisses nach
//        (Schlüssel bzw. Link). Kennt das Verzeichnis ihn, gelten dessen Schlüssel und Titel – wie beim „Anzeigen“ im Bereich
//        „Artefakte“ –, sonst Schlüssel und Titel des Wunsches; der Link ist immer der des Wunsches. Mit ArtifactTabs.Find (Schlüssel
//        oder Link) ergibt derselbe Artefakt so nie einen zweiten Reiter. „Gelöscht“ im Verzeichnis hindert nicht (der Klick im
//        Cockpit ist die Handlung; das Cockpit kann den Artefakt live kennen, bevor das Verzeichnis ihn nachliest). Rein.
// Stand: 2026-11-25
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Central;

public static class CentralArtifactTabTarget
{
    /// <summary>Schlüssel, Link und Titel des Reiters zum Wunsch <paramref name="request"/>; <paramref name="known"/> = Eintrag des
    /// Verzeichnisses (null = unbekannt).</summary>
    public static ArtifactTabEntry FromRequest(CentralArtifactRequestData request, ArtifactLookup? known)
    {
        ArgumentNullException.ThrowIfNull(request);
        var title = string.IsNullOrWhiteSpace(known?.Title) ? request.Title : known.Title;
        return new ArtifactTabEntry(known?.Key ?? request.Key, request.Url, title);
    }
}
