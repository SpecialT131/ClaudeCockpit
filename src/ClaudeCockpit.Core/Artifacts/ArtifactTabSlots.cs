// ArtifactTabSlots.cs – Steuerelemente der Reiter im Fenster der Zentrale, je Schlüssel höchstens eines, mit Kennung je Host
// Zweck: Ereignisse eines Steuerelements (geladen, Fehler, F6,
//        Ende des Einrichtens) gelten nur, solange es noch das Steuerelement seines Schlüssels ist – verglichen wird die Instanz,
//        nicht der Schlüssel. So ändert ein spätes Ereignis eines freigegebenen Steuerelements nichts, auch wenn derselbe
//        Schlüssel inzwischen ein neues hat. Generisch und ohne Fenster (die App setzt ihren Typ ein); nur ein Thread.
// Stand: 2026-11-25
namespace ClaudeCockpit.Core.Artifacts;

public sealed class ArtifactTabSlots<T> where T : class
{
    private readonly Dictionary<string, T> _slots = new(StringComparer.Ordinal);

    /// <summary>Zahl der Steuerelemente.</summary>
    public int Count => _slots.Count;

    /// <summary>Schnappschuss aller Paare (Entfernen während des Durchlaufs geht).</summary>
    public IReadOnlyList<KeyValuePair<string, T>> All => [.. _slots];

    /// <summary>Das Steuerelement des Schlüssels, sonst null.</summary>
    public T? Get(string key) => _slots.TryGetValue(key, out var slot) ? slot : null;

    /// <summary>Neues Steuerelement für einen freien Schlüssel.</summary>
    /// <exception cref="InvalidOperationException">wenn der Schlüssel schon ein Steuerelement hat.</exception>
    public void Add(string key, T slot)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(slot);
        if (!_slots.TryAdd(key, slot))
            throw new InvalidOperationException("Der Reiter hat schon ein Steuerelement.");
    }

    /// <summary>Ob <paramref name="slot"/> noch das Steuerelement von <paramref name="key"/> ist (Instanz).</summary>
    public bool IsCurrent(string key, T slot) => _slots.TryGetValue(key, out var current) && ReferenceEquals(current, slot);

    /// <summary>Schlüssel, dessen aktuelles Steuerelement <paramref name="slot"/> ist; null nach dem Freigeben.</summary>
    public string? KeyOf(T slot)
    {
        foreach (var (key, current) in _slots)
        {
            if (ReferenceEquals(current, slot)) return key;
        }
        return null;
    }

    /// <summary>Nimmt das Steuerelement des Schlüssels heraus und gibt es zurück (null ohne).</summary>
    public T? Remove(string key) => _slots.Remove(key, out var slot) ? slot : null;

    /// <summary>Nimmt alle heraus und gibt sie zurück.</summary>
    public IReadOnlyList<T> RemoveAll()
    {
        var all = _slots.Values.ToList();
        _slots.Clear();
        return all;
    }
}
