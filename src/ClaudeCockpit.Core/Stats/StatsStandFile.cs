// StatsStandFile.cs – Lesen und Schreiben von stats-stand.json
// Zweck: {"version":1,"startedAt":"…","finishedAt":"…","complete":true,"schema":2,"models":[{"id","name","window","efforts":[…]}]}
//        mit Utf8JsonWriter/JsonDocument, Zeiten ISO 8601 UTC, window und efforts dürfen fehlen. Atomar über File.Replace
//        (StatsJsonFile); Read wirft nie: fehlt die Datei, ist sie kaputt, gesperrt oder hat eine unbekannte version → null;
//        unbekannte Felder werden ignoriert (Fassung 1, tolerant); Modelle ohne id fallen weg. Build bildet den Stand der
//        Zentrale aus ihrem Modellkatalog.
// Stand: 2026-12-02
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Stats;

public static class StatsStandFile
{
    public const int Version = 1;

    /// <summary>Stand der Zentrale: Schema des Speichers, Modelle aus ihrem Katalog in seiner Folge –
    /// Name aus dem Katalog, sonst aus ModelWeights, sonst leer (die Leser nehmen dann die Kennung); Efforts nur, wenn der Katalog
    /// welche nennt; Modelle ohne Kennung fallen weg.</summary>
    public static StatsStand Build(DateTimeOffset? startedAt, DateTimeOffset? finishedAt, bool complete, IReadOnlyList<CatalogModel> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var models = new List<StatsModelInfo>(catalog.Count);
        foreach (var m in catalog)
        {
            if (string.IsNullOrEmpty(m.Id)) continue;
            var name = string.IsNullOrWhiteSpace(m.Name) ? ModelWeights.Find(m.Id)?.Name ?? "" : m.Name;
            models.Add(new StatsModelInfo(m.Id, name, m.Window, m.Efforts is { Count: > 0 } efforts ? efforts.ToArray() : null));
        }
        return new StatsStand(startedAt, finishedAt, complete, StatsStore.SchemaVersion, models);
    }

    /// <summary>Schreibt den Stand atomar; false mit kurzem Grund (Fehlertyp), wenn es misslingt. Wirft nie bei Dateifehlern.</summary>
    public static bool Write(string path, StatsStand stand, out string? failure)
    {
        failure = null;
        try
        {
            using var buffer = new MemoryStream();
            using (var w = new Utf8JsonWriter(buffer))
            {
                w.WriteStartObject();
                w.WriteNumber("version", Version);
                if (stand.StartedAt is { } s) w.WriteString("startedAt", s.UtcDateTime);
                if (stand.FinishedAt is { } f) w.WriteString("finishedAt", f.UtcDateTime);
                w.WriteBoolean("complete", stand.Complete);
                w.WriteNumber("schema", stand.Schema);
                w.WriteStartArray("models");
                foreach (var m in stand.Models)
                {
                    w.WriteStartObject();
                    w.WriteString("id", m.Id);
                    w.WriteString("name", m.Name);
                    if (m.Window is { } window) w.WriteNumber("window", window); else w.WriteNull("window");
                    if (m.Efforts is { Count: > 0 } efforts)
                    {
                        w.WriteStartArray("efforts");
                        foreach (var e in efforts) w.WriteStringValue(e);
                        w.WriteEndArray();
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            StatsJsonFile.WriteAtomic(path, buffer.ToArray());
            return true;
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            failure = e.GetType().Name;
            return false;
        }
    }

    /// <summary>Liest den Stand; null = fehlt, kaputt, gesperrt oder unbekannte <c>version</c>. Schreibt nichts, wirft nie.</summary>
    public static StatsStand? Read(string path) => Parse(StatsJsonFile.ReadBytes(path));

    private static StatsStand? Parse(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Number
                || !v.TryGetInt32(out var version) || version != Version) return null;
            var complete = root.TryGetProperty("complete", out var c) && c.ValueKind == JsonValueKind.True;
            var schema = root.TryGetProperty("schema", out var sc) && sc.ValueKind == JsonValueKind.Number && sc.TryGetInt32(out var n) ? n : 0;
            var models = new List<StatsModelInfo>();
            if (root.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var m in arr.EnumerateArray())
                    if (ReadModel(m) is { } info) models.Add(info);
            return new StatsStand(Time(root, "startedAt"), Time(root, "finishedAt"), complete, schema, models);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static DateTimeOffset? Time(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && p.TryGetDateTimeOffset(out var t) ? t.ToUniversalTime() : null;

    private static StatsModelInfo? ReadModel(JsonElement m)
    {
        if (m.ValueKind != JsonValueKind.Object) return null;
        if (!m.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(id.GetString())) return null;
        var name = m.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() ?? "" : "";
        long? window = m.TryGetProperty("window", out var w) && w.ValueKind == JsonValueKind.Number && w.TryGetInt64(out var wl) ? wl : null;
        List<string>? efforts = null;
        if (m.TryGetProperty("efforts", out var ef) && ef.ValueKind == JsonValueKind.Array)
        {
            efforts = [];
            foreach (var item in ef.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } s) efforts.Add(s);
            if (efforts.Count == 0) efforts = null;
        }
        return new StatsModelInfo(id.GetString()!, name, window, efforts);
    }
}
