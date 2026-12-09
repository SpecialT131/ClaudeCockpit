// CentralArtifactJump.cs – Sprungziel „dort zeigen, wo das Artefakt schon als Reiter der Zentrale steht“
// Zweck: Ein Cockpit, das ein Artefakt zeigen soll, springt zur Zentrale, wenn sie
//        läuft und das Artefakt dort als Reiter gemerkt ist; sonst zeigt es wie bisher selbst. Rein, ohne Dateizugriff: Die
//        Einträge liest der Aufrufer mit CockpitStatusStore.ReadAll, die Reiter mit CentralArtifactTabsFile.Load.
// Stand: 2026-11-25
namespace ClaudeCockpit.Core.Central;

public static class CentralArtifactJump
{
    /// <summary>Eintrag der laufenden Zentrale, wenn das Artefakt dort als Reiter gemerkt ist; sonst null.</summary>
    public static CockpitStatus? Target(IReadOnlyList<CockpitStatus> entries, CentralArtifactTabsData? tabs, string key,
                                        string normalizedUrl)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (tabs is null || !CentralArtifactTabsFile.Contains(tabs, key, normalizedUrl)) return null;
        return CentralHandoff.FindCentral(entries);
    }
}
