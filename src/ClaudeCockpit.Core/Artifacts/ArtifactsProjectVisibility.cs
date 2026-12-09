// ArtifactsProjectVisibility.cs – ob „Ganzes Projekt“ für das Lesen der Protokolle als sichtbar gilt
// Zweck: Verknüpft die Meldung der Seite (artifacts-project-visible: Schublade offen, Reiter vorn, nicht belegt, kein Startmodus,
//        aufgeklappt; ein Neuladen der Seite und der Abbau der Anzeige gelten als false) mit dem Zustand des Hauptfensters: Ist
//        es minimiert, gilt die Gruppe als nicht sichtbar, und der Dienst liest nicht (er bricht ein laufendes Lesen ab). Beim
//        Wiederherstellen gilt wieder der letzte Wert der Seite. Ein abgedocktes Fenster der Anzeige claude.ai zählt nicht – es
//        gilt das Hauptfenster, in dessen Schublade die Liste steht.
// Stand: 2026-11-19
namespace ClaudeCockpit.Core.Artifacts;

public sealed class ArtifactsProjectVisibility
{
    private bool _page;
    private bool _minimized;

    /// <summary>die Seite meldet „sichtbar“ und das Hauptfenster ist nicht minimiert.</summary>
    public bool Visible => _page && !_minimized;

    /// <summary>Meldung der Seite (bzw. false beim Neuladen und beim Abbau der Anzeige); liefert <see cref="Visible"/>.</summary>
    public bool SetPage(bool visible)
    {
        _page = visible;
        return Visible;
    }

    /// <summary>Hauptfenster minimiert bzw. wiederhergestellt; liefert <see cref="Visible"/>.</summary>
    public bool SetMinimized(bool minimized)
    {
        _minimized = minimized;
        return Visible;
    }
}
