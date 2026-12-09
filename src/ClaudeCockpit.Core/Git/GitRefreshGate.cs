// GitRefreshGate.cs – ob GitService jetzt abgleichen darf: mit onlyWhileActive nur bei aktivem Fenster, sonst immer
// Zweck: Im Bereich „Dateien“ der Zentrale läuft
//        kein git status, solange die Zentrale nicht aktiv ist – auch nicht auf eine Änderung von index oder refs, nicht nach
//        einer neuen Einstellung und nicht als erster Abgleich nach dem Anlegen. Was in dieser Zeit ausgelöst wurde, merkt
//        die Sperre (Held); bei der Aktivierung gleicht GitService genau einmal ab, sofort (Now). Ohne Option (Standard für
//        Hauptfenster, Agenten- und Vorschaufenster) ändert sich nichts: jeder Auslöser darf, und die Aktivierung stößt wie
//        bisher einen entprellten Abgleich an (Debounced). Ein Abgleich, der schon läuft, endet normal.
// Stand: 2026-11-21
namespace ClaudeCockpit.Core.Git;

/// <summary>Was GitService bei einem Wechsel der Aktivierung tun soll.</summary>
public enum GitActivation
{
    /// <summary>Nichts (inaktiv geworden oder unverändert).</summary>
    None,

    /// <summary>Aktiv geworden: entprellter Abgleich wie bisher.</summary>
    Debounced,

    /// <summary>Aktiv geworden, und inaktiv war ein Abgleich zurückgehalten: genau einer, sofort.</summary>
    Now,
}

/// <summary>Sperre der Abgleiche (Kopf).</summary>
/// <param name="onlyWhileActive">true: nur bei aktivem Fenster abgleichen (Zentrale); false: wie bisher.</param>
public sealed class GitRefreshGate(bool onlyWhileActive)
{
    /// <summary>Ist das Fenster aktiv (letzter Stand von <see cref="SetActive"/>; zu Beginn nicht)?</summary>
    public bool Active { get; private set; }

    /// <summary>Wurde inaktiv ein Abgleich zurückgehalten?</summary>
    public bool Held { get; private set; }

    /// <summary>Ein Auslöser (erster Abgleich, Takt, Beobachtung, Konfiguration): true = jetzt abgleichen; false = bis zur
    /// Aktivierung zurückgehalten.</summary>
    public bool Allow()
    {
        if (onlyWhileActive && !Active)
        {
            Held = true;
            return false;
        }
        return true;
    }

    /// <summary>Neuer Stand der Aktivierung (Kopf).</summary>
    public GitActivation SetActive(bool active)
    {
        if (active == Active) return GitActivation.None;
        Active = active;
        if (!active) return GitActivation.None;
        var held = Held;
        Held = false;
        return held ? GitActivation.Now : GitActivation.Debounced;
    }
}
