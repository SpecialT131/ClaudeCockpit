// AutoOpenGate.cs – Auswahl der Anfragen für editor.openOnEdit: Einstellung und höchstens einmal je Pfad in 5 s
// Stand: 2026-10-25
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Editors;

public sealed class AutoOpenGate
{
    /// <summary>Höchstens ein Öffnen je Pfad in diesem Abstand.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private readonly Dictionary<string, DateTimeOffset> _opened = new(SessionPaths.PathComparer);

    /// <summary>Die Anfragen, die der Editor jetzt öffnen soll, in der Reihenfolge von <paramref name="requests"/> (älteste
    /// zuerst); merkt sie mit <paramref name="now"/>.</summary>
    public IReadOnlyList<AutoOpenRequest> Filter(IReadOnlyList<AutoOpenRequest> requests, string mode, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(mode);

        foreach (var path in _opened.Where(e => !IsBlocked(e.Value, now)).Select(e => e.Key).ToList())
            _opened.Remove(path);

        Func<AutoOpenRequest, bool>? wanted = mode switch
        {
            "main" => r => r.MainSession,
            "all" => _ => true,
            _ => null,
        };
        if (wanted is null || requests.Count == 0) return [];

        // Je Pfad die erste Stelle, die Werte der letzten Anfrage.
        var order = new List<string>();
        var latest = new Dictionary<string, AutoOpenRequest>(SessionPaths.PathComparer);
        foreach (var request in requests)
        {
            if (request is null || !wanted(request)) continue;
            if (!latest.ContainsKey(request.Path)) order.Add(request.Path);
            latest[request.Path] = request;
        }

        var result = new List<AutoOpenRequest>(order.Count);
        foreach (var path in order)
        {
            if (_opened.TryGetValue(path, out var at) && IsBlocked(at, now)) continue;
            _opened[path] = now;
            result.Add(latest[path]);
        }
        return result;
    }

    /// <summary>Gesperrt, solange seit <paramref name="openedAt"/> weniger als <see cref="Interval"/> vergangen ist; eine Zeit
    /// in der Zukunft (zurückgestellte Uhr) sperrt nicht.</summary>
    private static bool IsBlocked(DateTimeOffset openedAt, DateTimeOffset now)
    {
        var elapsed = now - openedAt;
        return elapsed >= TimeSpan.Zero && elapsed < Interval;
    }
}
