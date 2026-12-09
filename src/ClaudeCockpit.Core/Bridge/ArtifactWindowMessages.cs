// ArtifactWindowMessages.cs – die feste Liste der Nachrichten, die das Fenster der abgedockten Anzeige claude.ai
//                             (artifact-window.html, Kopfzeile über der Anzeige) vom Host annimmt
// Stand: 2026-12-06
namespace ClaudeCockpit.Core.Bridge;

public static class ArtifactWindowMessages
{
    /// <summary>Ob das Fenster der abgedockten Anzeige die Nachricht annimmt.</summary>
    public static bool Accepts(WebMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message is ArtifactWindowReadyMessage or ArtifactViewDockMessage or ArtifactViewBrowserMessage
            or ArtifactViewReloadMessage or ArtifactViewConsentMessage or ArtifactTabMessage or LogMessage;
    }

    /// <summary>Grund im Protokoll für eine verworfene Nachricht: „kein Terminal“ bei einer Nachricht mit term, sonst „nur im
    /// Hauptfenster“ (wie UsageWindowMessages).</summary>
    public static string RefusalReason(WebMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return WebMessageParser.IsTerminalMessage(message) ? "kein Terminal" : "nur im Hauptfenster"; // de: Protokoll
    }
}
