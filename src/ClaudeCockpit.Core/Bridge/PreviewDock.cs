// PreviewDock.cs – Zustand einer Vorschau-Ansicht und Eintrag eines abgedockten Vorschau-Reiters
// Zweck: Beim Ab- und Andocken wandert die Ansicht eines Reiters mit –
//        welche Ansicht („Vorschau“ oder „Änderungen“), die Quelle des Diffs, die Lesestelle (Zeile und Pixel, Bildlauf,
//        Sprungmarke), das Ende des Logs und die offene Suche. PreviewViewState.Default ist die Ansicht eines frisch
//        geöffneten Reiters; jedes fehlende oder ungültige Feld einer Nachricht fällt auf den Wert von Default (der Parser
//        liest es in WebMessageParser.ReadViewState; die Feldnamen der Serialisierung sind die der Eigenschaften in
//        camelCase, in dieser Reihenfolge, auch für null).
//        PreviewWindowEntry = ein abgedockter Reiter: Kennung, Pfad der Datei, Art
//        (doc, text, program, unknown oder null) und Ansicht. Keine WebMessage.
// Stand: 2026-11-08
namespace ClaudeCockpit.Core.Bridge;

/// <summary>Ansicht eines Vorschau-Reiters. <c>View</c> <c>preview</c>/<c>changes</c>; <c>DiffSource</c>
/// <c>session</c>/<c>head</c>; <c>Line</c> = oberste sichtbare Zeile der Text-Ansicht (1–10 000 000 oder null);
/// <c>Offset</c> = Pixel innerhalb dieser Zeile (0–100 000); <c>Top</c> = Bildlauf in Pixeln (0–10 000 000 oder null);
/// <c>Left</c> = waagerechter Bildlauf (0–10 000 000); <c>End</c> = Log am Ende; <c>Anchor</c> = Sprungmarke (Markdown,
/// 1–200 Zeichen ohne Steuerzeichen oder null); <c>Query</c> = Suchbegriff der offenen Suche (1–200 Zeichen oder null).</summary>
public sealed record PreviewViewState(string View, string DiffSource, int? Line, int Offset, int? Top, int Left, bool End,
                                      string? Anchor, string? Query)
{
    /// <summary>Ansicht eines frisch geöffneten Reiters: Vorschau, Quelle „In der Sitzung“, oben, ohne Suche.</summary>
    public static PreviewViewState Default { get; } = new("preview", "session", null, 0, null, 0, false, null, null);
}

/// <summary>Ein abgedockter Vorschau-Reiter: <c>Tab</c> = Kennung der Hauptseite (<c>p‹n›</c>), <c>Path</c> = Datei,
/// <c>Kind</c> = <c>doc</c>/<c>text</c>/<c>program</c>/<c>unknown</c> oder null, <c>State</c> = Ansicht.</summary>
public sealed record PreviewWindowEntry(string Tab, string Path, string? Kind, PreviewViewState State);
