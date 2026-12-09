// StatsRefreshRequest.cs – Bitte des Servers an die Zentrale, nachzuzählen
// Zweck: Ordner ‹stats›\requests\, Datei ‹UTC-Ticks›-‹Guid N›.json, Inhalt {"version":1,"at":"‹ISO 8601 UTC›"}. Write legt sie
//        über eine .tmp an (der Beobachter sieht nie eine halbe Datei). TakeAll holt und löscht alle: mehr als 50 Dateien → die
//        ältesten darüber werden ohne Lesen gelöscht; größer als 4 KiB, unlesbar oder älter als 2 min → gelöscht, nicht geliefert.
//        Withdraw zieht eine Bitte zurück (false, wenn sie schon weg ist). TakeAll, Withdraw und Clear werfen bei Dateifehlern nie.
// Stand: 2026-12-02
using System.Globalization;
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Stats;

public static class StatsRefreshRequest
{
    public const int MaxBytes = 4096, MaxFiles = 50;
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);

    /// <summary>Legt die Bitte an und liefert den Pfad (für <see cref="Withdraw"/>). Wirft bei Dateifehlern.</summary>
    public static string Write(string folder, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        Directory.CreateDirectory(folder);
        var utc = at.UtcDateTime;
        var name = utc.Ticks.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
        var path = Path.Combine(folder, name + ".json");
        var tmp = Path.Combine(folder, name + ".tmp");
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteNumber("version", 1);
            w.WriteString("at", utc);
            w.WriteEndObject();
        }
        try
        {
            File.WriteAllBytes(tmp, buffer.ToArray());
            File.Move(tmp, path);
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            try { File.Delete(tmp); } catch (Exception d) when (AutoTaskStore.IsFileError(d)) { }
            throw;
        }
        return path;
    }

    /// <summary>Holt und löscht alle Bitten; liefert die Zeitpunkte der gültigen, älteste zuerst. Wirft nie.</summary>
    public static IReadOnlyList<DateTimeOffset> TakeAll(string folder, DateTimeOffset now)
    {
        var result = new List<DateTimeOffset>();
        string[] files;
        try
        {
            if (!Directory.Exists(folder)) return result;
            files = Directory.GetFiles(folder, "*.json");
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            return result;
        }
        // älteste zuerst: die Ticks stehen im Namen; ohne gültigen Namen zählt die Datei als älteste
        var ordered = files.OrderBy(NameTicks).ThenBy(f => f, StringComparer.Ordinal).ToList();
        var excess = Math.Max(ordered.Count - MaxFiles, 0);
        for (var i = 0; i < ordered.Count; i++)
        {
            var path = ordered[i];
            if (i < excess) { Delete(path); continue; }
            var at = ReadAt(path);
            Delete(path);
            if (at is { } t && now - t <= MaxAge) result.Add(t);
        }
        result.Sort();
        return result;
    }

    /// <summary>Zieht die Bitte zurück; false, wenn die Datei nicht mehr da ist oder sich nicht löschen lässt. Wirft nie.</summary>
    public static bool Withdraw(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            return false;
        }
    }

    /// <summary>Löscht alle Bitten (und liegengebliebene .tmp) des Ordners. Wirft nie.</summary>
    public static void Clear(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var f in Directory.GetFiles(folder))
                if (f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    Delete(f);
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            // der Ordner ist nicht lesbar: nichts zu löschen
        }
    }

    private static long NameTicks(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var dash = name.IndexOf('-');
        return dash > 0 && long.TryParse(name.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out var t) ? t : 0;
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); } catch (Exception e) when (AutoTaskStore.IsFileError(e)) { }
    }

    private static DateTimeOffset? ReadAt(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxBytes) return null;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var version) || version != 1)
                return null;
            return root.TryGetProperty("at", out var at) && at.ValueKind == JsonValueKind.String && at.TryGetDateTimeOffset(out var t)
                ? t.ToUniversalTime() : null;
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e) || e is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
