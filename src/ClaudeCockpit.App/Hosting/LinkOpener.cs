// LinkOpener.cs – open-link: ein Link nach UrlPolicy, eine Stelle für Haupt-, Agenten- und Vorschaufenster
// Stand: 2026-11-12
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App.Hosting;

internal static class LinkOpener
{
    /// <param name="showArtifact">Anzeige claude.ai (Kopf); null = wie Stufe A (Browser).</param>
    public static void Open(string uri, FileActions files, IBridgeSink replyTo, FileLog log, Func<string, bool>? showArtifact = null)
    {
        if (showArtifact is not null && ArtifactLinks.TryNormalize(uri, out var link) && TryShow(showArtifact, link, log))
            return;
        var action = UrlPolicy.Classify(uri);
        switch (action)
        {
            case { Kind: LinkKind.Browser }:
                ShellActions.OpenInBrowser(action, log);
                break;
            case { Kind: LinkKind.File, Target: { } target }:
                files.OpenLinkFile(target, replyTo);
                break;
            default:
                log.Info("Link gesperrt (UrlPolicy); nichts geöffnet.");
                break;
        }
    }

    /// <summary>Nur Browser-Links nach UrlPolicy (Kopf; Weg nach außen der Anzeige claude.ai): Start im Hintergrund nach dem
    /// Loslassen der Eingabetaste (ShellActions.OpenInBrowser); alles andere gesperrt.</summary>
    public static void OpenInBrowser(string uri, FileLog log)
    {
        var action = UrlPolicy.Classify(uri);
        if (action is { Kind: LinkKind.Browser })
            ShellActions.OpenInBrowser(action, log);
        else
            log.Info("Link gesperrt (UrlPolicy); nichts geöffnet.");
    }

    /// <summary>showArtifact aufrufen; ein Fehler darin gilt als „nicht angezeigt“ (dann Stufe A). Nie den Link ins
    /// Protokoll.</summary>
    private static bool TryShow(Func<string, bool> showArtifact, string link, FileLog log)
    {
        try
        {
            return showArtifact(link);
        }
        catch (Exception ex)
        {
            log.Error($"Anzeige claude.ai: Link nicht übernommen ({ex.GetType().Name}); öffnet im Browser.");
            return false;
        }
    }
}
