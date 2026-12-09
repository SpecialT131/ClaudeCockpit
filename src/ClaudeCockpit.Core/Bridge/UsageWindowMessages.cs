// UsageWindowMessages.cs – die feste Liste der Nachrichten, die das Nutzungsfenster (abgedockter Reiter „Nutzung“) vom
//                          Host annimmt, die Tür nach dem Andocken und die Wache der Hauptseite
// Zweck:
//        Nichts aus dem Nutzungsfenster erreicht Claude. Der Router des Fensters (UsageWindow, App) fragt Accepts vor
//        seinem switch; alles andere wird verworfen (je Typ einmal ins Protokoll, mit dem Grund). Angenommen: usage-ready,
//        usage-open, usage-close, usage-dock, open-file, reveal-file, editor-chosen, clipboard-write, log und command nur
//        mit dem Namen close. Grund der übrigen: „kein Terminal“ (Nachricht mit term, WebMessageParser.IsTerminalMessage),
//        sonst „nur im Hauptfenster“ – auch usage-undock und alle Typen der Vorschau.
//        Nach dem Andocken (das Hauptfenster hat den Reiter zurückgeholt) gilt die Tür Accepts(message, docked: true, …):
//        alles außer log mit dem Grund „angedockt“, vor jedem anderen Grund.
//        RefusedOnMainPage (Router der Hauptseite, wie PreviewWindowMessages.RefusedOnMainPage): Bei abgedocktem Reiter geht
//        ein usage-open der Hauptseite nicht an den Dienst – der Reiter gehört dann dem Fenster, sonst läse er zweimal und
//        stünde in beiden Fenstern; der Router holt stattdessen das Fenster nach vorn (wie ein zweites usage-undock).
//        Rein, ohne Fenster; Tests in UsageWindowMessagesTests. Agenten-, Archiv- und Vorschaufenster nehmen keinen der
//        neuen Typen an („nur im Hauptfenster“).
// Stand: 2026-12-06
namespace ClaudeCockpit.Core.Bridge;

public static class UsageWindowMessages
{
    /// <summary>Grund im Protokoll für jede Nachricht nach dem Andocken (außer log).</summary>
    public const string DockedReason = "angedockt";

    /// <summary>Ob das Nutzungsfenster die Nachricht annimmt; sonst der Grund fürs Protokoll (angenommen: leer).</summary>
    public static bool Accepts(WebMessage message, out string reason)
    {
        ArgumentNullException.ThrowIfNull(message);
        reason = "";
        switch (message)
        {
            case UsageReadyMessage:
            case UsageOpenMessage:
            case UsageCloseMessage:
            case UsageDockMessage:
            case OpenFileMessage:
            case RevealFileMessage:
            case EditorChosenMessage:
            case ClipboardWriteMessage:
            case LogMessage:
            case CommandMessage { Name: "close" }:
                return true;
            default:
                reason = WebMessageParser.IsTerminalMessage(message) ? "kein Terminal" : "nur im Hauptfenster"; // de: Protokoll
                return false;
        }
    }

    /// <summary>Tür des Routers: nach dem Andocken (<paramref name="docked"/>) nur log (sonst Grund „angedockt“), vorher
    /// <see cref="Accepts(WebMessage, out string)"/>.</summary>
    public static bool Accepts(WebMessage message, bool docked, out string reason)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (docked && message is not LogMessage)
        {
            reason = DockedReason;
            return false;
        }
        return Accepts(message, out reason);
    }

    /// <summary>Router der Hauptseite: true, wenn <paramref name="message"/> ein <c>usage-open</c> ist und der Reiter
    /// abgedockt ist (<paramref name="detached"/>) – dann nicht an den Dienst, sondern das Fenster nach vorn.</summary>
    public static bool RefusedOnMainPage(WebMessage message, bool detached)
    {
        ArgumentNullException.ThrowIfNull(message);
        return detached && message is UsageOpenMessage;
    }
}
