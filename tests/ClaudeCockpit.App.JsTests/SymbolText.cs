// SymbolText.cs – die Zeichen der Oberfläche, die Tests nicht vergleichen dürfen, und „Wörter ohne Zeichen“
// Stand: 2026-11-26
using System.Text;

namespace ClaudeCockpit.App.JsTests;

internal static class SymbolText
{
    /// <summary>Zeichen, mit denen kein Test mehr vergleichen darf.</summary>
    public static IReadOnlyList<int> Guarded { get; } = "✻◆∙✓✗■⧉⏱🗄◈⇱⇤🎤▸▾▲▼ℹ⚠⬇⬅➡⛔⏹💬🔧📄📎✉✎⧗⌛⏳⏸▶↪◀"
        .EnumerateRunes().Select(r => r.Value).ToArray();

    private static readonly int[] Extra =
    [
        0x25CB, 0x25D0, 0x2715, 0xFF0B, 0x2398, 0x21BB, 0x2387, 0x2197, 0x22EF, 0x25CF, 0x270F, 0xFE0F,
    ];

    /// <summary>Zeichen, die <see cref="PlainWords"/> entfernt (ohne den Bereich der Symbolschrift).</summary>
    public static IReadOnlyList<int> Strip { get; } = [.. Guarded, .. Extra];

    public const int PrivateUseFirst = 0xE000;
    public const int PrivateUseLast = 0xF8FF;

    private static readonly HashSet<int> StripSet = [.. Strip];

    public static bool IsStripped(int codePoint) =>
        StripSet.Contains(codePoint) || (codePoint >= PrivateUseFirst && codePoint <= PrivateUseLast);

    /// <summary>Entfernt die Zeichen aus <see cref="Strip"/> und den Bereich der Symbolschrift, faltet Leerraum, trimmt.</summary>
    public static string PlainWords(string text)
    {
        var sb = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
            if (!IsStripped(rune.Value)) sb.Append(rune.ToString());
        var parts = sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts);
    }
}
