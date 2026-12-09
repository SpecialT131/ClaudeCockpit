// MainWindow.Guide.cs – Anleitung im Hauptfenster: Zugang zum GuideHost des Prozesses, Freigabe der Folge beim Schließen
// Stand: 2026-12-04
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.Core.Guide;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    GuideHost? IRouterWindow.Guide => _startup.Guide;

    /// <summary>Folge dieses Fensters freigeben (OnClosed). Wirft nie.</summary>
    private void ReleaseGuide() => _startup.Guide?.Release(GuideOwners.Main);
}