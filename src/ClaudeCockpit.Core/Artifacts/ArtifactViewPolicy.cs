// ArtifactViewPolicy.cs – Navigationsregeln der Anzeige claude.ai
// Stand: 2026-11-12
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Was die Anzeige mit einer Navigation tut.</summary>
public enum ArtifactNavigation { Allow, Browser, Block }

public static class ArtifactViewPolicy
{
    /// <summary>Navigation des Hauptrahmens: innerhalb claude.ai erlaubt, sonst Browser (nur bei Handlung) oder gesperrt.</summary>
    public static ArtifactNavigation MainFrame(string? uri, bool userInitiated)
    {
        try
        {
            if (IsClaudeAi(uri)) return ArtifactNavigation.Allow;
            return Foreign(uri, userInitiated);
        }
        catch
        {
            return ArtifactNavigation.Block;
        }
    }

    /// <summary>Neues Fenster: nie in der Anzeige; Browser nur bei Handlung des Nutzers.</summary>
    public static ArtifactNavigation NewWindow(string? uri, bool userInitiated)
    {
        try
        {
            return Foreign(uri, userInitiated);
        }
        catch
        {
            return ArtifactNavigation.Block;
        }
    }

    private static ArtifactNavigation Foreign(string? uri, bool userInitiated)
        => userInitiated && UrlPolicy.Classify(uri).Kind == LinkKind.Browser ? ArtifactNavigation.Browser : ArtifactNavigation.Block;

    private static bool IsClaudeAi(string? uri)
    {
        if (string.IsNullOrEmpty(uri) || ArtifactLinks.HasForbiddenChar(uri)) return false;
        return Uri.TryCreate(uri, UriKind.Absolute, out var u) && ArtifactLinks.IsClaudeOrigin(u);
    }
}
