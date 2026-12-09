// PreviewWindowRegistry.cs – Register der abgedockten Vorschau-Reiter (ein Eintrag je Vorschaufenster)
// Zweck: Der Host merkt, welche Reiter in einem eigenen Fenster leben: Kennung
//        (bleibt beim Ab- und Andocken), Pfad, Art und Ansichtszustand. Er meldet die Liste der Hauptseite
//        (preview-windows), damit sie nach einem Neuladen weiterzählt und eine Datei, die schon in einem Fenster liegt,
//        nicht noch einmal öffnet (Pfadvergleich wie pathKey in file-kinds.js).
// Stand: 2026-11-08
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Files;

public sealed class PreviewWindowRegistry
{
    /// <summary>Höchstens so viele Vorschaufenster (wie <see cref="PreviewTabs.MaxTabs"/>).</summary>
    public const int MaxWindows = PreviewTabs.MaxTabs;

    private readonly List<PreviewWindowEntry> _entries = [];

    /// <summary>Zahl der abgedockten Reiter.</summary>
    public int Count => _entries.Count;

    /// <summary>Die Einträge in der Reihenfolge des Abdockens (Kopie).</summary>
    public IReadOnlyList<PreviewWindowEntry> Entries => [.. _entries];

    /// <summary>Ist der Reiter abgedockt? (Vergleich ordinal.)</summary>
    public bool Contains(string tab) => Get(tab) is not null;

    /// <summary>Eintrag des Reiters oder null.</summary>
    public PreviewWindowEntry? Get(string tab) =>
        _entries.FirstOrDefault(e => string.Equals(e.Tab, tab, StringComparison.Ordinal));

    /// <summary>Eintrag aufnehmen; false bei leerem oder nur aus Leerraum bestehendem Pfad, bekannter Kennung, bekanntem Pfadschlüssel oder schon
    /// <see cref="MaxWindows"/> Einträgen.</summary>
    public bool TryAdd(PreviewWindowEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.Path)) return false;
        if (_entries.Count >= MaxWindows || Contains(entry.Tab) || FindByPath(entry.Path) is not null) return false;
        _entries.Add(entry);
        return true;
    }

    /// <summary>Eintrag des Reiters entfernen; der entfernte oder null.</summary>
    public PreviewWindowEntry? Remove(string tab)
    {
        var entry = Get(tab);
        if (entry is not null) _entries.Remove(entry);
        return entry;
    }

    /// <summary>Kennung des Reiters, dessen Pfadschlüssel (<see cref="PathKey"/>) dem von <paramref name="path"/> gleicht;
    /// null ohne Treffer oder ohne Pfad.</summary>
    public string? FindByPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var key = PathKey(path);
        return _entries.FirstOrDefault(e => PathKey(e.Path) == key)?.Tab;
    }

    /// <summary>Schlüssel für Pfadvergleiche wie <c>pathKey</c> in <c>file-kinds.js</c>: <c>/</c> → <c>\</c>, klein
    /// (invariant).</summary>
    public static string PathKey(string path) => (path ?? "").Replace('/', '\\').ToLowerInvariant();
}
