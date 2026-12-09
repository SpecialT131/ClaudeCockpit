// PreviewWindowRules.cs – Entscheidungen des Hauptfensters über Vorschaufenster: Abdocken, Andocken, Fenster zu
// Zweck: Das Hauptfenster (MainWindow.Previews.cs) fragt
//        diese Regeln vor und nach dem Warten auf das Loslassen der Eingabetaste und beim Closed eines Vorschaufensters.
//        So hat jeder Reiter genau einen Ausgang: angedockt oder ganz zu, nie beides und nie verwaist – auch wenn ein
//        zweites preview-dock (Doppelklick auf „⇤ Andocken“) oder ein command close während des Wartens ankommt.
// Stand: 2026-12-06
namespace ClaudeCockpit.Core.Files;

/// <summary>Was das Hauptfenster tut, wenn ein Vorschaufenster zu ist (<see cref="PreviewWindowRules.Closed"/>).</summary>
public enum PreviewWindowClosedAction
{
    /// <summary>Nichts am Reiter: angedockt, schon geschlossen oder nie abgedockt.</summary>
    None,

    /// <summary>Reiter zu: aus dem Register, genau einmal <c>PreviewService.Close</c>, <c>preview-windows</c>.</summary>
    CloseTab,

    /// <summary>Mit dem Cockpit geschlossen: nur aus dem Register (kein <c>preview-windows</c>, keine eigene Lage).</summary>
    WithCockpit,

    /// <summary>Zurück an die Hauptseite nach einem Fehler vor dem ersten Handschlag: aus dem Register,
    /// <c>preview-docked</c> mit dem Eintrag vom Abdocken, <c>preview-windows</c>; kein <c>PreviewService.Close</c>.</summary>
    DockBack,
}

public static class PreviewWindowRules
{
    /// <summary>Das Cockpit schließt (Abdocken und Andocken).</summary>
    public const string CockpitClosing = "das Cockpit schließt"; // de: Protokoll
    /// <summary>Der Reiter oder seine Datei ist schon abgedockt (Abdocken).</summary>
    public const string AlreadyDetached = "schon abgedockt";
    /// <summary>Schon <see cref="PreviewWindowRegistry.MaxWindows"/> Vorschaufenster (Abdocken).</summary>
    public const string TooMany = "zu viele Vorschaufenster";
    /// <summary>Die Pfadregel sperrt die Datei (Abdocken).</summary>
    public const string PathDenied = "Pfad gesperrt";
    /// <summary>Fenster zu, schon angedockt oder nicht mehr im Register (Andocken).</summary>
    public const string WindowGone = "Fenster schon zu"; // de: Protokoll
    /// <summary>Die Hauptseite ist nicht geladen (Andocken; Neuaufbau der Anzeige).</summary>
    public const string MainPageNotLoaded = "Hauptseite nicht geladen"; // de: Protokoll
    /// <summary>Die Hauptseite hat seit dem Eingang von preview-undock neu geladen.</summary>
    public const string PageReloaded = "Seite neu geladen";

    /// <summary>Abdocken des Reiters <paramref name="tab"/> mit dem geprüften Pfad (<c>SessionPaths.CheckFilePath</c>,
    /// null = gesperrt): null = öffnen, sonst der Grund (Reihenfolge im Kopf). <paramref name="samePage"/> = die Hauptseite
    /// ist noch die, die preview-undock geschickt hat (vor dem Warten immer).</summary>
    public static string? UndockRefusal(bool cockpitClosing, PreviewWindowRegistry registry, string tab, string? checkedPath,
                                        bool samePage = true)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (cockpitClosing) return CockpitClosing;
        if (!samePage) return PageReloaded;
        if (registry.Contains(tab)) return AlreadyDetached;
        if (registry.Count >= PreviewWindowRegistry.MaxWindows) return TooMany;
        if (string.IsNullOrWhiteSpace(checkedPath)) return PathDenied;
        return registry.FindByPath(checkedPath) is not null ? AlreadyDetached : null;
    }

    /// <summary>Andocken nach dem Warten auf das Loslassen der Eingabetaste: null = andocken, sonst der Grund.
    /// <paramref name="windowOpen"/> = das Fenster ist noch das offene des Reiters; <paramref name="registered"/> = sein
    /// Reiter steht noch im Register.</summary>
    public static string? DockRefusal(bool cockpitClosing, bool windowOpen, bool windowDocked, bool registered, bool mainPageLoaded)
    {
        if (cockpitClosing) return CockpitClosing;
        if (!windowOpen || windowDocked || !registered) return WindowGone;
        return mainPageLoaded ? null : MainPageNotLoaded;
    }

    /// <summary>Ein Vorschaufenster ist zu: was mit seinem Reiter geschieht. <paramref name="closingPreviews"/> = das
    /// Cockpit schließt seine Vorschaufenster; <paramref name="registered"/> = sein Reiter steht noch im
    /// Register und gehört diesem Fenster; <paramref name="failedBeforeReady"/> = das Fenster schloss nach einem eigenen
    /// Fehler vor seinem ersten Handschlag;
    /// <paramref name="mainPageLoaded"/> = die Hauptseite kann den Reiter mit preview-docked zurücknehmen.</summary>
    public static PreviewWindowClosedAction Closed(bool closingPreviews, bool windowDocked, bool registered,
                                                   bool failedBeforeReady = false, bool mainPageLoaded = true)
    {
        if (windowDocked || !registered) return PreviewWindowClosedAction.None;
        if (closingPreviews) return PreviewWindowClosedAction.WithCockpit;
        return failedBeforeReady && mainPageLoaded ? PreviewWindowClosedAction.DockBack : PreviewWindowClosedAction.CloseTab;
    }
}
