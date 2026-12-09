// ArchiveWindowMessages.cs – die feste Liste der Nachrichten, die das Archivfenster vom Host annimmt
// Stand: 2026-12-07
namespace ClaudeCockpit.Core.Bridge;

public static class ArchiveWindowMessages
{
    /// <summary>Werkzeuge, die im Lesemodus des Archivfensters der Zentrale verworfen werden: Packen,
    /// gepackte Archive, Orte, Ordnerwahl, Antwort auf die Frage beim Ordnerwechsel, Projekt
    /// entfernen, Verschieben, Neuaufbau. Gilt nur für angenommene Nachrichten.</summary>
    public static bool IsToolMessage(WebMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message is ArchivePackPreviewRequest or ArchivePackRequest or ArchivePackCancelMessage or ArchivePackedListRequest
            or ArchiveOpenPackedMessage or ArchiveClosePackedMessage or ArchiveLocationsRequest or ArchiveChooseFolderMessage
            or ArchiveFolderAnswerMessage or ArchiveRemoveProjectMessage or ArchiveMoveMessage or ArchiveRebuildMessage;
    }

    /// <summary>Ob das Archivfenster die Nachricht annimmt; sonst der Grund fürs Protokoll (angenommen: leer).</summary>
    public static bool Accepts(WebMessage message, out string reason)
    {
        ArgumentNullException.ThrowIfNull(message);
        reason = "";
        switch (message)
        {
            case ArchiveReadyMessage:
            case ArchiveSearchRequest:
            case ArchiveSessionsRequest:
            case ArchiveAgentRequest:
            case ArchiveCountsRequest:
            case ArchiveRawRequest:
            case ArchivePackPreviewRequest:
            case ArchivePackRequest:
            case ArchivePackCancelMessage:
            case ArchivePackedListRequest:
            case ArchiveOpenPackedMessage:
            case ArchiveClosePackedMessage:
            case ArchiveLocationsRequest:
            case ArchiveChooseFolderMessage:
            case ArchiveFolderAnswerMessage:
            case ArchiveRemoveProjectMessage:
            case ArchiveMoveMessage:
            case ArchiveRebuildMessage:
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
}
