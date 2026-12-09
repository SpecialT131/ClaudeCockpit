// CentralPalette.cs – Farben der Zentrale, die der Host selbst setzt: Fensterhintergrund vor dem Handschlag und die
//                     Ersatzanzeige ohne WebView2 (WPF)
// Stand: 2026-12-07
using System.Globalization;

namespace ClaudeCockpit.Core.Central;

/// <summary>Ein Farbsatz der Zentrale (Kopf von <see cref="CentralPalette"/>); je Wert <c>#rrggbb</c>.</summary>
/// <param name="Bg"><c>--wb-bg</c>: Grund des Fensters (vor dem Handschlag) und der Ersatzanzeige.</param>
/// <param name="Panel"><c>--wb-panel</c>: Karte der Ersatzanzeige.</param>
/// <param name="PanelLine"><c>--wb-panel-line</c>: Rand der Karte.</param>
/// <param name="Text"><c>--wb-text</c>: Text, Überschrift.</param>
/// <param name="Text2"><c>--wb-text-2</c>: zweiter Text, der Satz der Ersatzanzeige.</param>
/// <param name="Accent"><c>--wb-accent</c>: Füllung des Hauptknopfs.</param>
/// <param name="AccentHover"><c>--wb-accent-hover</c>: Hauptknopf überfahren.</param>
/// <param name="OnAccent"><c>--wb-on-accent</c>: Schrift auf dem Akzent.</param>
/// <param name="Focus"><c>--wb-focus</c>: Fokusring.</param>
public sealed record CentralPaletteSet(string Bg, string Panel, string PanelLine, string Text, string Text2, string Accent,
    string AccentHover, string OnAccent, string Focus)
{
    /// <summary>Die Werte unter ihren Namen in tokens.css (mit „--“), in fester Reihenfolge.</summary>
    public IReadOnlyDictionary<string, string> Tokens() => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["--wb-bg"] = Bg,
        ["--wb-panel"] = Panel,
        ["--wb-panel-line"] = PanelLine,
        ["--wb-text"] = Text,
        ["--wb-text-2"] = Text2,
        ["--wb-accent"] = Accent,
        ["--wb-accent-hover"] = AccentHover,
        ["--wb-on-accent"] = OnAccent,
        ["--wb-focus"] = Focus,
    };
}

/// <summary>Farben der Zentrale für den Host (Kopf der Datei).</summary>
public static class CentralPalette
{
    /// <summary>Dunkles Farbschema.</summary>
    public static CentralPaletteSet Dark { get; } = new(
        Bg: "#0a1013", Panel: "#15212a", PanelLine: "#22343d", Text: "#eaf3f4", Text2: "#c0d3d7", Accent: "#3fd2c7",
        AccentHover: "#6addd5", OnAccent: "#04201e", Focus: "#ffffff");

    /// <summary>Helles Farbschema.</summary>
    public static CentralPaletteSet Light { get; } = new(
        Bg: "#d3dfe2", Panel: "#ffffff", PanelLine: "#bfd0d5", Text: "#0f262c", Text2: "#2f4c55", Accent: "#00747a",
        AccentHover: "#005f64", OnAccent: "#ffffff", Focus: "#0f262c");

    /// <summary>Der Farbsatz zum Farbschema (<paramref name="dark"/> nach <c>CockpitTheme.IsDark</c>).</summary>
    public static CentralPaletteSet For(bool dark) => dark ? Dark : Light;

    /// <summary>Rot, Grün und Blau aus <c>#rrggbb</c>; jede andere Form → <see cref="FormatException"/>.</summary>
    public static (byte R, byte G, byte B) Rgb(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        if (hex.Length != 7 || hex[0] != '#'
            || !byte.TryParse(hex.AsSpan(1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var r)
            || !byte.TryParse(hex.AsSpan(3, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var g)
            || !byte.TryParse(hex.AsSpan(5, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var b))
            throw new FormatException("Keine Farbe der Form #rrggbb."); // de: Programmierfehler
        return (r, g, b);
    }
}
