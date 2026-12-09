// CtrlKeyTable.cs – Strg-Tabelle des aktiven Tastaturlayouts für die Nachricht keymap
// Zweck: reiner Teil von KeyboardLayoutTable: Für jeden Vk 0x08–0xFE fragt
//        Build die Abfragefunktion zweimal, mit Strg und mit Strg+Umschalt. Die App ruft darin ToUnicodeEx auf
//        (wFlags = 4, Scan-Code aus MapVirtualKeyEx); hier steht nur, was aus dem Ergebnis wird.
// Stand: 2026-10-20
namespace ClaudeCockpit.Core.Terminal;

/// <summary>Strg-Tabellen für <c>HostMessages.Keymap</c>: Vk → Uc, nur Einträge ≠ 0.</summary>
public sealed record CtrlKeyTables(IReadOnlyDictionary<int, int> Ctrl, IReadOnlyDictionary<int, int> CtrlShift);

public static class CtrlKeyTable
{
    /// <summary>Erster abgefragter Virtual-Key (VK_BACK).</summary>
    public const int FirstVk = 0x08;

    /// <summary>Letzter abgefragter Virtual-Key (VK_OEM_CLEAR).</summary>
    public const int LastVk = 0xFE;

    /// <summary>
    /// Baut beide Tabellen. <paramref name="toUnicode"/> bekommt Vk und „Umschalt gedrückt“ (Strg ist immer
    /// gedrückt) und liefert Rückgabewert und erste Einheit des Puffers von <c>ToUnicodeEx</c>.
    /// </summary>
    public static CtrlKeyTables Build(Func<int, bool, (int Result, char Unit)> toUnicode)
    {
        ArgumentNullException.ThrowIfNull(toUnicode);
        var ctrl = new Dictionary<int, int>();
        var ctrlShift = new Dictionary<int, int>();
        for (var vk = FirstVk; vk <= LastVk; vk++)
        {
            Add(ctrl, vk, toUnicode(vk, false));
            Add(ctrlShift, vk, toUnicode(vk, true));
        }
        return new CtrlKeyTables(ctrl, ctrlShift);
    }

    private static void Add(Dictionary<int, int> table, int vk, (int Result, char Unit) value)
    {
        if (value.Result == 1 && value.Unit != '\0')
            table[vk] = value.Unit;
    }
}
