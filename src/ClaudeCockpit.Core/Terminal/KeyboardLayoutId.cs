// KeyboardLayoutId.cs – Kennung des Tastaturlayouts (KLID, z. B. „00000407“) aus einem HKL, für das Feld layout der
//                       Nachricht keymap und ihre Protokollzeile
// Stand: 2026-10-21
using System.Globalization;

namespace ClaudeCockpit.Core.Terminal;

public static class KeyboardLayoutId
{
    private const int KlidLength = 8;
    private const int MaxLayoutId = 0xFFF;

    /// <summary>
    /// KLID zu <paramref name="hkl"/>. <paramref name="klidForLayoutId"/> liefert zur „Layout Id“ einer Variante den
    /// KLID (oder null) und wird nur für Varianten (0xFYYYXXXX) gefragt.
    /// </summary>
    public static string FromHkl(long hkl, Func<int, string?> klidForLayoutId)
    {
        ArgumentNullException.ThrowIfNull(klidForLayoutId);
        var language = (int)(hkl & 0xFFFF);
        var device = (int)((hkl >> 16) & 0xFFFF);
        switch (device & 0xF000)
        {
            case 0xF000:
                if (klidForLayoutId(device & MaxLayoutId) is { } klid && IsKlid(klid))
                    return klid.ToUpperInvariant();
                break;
            case 0xE000:
                return Hex8(hkl & 0xFFFFFFFF);
            default:
                if (device is > 0 and < 0xA000)
                    return Hex8(device);
                break;
        }
        return Hex8(language);
    }

    /// <summary>
    /// Name für keymap: Ergebnis von <paramref name="name"/>; wirft die Bestimmung, die Sprache des HKL als 8 Hexziffern. <paramref name="failed"/>
    /// bekommt die Ausnahme (Protokollhinweis); wirft auch das, bleibt es still beim Rückfall.
    /// </summary>
    public static string NameOrLanguage(long hkl, Func<string> name, Action<Exception>? failed = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        try
        {
            return name();
        }
        catch (Exception ex)
        {
            try
            {
                failed?.Invoke(ex);
            }
            catch (Exception)
            {
                // Bewusst still: Auch ein Fehler beim Melden darf die Tabelle nicht aufhalten.
            }
            return Hex8(hkl & 0xFFFF);
        }
    }

    /// <summary>
    /// Tabelle „Layout Id“ → KLID aus den Unterschlüsseln von Keyboard Layouts (Name, Wert „Layout Id“ oder null).
    /// Übernommen werden nur gültige KLID mit einer Hexzahl 0x001–0xFFF; bei doppelter Layout Id gewinnt die erste.
    /// </summary>
    public static IReadOnlyDictionary<int, string> VariantMap(IEnumerable<(string Klid, string? LayoutId)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var map = new Dictionary<int, string>();
        foreach (var (klid, layoutId) in entries)
        {
            if (!IsKlid(klid) || layoutId is null)
                continue;
            if (!int.TryParse(layoutId.Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var id))
                continue;
            if (id is > 0 and <= MaxLayoutId)
                map.TryAdd(id, klid.ToUpperInvariant());
        }
        return map;
    }

    private static bool IsKlid(string value) => value.Length == KlidLength && value.All(char.IsAsciiHexDigit);

    private static string Hex8(long value) => value.ToString("X8", CultureInfo.InvariantCulture);
}
