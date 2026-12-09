// TerminalPalette.cs – Hintergrund und Schrift, die der Host vor dem Handschlag der Seite setzt, je Farbschema des Terminals
// Zweck: Fenster und WebView2 malen bis zum ersten Bild einen Ton; ohne
//        diese Werte blitzte mit dem Schema „werkbank“ dunkel erst #0C0C0C auf und sprang dann auf #0f1a20. Die Seite liest
//        ihre Farben aus tokens.css (--term-background, --term-foreground unter data-term-scheme="werkbank"); die zwei
//        dunklen Werte stehen deshalb ein zweites Mal hier, und TerminalPaletteTests hält sie an tokens.css fest.
// Stand: 2026-11-27
namespace ClaudeCockpit.Core.Config;

/// <summary>Farben des Hosts vor dem Handschlag für das Schema „werkbank“ (Kopf der Datei); je Wert <c>#rrggbb</c>.</summary>
public static class TerminalPalette
{
    /// <summary><c>--term-background</c> dunkel im Schema „werkbank“: Grund von Fenster und WebView2.</summary>
    public const string WerkbankDarkBackground = "#0f1a20";

    /// <summary><c>--term-foreground</c> dunkel im Schema „werkbank“: Schrift des Fensters.</summary>
    public const string WerkbankDarkForeground = "#e3eef0";

    /// <summary>Hat <paramref name="scheme"/> (Wert von <c>terminal.colorScheme</c>) vor dem Handschlag einen eigenen dunklen
    /// Ton? Nur <c>werkbank</c>; alles andere gilt wie <c>windows</c>.</summary>
    public static bool HasOwnDarkBackdrop(string? scheme) => string.Equals(scheme, "werkbank", StringComparison.Ordinal);
}
