// TerminalLinkRouting.cs – wohin ein Link im Terminal führt (Artefakt-Anzeige, Browser, Vorschau, Ordner, Editor, Explorer)
// Stand: 2026-11-25
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Files;

/// <summary>Ziel eines Links aus dem Terminal.</summary>
public enum TerminalLinkTarget { None, ArtifactView, Browser, Preview, Folder, Editor, Reveal }

/// <summary>Eingabe der Weiterleitung. <see cref="IsDirectory"/> null = unbekannt (gilt als Datei);
/// <see cref="FileAction"/> ist der Wert von <c>links.fileAction</c> (<c>editor</c> oder <c>explorer</c>).</summary>
public sealed record TerminalLinkInput(LinkKind Kind, bool IsArtifactLink, bool ArtifactsInApp,
                                       bool? IsDirectory, string? Extension, string FileAction);

public static class TerminalLinkRouting
{
    /// <summary>Ziel eines Links; <see cref="LinkKind.Denied"/> → <see cref="TerminalLinkTarget.None"/>.
    /// Ein unbekannter <c>FileAction</c>-Wert gilt wie der Standard (<c>editor</c>).</summary>
    public static TerminalLinkTarget Route(TerminalLinkInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        switch (input.Kind)
        {
            case LinkKind.Browser:
                return input.IsArtifactLink && input.ArtifactsInApp ? TerminalLinkTarget.ArtifactView : TerminalLinkTarget.Browser;
            case LinkKind.File:
                if (input.IsDirectory == true) return TerminalLinkTarget.Folder;
                if (IsMarkdown(input.Extension)) return TerminalLinkTarget.Preview;
                return string.Equals(input.FileAction, "explorer", StringComparison.OrdinalIgnoreCase)
                    ? TerminalLinkTarget.Reveal : TerminalLinkTarget.Editor;
            default:
                return TerminalLinkTarget.None;
        }
    }

    /// <summary><c>.md</c> oder <c>.markdown</c>, ohne Groß-/Kleinschreibung.</summary>
    public static bool IsMarkdown(string? extension) =>
        extension is not null && (extension.Equals(".md", StringComparison.OrdinalIgnoreCase)
                                  || extension.Equals(".markdown", StringComparison.OrdinalIgnoreCase));

    /// <summary>Art eines Pfades für die Prüfung der Seite: nicht vorhanden → null, Ordner → „folder“,
    /// Markdown-Datei → „markdown“, sonst „file“.</summary>
    public static string? CheckKind(bool exists, bool isDirectory, string? extension) =>
        !exists ? null : isDirectory ? "folder" : IsMarkdown(extension) ? "markdown" : "file";
}
