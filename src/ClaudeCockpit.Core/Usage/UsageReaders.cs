// UsageReaders.cs – welche Seiten den Bericht des Reiters „Nutzung“ gerade lesen, und die Übergabe beim Ab- und Andocken
// Stand: 2026-11-10
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.Core.Usage;

/// <summary>Folge einer Änderung der lesenden Seiten (<see cref="UsageReaders"/>).</summary>
public enum UsageReadChange
{
    /// <summary>Das Lesen bleibt, wie es war.</summary>
    None,

    /// <summary>Die erste Seite ist offen: ab jetzt lesen.</summary>
    Started,

    /// <summary>Die letzte Seite ist zu: aufhören zu lesen (die Stelle bleibt).</summary>
    Stopped,
}

public sealed class UsageReaders
{
    /// <summary>Hauptseite (index.html).</summary>
    public const string MainPage = "main";

    /// <summary>Seite des abgedockten Fensters (usage.html).</summary>
    public const string WindowPage = "window";

    // Seite → Senke; null = offen, aber noch ohne Seite (nach Transfer bis zum Handschlag).
    private readonly Dictionary<string, IBridgeSink?> _pages = new(StringComparer.Ordinal);

    /// <summary>Zahl der offenen Seiten.</summary>
    public int Count => _pages.Count;

    /// <summary>Ob <paramref name="page"/> den Reiter offen hat.</summary>
    public bool IsOpen(string page) => _pages.ContainsKey(page);

    /// <summary>Senken der offenen Seiten (ohne die, die noch keine haben).</summary>
    public IReadOnlyList<IBridgeSink> Sinks => [.. _pages.Values.OfType<IBridgeSink>()];

    /// <summary>Seite offen; eine schon offene ersetzt nur ihre Senke.</summary>
    public UsageReadChange Open(string page, IBridgeSink sink)
    {
        ArgumentException.ThrowIfNullOrEmpty(page);
        ArgumentNullException.ThrowIfNull(sink);
        var first = _pages.Count == 0;
        _pages[page] = sink;
        return first ? UsageReadChange.Started : UsageReadChange.None;
    }

    /// <summary>Seite zu; war sie die letzte, endet das Lesen.</summary>
    public UsageReadChange Close(string page)
    {
        ArgumentException.ThrowIfNullOrEmpty(page);
        return _pages.Remove(page) && _pages.Count == 0 ? UsageReadChange.Stopped : UsageReadChange.None;
    }

    /// <summary>Zustand „offen“ lückenlos von <paramref name="from"/> an <paramref name="to"/> (Kopf, „Regeln“).</summary>
    public UsageReadChange Transfer(string from, string to, IBridgeSink? sink = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(from);
        ArgumentException.ThrowIfNullOrEmpty(to);
        var first = _pages.Count == 0;
        if (!_pages.TryGetValue(to, out var current) || current is null)
            _pages[to] = sink;
        if (!string.Equals(from, to, StringComparison.Ordinal))
            _pages.Remove(from);
        return first ? UsageReadChange.Started : UsageReadChange.None;
    }

    /// <summary>Alle Seiten zu, ohne Meldung (Beenden).</summary>
    public void Clear() => _pages.Clear();
}
