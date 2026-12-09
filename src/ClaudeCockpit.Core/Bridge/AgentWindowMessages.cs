// AgentWindowMessages.cs – die feste Liste der Nachrichten, die das Agentenfenster vom Host annimmt
// Zweck: Kein Tastendruck aus dem Agentenfenster
//        erreicht Claude. Der Router des Hosts (AgentWindow.RouteCore) fragt Accepts vor seinem switch; alles andere
//        wird verworfen (je Typ einmal ins Protokoll, mit dem Grund). Angenommen: agents-ready, agent-detail,
//        messages-request, history-request, clipboard-write, log,
//        open-link, open-file, reveal-file, editor-chosen, show-in-main und command nur mit dem Namen close. Grund der übrigen:
//        „kein Terminal“ (Nachricht mit term, WebMessageParser.IsTerminalMessage), sonst „nur im Hauptfenster“. Rein,
//        ohne Fenster; BridgeTests ordnen jeden Typ bewusst ein. Nicht angenommen ist auch close-background-chosen.
//        Nicht angenommen sind auch die Typen des Vorschaufensters.
//        dazu guide-request, guide-seen, guide-reset und guide-enabled (Hinweise des Agentenfensters); nicht guide-offer.
// Stand: 2026-12-06
namespace ClaudeCockpit.Core.Bridge;

public static class AgentWindowMessages
{
    /// <summary>Ob das Agentenfenster die Nachricht annimmt; sonst der Grund fürs Protokoll (angenommen: leer).</summary>
    public static bool Accepts(WebMessage message, out string reason)
    {
        ArgumentNullException.ThrowIfNull(message);
        reason = "";
        switch (message)
        {
            case AgentsReadyMessage:
            case AgentDetailRequest:
            case MessagesRequest:
            case HistoryRequest:
            case ClipboardWriteMessage:
            case LogMessage:
            case OpenLinkMessage:
            case OpenFileMessage:
            case RevealFileMessage:
            case EditorChosenMessage:
            case ShowInMainMessage:
            case GuideRequestMessage:
            case GuideSeenMessage:
            case GuideResetMessage:
            case GuideEnabledMessage:
            case CommandMessage { Name: "close" }:
                return true;
            default:
                reason = WebMessageParser.IsTerminalMessage(message) ? "kein Terminal" : "nur im Hauptfenster"; // de: Protokoll
                return false;
        }
    }
}
