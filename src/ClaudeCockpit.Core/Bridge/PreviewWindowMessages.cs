// PreviewWindowMessages.cs – die feste Liste der Nachrichten, die das Vorschaufenster vom Host annimmt
// Stand: 2026-12-06
namespace ClaudeCockpit.Core.Bridge;

public static class PreviewWindowMessages
{
    /// <summary>Ob das Vorschaufenster des Reiters <paramref name="ownTab"/> die Nachricht annimmt; sonst der Grund fürs
    /// Protokoll (angenommen: leer).</summary>
    public static bool Accepts(WebMessage message, string ownTab, out string reason)
    {
        ArgumentNullException.ThrowIfNull(message);
        reason = "";
        switch (message)
        {
            case PreviewReadyMessage:
            case FileChangesRequest:
            case GitDiffRequest:
            case OpenFileMessage:
            case RevealFileMessage:
            case EditorChosenMessage:
            case ClipboardWriteMessage:
            case OpenLinkMessage:
            case LogMessage:
            case ShowInMainMessage:
            case CommandMessage { Name: "close" }:
                return true;
            case PreviewDockMessage dock:
                return OwnTab(dock.Tab, ownTab, out reason);
            case PreviewOpenMessage open:
                return OwnTab(open.Tab, ownTab, out reason);
            case PreviewCloseMessage close:
                return OwnTab(close.Tab, ownTab, out reason);
            case PreviewImageRequest image:
                return OwnTab(image.Tab, ownTab, out reason);
            default:
                reason = WebMessageParser.IsTerminalMessage(message) ? "kein Terminal" : "nur im Hauptfenster"; // de: Protokoll
                return false;
        }
    }

    /// <summary>Router der Hauptseite: true mit der
    /// Kennung, wenn <paramref name="message"/> ein <c>preview-open</c>, <c>preview-close</c> oder <c>preview-image</c>
    /// für einen abgedockten Reiter ist (<paramref name="isDetached"/>, im Hauptfenster
    /// <c>PreviewWindowRegistry.Contains</c>) – dessen Eintrag im PreviewService gehört dem Vorschaufenster. Ohne
    /// <paramref name="isDetached"/> nie.</summary>
    public static bool RefusedOnMainPage(WebMessage message, Func<string, bool>? isDetached,
                                         [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? tab)
    {
        ArgumentNullException.ThrowIfNull(message);
        tab = message switch
        {
            PreviewOpenMessage open => open.Tab,
            PreviewCloseMessage close => close.Tab,
            PreviewImageRequest image => image.Tab,
            _ => null,
        };
        if (tab is null || isDetached is null || !isDetached(tab))
        {
            tab = null;
            return false;
        }
        return true;
    }

    private static bool OwnTab(string? tab, string ownTab, out string reason)
    {
        // Ohne eigene Kennung (null oder leer) gilt nichts als „eigener Reiter“.
        var own = !string.IsNullOrEmpty(ownTab) && string.Equals(tab, ownTab, StringComparison.Ordinal);
        reason = own ? "" : "fremder Reiter"; // de: Protokoll
        return own;
    }
}
