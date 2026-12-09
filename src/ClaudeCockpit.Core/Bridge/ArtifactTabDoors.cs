// ArtifactTabDoors.cs – welche Tür welche Aktion von artifact-tab annimmt
// Stand: 2026-11-25
namespace ClaudeCockpit.Core.Bridge;

public static class ArtifactTabDoors
{
    /// <summary>Ob die Kopfseite des Fensters der Zentrale die Aktion annimmt.</summary>
    public static bool HeadAccepts(string action) => action is ArtifactTabActions.Select or ArtifactTabActions.Load
        or ArtifactTabActions.Reload or ArtifactTabActions.Browser or ArtifactTabActions.Close or ArtifactTabActions.CloseOthers
        or ArtifactTabActions.MenuOpen or ArtifactTabActions.MenuClose;

    /// <summary>Ob die Seite der Zentrale die Aktion annimmt (nur „Fenster der Reiter öffnen“).</summary>
    public static bool CentralPageAccepts(string action) => action == ArtifactTabActions.Window;

    /// <summary>Ob die Hauptseite eines Cockpits die Aktion annimmt (nur „Als Reiter in der Zentrale öffnen“).</summary>
    public static bool MainPageAccepts(string action) => action == ArtifactTabActions.ToCentral;
}
