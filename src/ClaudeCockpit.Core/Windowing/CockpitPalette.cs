// CockpitPalette.cs – Farben des Sitzungs-Cockpits, die der Host selbst setzt: Fensterhintergrund vor dem Handschlag und
//                     das Abzeichen in der Taskleiste
// Stand: 2026-11-26
namespace ClaudeCockpit.Core.Windowing;

/// <summary>Ein Farbsatz des Cockpits (Kopf von <see cref="CockpitPalette"/>); je Wert <c>#rrggbb</c>.</summary>
/// <param name="Bg"><c>--wb-bg</c>: Grund des Fensters vor dem Handschlag.</param>
/// <param name="Text"><c>--wb-text</c>: Schrift des Fensters vor dem Handschlag.</param>
/// <param name="Badge"><c>--wb-badge</c>: Füllung des Abzeichens.</param>
/// <param name="OnBadge"><c>--wb-on-badge</c>: Zahl auf dem Abzeichen.</param>
/// <param name="BadgeLine"><c>--wb-badge-line</c>: Rand des Abzeichens.</param>
public sealed record CockpitPaletteSet(string Bg, string Text, string Badge, string OnBadge, string BadgeLine)
{
    /// <summary>Die Werte unter ihren Namen in tokens.css (mit „--“), in fester Reihenfolge.</summary>
    public IReadOnlyDictionary<string, string> Tokens() => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["--wb-bg"] = Bg,
        ["--wb-text"] = Text,
        ["--wb-badge"] = Badge,
        ["--wb-on-badge"] = OnBadge,
        ["--wb-badge-line"] = BadgeLine,
    };
}

/// <summary>Farben des Cockpits für den Host (Kopf der Datei).</summary>
public static class CockpitPalette
{
    /// <summary>Dunkles Farbschema.</summary>
    public static CockpitPaletteSet Dark { get; } = new(Bg: "#0a1013", Text: "#eaf3f4", Badge: "#f4c34f", OnBadge: "#241a00", BadgeLine: "#f4c34f");

    /// <summary>Helles Farbschema.</summary>
    public static CockpitPaletteSet Light { get; } = new(Bg: "#d3dfe2", Text: "#0f262c", Badge: "#f4c34f", OnBadge: "#2a1d00", BadgeLine: "#b08300");

    /// <summary>Der Farbsatz zum Farbschema (<paramref name="dark"/> nach <c>CockpitTheme.IsDark</c>).</summary>
    public static CockpitPaletteSet For(bool dark) => dark ? Dark : Light;
}
