// CentralQuota.cs – Kontingent für die Zentrale: je Fenster der gültigste Stand aller Statusdateien, gemerkt in
//                   central-quota.json, und der Stand eines Cockpits aus seinen Balken
// Zweck: Ein Cockpit mit Weiterleitung
//        der Statuszeile trägt das Kontingent (Fenster mit Prozent und Rücksetzzeit) in seine Statusdatei ein. Die Zentrale zeigt je Fenster den gültigsten Stand aller Dateien (Latest), merkt den live gesehenen Stand in
//        ‹cockpits-Ordner›\central-quota.json (Save), damit sie ohne laufendes Cockpit mit Weiterleitung den letzten
//        bekannten Stand mit Zeitpunkt zeigen kann (Load; „Stand Fr 11:43“).
// Stand: 2026-12-02
using System.Text.Json;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Central;

/// <summary>Kontingent für die Zentrale. Regeln im Kopf der Datei.</summary>
public static class CentralQuota
{
    /// <summary>Je Fenster der gültigste Stand unter <paramref name="all"/>; keins → null.</summary>
    public static StatusQuota? Latest(IEnumerable<CockpitStatus> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        var best = new Dictionary<string, (StatusQuotaWindow Window, DateTimeOffset At)>(StringComparer.Ordinal);
        DateTimeOffset? latestAt = null;
        foreach (var status in all)
        {
            if (status?.Quota is not { Windows.Count: > 0 } quota) continue;
            if (latestAt is null || quota.At > latestAt) latestAt = quota.At;
            foreach (var window in quota.Windows)
            {
                if (window?.Name is null) continue;
                if (!best.TryGetValue(window.Name, out var current) || Wins(window, quota.At, current.Window, current.At))
                    best[window.Name] = (window, quota.At);
            }
        }
        if (latestAt is not { } at || best.Count == 0) return null;
        var windows = best.Values.Select(static v => v.Window).ToList();
        windows.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        return new StatusQuota(windows, at);
    }

    /// <summary>Ob <paramref name="cand"/> den bisherigen Stand <paramref name="cur"/> desselben Fensters ablöst.</summary>
    private static bool Wins(StatusQuotaWindow cand, DateTimeOffset candAt, StatusQuotaWindow cur, DateTimeOffset curAt)
    {
        if (cand.ResetsAt is { } cr)
        {
            if (cur.ResetsAt is not { } rs) return true;          // Einträge ohne ResetsAt zählen nicht, sobald einer eins hat
            if (cr != rs) return cr > rs;                         // späterer Zeitraum
            if (cand.Percent != cur.Percent) return cand.Percent > cur.Percent;
            return candAt > curAt;
        }
        return cur.ResetsAt is null && candAt > curAt;
    }

    /// <summary>Das gemerkte Kontingent aus <c>‹folder›\central-quota.json</c>; fehlt oder kaputt → null.</summary>
    public static StatusQuota? Load(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (CockpitStatusStore.ReadSmallFile(Path.Combine(folder, CockpitStatusPaths.QuotaFileName)) is not { } raw) return null;
        try
        {
            var quota = JsonSerializer.Deserialize<StatusQuota>(CockpitStatusStore.WithoutBom(raw), Json.Web);
            return quota is not null && CockpitStatusStore.IsValidQuota(quota) ? quota : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException
                                      or NotSupportedException)
        {
            return null;   // kein JSON, falscher Typ, ungültiges Datum, einsames Ersatzzeichen oder ungültiges UTF-8
        }
    }

    /// <summary>Merkt <paramref name="quota"/> in <c>‹folder›\central-quota.json</c>, wenn sich der Inhalt geändert hat;
    /// Dateifehler und Übergröße schreiben nichts, ohne Ausnahme.</summary>
    public static void Save(string folder, StatusQuota quota)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(quota);
        if (!CockpitStatusStore.IsValidQuota(quota))
            throw new ArgumentException("Kontingent ohne gültige Fenster-Liste.", nameof(quota));

        var bytes = JsonSerializer.SerializeToUtf8Bytes(quota, Json.Web);
        if (bytes.Length > CockpitStatusStore.MaxBytes) return;
        var path = Path.Combine(folder, CockpitStatusPaths.QuotaFileName);
        if (CockpitStatusStore.ReadSmallFile(path) is { } old && old.AsSpan().SequenceEqual(bytes)) return;
        CockpitStatusStore.TryWriteAtomic(path, bytes);
    }

    /// <summary>Kontingent aus den Balken eines Cockpits (<see cref="UsageState.Snapshot"/>) zum Zeitpunkt
    /// <paramref name="at"/> („jetzt“, für abgelaufene Fenster); ohne Weiterleitung oder ohne gültiges Fenster →
    /// null.</summary>
    public static StatusQuota? FromUsageBars(UsageBarsDto? bars, DateTimeOffset at)
    {
        if (bars is not { Forwarding: true, Windows: { } source }) return null;
        var windows = new List<StatusQuotaWindow>();
        DateTimeOffset? newest = null;
        foreach (var window in source)
        {
            if (window?.Name is null || !double.IsFinite(window.Percent)) continue;
            if (window.ResetsAt is { } resets && resets < at) continue;   // abgelaufen
            windows.Add(new StatusQuotaWindow(window.Name, RoundPercent(window.Percent), window.ResetsAt));
            if (newest is null || window.At > newest) newest = window.At;
        }
        if (newest is not { } stamp) return null;
        windows.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        return new StatusQuota(windows, stamp);
    }

    private static int RoundPercent(double percent) =>
        (int)Math.Clamp(Math.Round(percent, MidpointRounding.AwayFromZero), int.MinValue, int.MaxValue);
}
