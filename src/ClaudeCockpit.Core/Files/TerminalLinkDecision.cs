// TerminalLinkDecision.cs – die reine Entscheidung „wohin führt ein Link aus dem Terminal“ (Ziel und Pfad)
// Stand: 2026-11-25
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Files;

public static class TerminalLinkDecision
{
    /// <summary>Ob die Adresse eine <c>file:</c>-Adresse ist (läuft dann wie Pfadtext).</summary>
    public static bool IsFileUri(string? uri) =>
        uri is not null && uri.TrimStart().StartsWith("file:", StringComparison.OrdinalIgnoreCase);

    /// <summary>Ziel eines Web- oder Artefakt-Links: <see cref="TerminalLinkTarget.ArtifactView"/> nur für einen Artefakt-Link bei
    /// <paramref name="artifactsInApp"/>, sonst <see cref="TerminalLinkTarget.Browser"/>; gesperrt → <see cref="TerminalLinkTarget.None"/>.</summary>
    public static TerminalLinkTarget ForWeb(string uri, bool artifactsInApp)
    {
        var action = UrlPolicy.Classify(uri);
        if (action.Kind != LinkKind.Browser) return TerminalLinkTarget.None;
        return TerminalLinkRouting.Route(new TerminalLinkInput(LinkKind.Browser, ArtifactLinks.TryNormalize(uri, out _),
            artifactsInApp, null, null, "editor"));
    }

    /// <summary>Ziel eines Pfades mit geprüfter Art (<paramref name="kind"/>: <c>markdown</c>, <c>file</c>, <c>folder</c>, null =
    /// nicht vorhanden → None). Markdown ohne <paramref name="previewAllowed"/> gilt als andere Datei.</summary>
    public static TerminalLinkTarget ForFile(string? kind, string path, bool previewAllowed, string fileAction)
    {
        if (kind is null) return TerminalLinkTarget.None;
        var extension = System.IO.Path.GetExtension(path);
        if (kind == "markdown" && !previewAllowed) extension = null;   // Vorschau lehnt ab: wie andere Datei
        return TerminalLinkRouting.Route(new TerminalLinkInput(LinkKind.File, false, false, kind == "folder", extension, fileAction));
    }

    /// <summary>Art für die Prüfung der Seite: eine Markdown-Datei, die die Vorschau nicht zulässt, meldet <c>file</c>.</summary>
    public static string? CheckedKind(string? kind, bool previewAllowed) => kind == "markdown" && !previewAllowed ? "file" : kind;
}
