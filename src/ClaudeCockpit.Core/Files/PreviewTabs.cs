// PreviewTabs.cs – Tabelle der offenen Vorschau-Reiter des Hosts: Eintrag mit Generation je Reiter, höchstens zwölf
//                  Einträge, Bildbudget je Reiter
// Stand: 2026-11-08
using System.Diagnostics.CodeAnalysis;

namespace ClaudeCockpit.Core.Files;

/// <summary>Ergebnis von <see cref="PreviewTabs{T}.Open"/>: neuer Eintrag mit seiner Generation; der ersetzte Eintrag
/// desselben Reiters bzw. der verdrängte älteste (mit seiner Kennung) oder null.</summary>
public sealed record PreviewTabOpened<T>(long Generation, T Entry, T? Replaced, T? Evicted, string? EvictedTab) where T : class;

/// <summary>Antwort des Bildbudgets: passt (bzw. angerechnet), passt nicht mehr, Eintrag nicht mehr aktuell.</summary>
public enum ImageCharge
{
    Ok,
    OverBudget,
    Closed,
}

/// <summary>Grenzen der Vorschau-Reiter des Hosts.</summary>
public static class PreviewTabs
{
    /// <summary>Höchstens so viele Einträge.</summary>
    public const int MaxTabs = 12;

    /// <summary>Höchstens so viele Bytes Bilddaten je Reiter.</summary>
    public const long ImageBudgetBytes = 20L * 1024 * 1024;
}

/// <summary>Offene Vorschau-Reiter (Kopf); nicht thread-sicher.</summary>
/// <typeparam name="T">Eintrag der App (Pfad, Senke, Abbruch, Stand der Beobachtung).</typeparam>
public sealed class PreviewTabs<T> where T : class
{
    private sealed class Slot(long generation, T entry)
    {
        public long Generation { get; } = generation;
        public T Entry { get; } = entry;
        public long ImageBytes { get; set; }
    }

    private readonly Dictionary<string, Slot> _slots = new(StringComparer.Ordinal);
    private long _generation;

    /// <summary>Zahl der offenen Einträge.</summary>
    public int Count => _slots.Count;

    /// <summary>
    /// Reiter <paramref name="tab"/> neu belegen: neue Generation, <paramref name="create"/> baut den Eintrag damit; ein
    /// vorhandener Eintrag des Reiters fällt weg (Replaced), sonst bei <see cref="PreviewTabs.MaxTabs"/> Einträgen der
    /// älteste (Evicted). Die App bricht beide ab.
    /// </summary>
    public PreviewTabOpened<T> Open(string tab, Func<long, T> create)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(create);
        var generation = ++_generation;
        var entry = create(generation) ?? throw new ArgumentNullException(nameof(create), "Eintrag ist null.");

        T? replaced = null, evicted = null;
        string? evictedTab = null;
        if (_slots.Remove(tab, out var old))
        {
            replaced = old.Entry;
        }
        else if (_slots.Count >= PreviewTabs.MaxTabs)
        {
            var oldest = _slots.MinBy(s => s.Value.Generation);
            _slots.Remove(oldest.Key);
            (evicted, evictedTab) = (oldest.Value.Entry, oldest.Key);
        }
        _slots[tab] = new Slot(generation, entry);
        return new PreviewTabOpened<T>(generation, entry, replaced, evicted, evictedTab);
    }

    /// <summary>Eintrag des Reiters entfernen; der entfernte oder null.</summary>
    public T? Close(string tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return _slots.Remove(tab, out var slot) ? slot.Entry : null;
    }

    /// <summary>Alle Einträge entfernen (in der Reihenfolge des Öffnens). <paramref name="keep"/> nimmt Reiter aus: <c>keep(tab)</c> true → der Eintrag bleibt
    /// mit Generation und Bildbudget und fehlt in der Rückgabe; null = keine Ausnahme.</summary>
    public IReadOnlyList<T> CloseAll(Func<string, bool>? keep = null)
    {
        var closed = _slots.Where(s => keep is null || !keep(s.Key)).OrderBy(s => s.Value.Generation).ToList();
        foreach (var s in closed) _slots.Remove(s.Key);
        return [.. closed.Select(s => s.Value.Entry)];
    }

    /// <summary>Hat der Reiter noch den Eintrag dieser Generation? Nur dann darf die App senden.</summary>
    public bool IsCurrent(string tab, long generation)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return _slots.TryGetValue(tab, out var slot) && slot.Generation == generation;
    }

    /// <summary>Eintrag und Generation des Reiters, wenn er offen ist.</summary>
    public bool TryFind(string tab, out long generation, [NotNullWhen(true)] out T? entry)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (_slots.TryGetValue(tab, out var slot))
        {
            (generation, entry) = (slot.Generation, slot.Entry);
            return true;
        }
        (generation, entry) = (0, null);
        return false;
    }

    /// <summary>Alle Einträge als Kopie, in der Reihenfolge des Öffnens (aufsteigende Generation).</summary>
    public IReadOnlyList<T> Entries() => [.. _slots.Values.OrderBy(s => s.Generation).Select(s => s.Entry)];

    /// <summary>Passt ein Bild von <paramref name="bytes"/> noch ins Budget des Eintrags? Rechnet nichts an.</summary>
    public ImageCharge CheckImage(string tab, long generation, long bytes) => Charge(tab, generation, bytes, commit: false);

    /// <summary>Bild von <paramref name="bytes"/> anrechnen, wenn es passt (Ok); sonst nichts angerechnet.</summary>
    public ImageCharge ChargeImage(string tab, long generation, long bytes) => Charge(tab, generation, bytes, commit: true);

    /// <summary>Budget des Eintrags neu beginnen (neuer Stand des Dokuments gesendet); false, wenn er nicht aktuell ist.</summary>
    public bool ResetImages(string tab, long generation)
    {
        if (Current(tab, generation) is not { } slot) return false;
        slot.ImageBytes = 0;
        return true;
    }

    private ImageCharge Charge(string tab, long generation, long bytes, bool commit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (Current(tab, generation) is not { } slot) return ImageCharge.Closed;
        if (bytes > PreviewTabs.ImageBudgetBytes - slot.ImageBytes) return ImageCharge.OverBudget;
        if (commit) slot.ImageBytes += bytes;
        return ImageCharge.Ok;
    }

    private Slot? Current(string tab, long generation)
    {
        ArgumentNullException.ThrowIfNull(tab);
        return _slots.TryGetValue(tab, out var slot) && slot.Generation == generation ? slot : null;
    }
}
