// PreviewWindowGate.cs – Tür des Routers eines Vorschaufensters: erst „angedockt“, dann die feste Liste
// Zweck: Der Router von PreviewWindow (App) fragt vor seinem
//        switch nur diese Tür. Vor dem Andocken gilt PreviewWindowMessages.Accepts für den eigenen Reiter. Nach
//        MarkDocked (das Hauptfenster hat den Reiter zurückgeholt; die Kennung gehört dann der Hauptseite und ihr Eintrag
//        im PreviewService) wird alles außer log mit dem Grund „angedockt“ verworfen – auch ein fremder Reiter oder eine
//        Nachricht mit term: „angedockt“ geht vor. So ersetzt ein spätes preview-open des Fensters den Eintrag der
//        Hauptseite nicht, und ein preview-dock nach MarkDocked wird verworfen. MarkDocked ruft das Hauptfenster erst nach
//        dem Warten auf das Loslassen der Eingabetaste; ein zweites preview-dock (Doppelklick auf „⇤ Andocken“), das davor
//        kommt, lässt die Tür noch durch – genau einmal angedockt sichert das Hauptfenster mit PreviewWindowRules.DockRefusal. MarkDocked wirkt einmal (true nur beim ersten Aufruf). Rein, ohne Fenster; Tests in
//        PreviewWindowGateTests. Nicht thread-sicher: nur der UI-Thread des Fensters.
// Stand: 2026-11-08
namespace ClaudeCockpit.Core.Bridge;

public sealed class PreviewWindowGate
{
    /// <summary>Grund im Protokoll für jede Nachricht nach dem Andocken (außer log).</summary>
    public const string DockedReason = "angedockt";

    /// <param name="tab">Kennung des eigenen Reiters (<c>p‹n›</c>); leer oder nur Leerraum → <see cref="ArgumentException"/>.</param>
    public PreviewWindowGate(string tab)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tab);
        Tab = tab;
    }

    /// <summary>Kennung des eigenen Reiters.</summary>
    public string Tab { get; }

    /// <summary>Der Reiter ist wieder angedockt (<see cref="MarkDocked"/>).</summary>
    public bool Docked { get; private set; }

    /// <summary>Angedockt merken; true nur beim ersten Aufruf.</summary>
    public bool MarkDocked()
    {
        if (Docked) return false;
        Docked = true;
        return true;
    }

    /// <summary>Ob der Router die Nachricht verarbeitet: nach dem Andocken nur log (sonst Grund „angedockt“), vorher die
    /// feste Liste für den eigenen Reiter (<see cref="PreviewWindowMessages.Accepts"/>). Angenommen: Grund leer.</summary>
    public bool Accepts(WebMessage message, out string reason)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Docked && message is not LogMessage)
        {
            reason = DockedReason;
            return false;
        }
        return PreviewWindowMessages.Accepts(message, Tab, out reason);
    }
}
