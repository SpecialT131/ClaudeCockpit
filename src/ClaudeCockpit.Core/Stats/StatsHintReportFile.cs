// StatsHintReportFile.cs – Bericht der Hinweise für den Statistik-Server: hints-report.json
// Stand: 2026-12-02
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Stats;

public static class StatsHintReportFile
{
    public const int Version = 1;

    /// <summary>Höchste Zahl Einträge in der Datei.</summary>
    public const int MaxItems = 1000;

    /// <summary>Längster Gegenstand oder Name in Zeichen.</summary>
    public const int MaxText = 500;

    /// <summary>Der Bericht zum Stand der Hinweise; null, solange noch geprüft wird (<c>CheckedAt</c> null).</summary>
    public static StatsHintReport? Build(HintsOut state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.CheckedAt is not { } checkedAt) return null;
        var cwds = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in state.Projects) cwds.TryAdd(p.Dir, p.Cwd);
        // Name des Projekts wie die Seite (nameOf ohne Namen des Bands): cwd, sonst der Ordnername unter projects; „Alle Projekte“ = null
        string? ProjectOf(string dir, string? entryCwd) =>
            dir.Length == 0 ? null : (cwds.GetValueOrDefault(dir) ?? entryCwd) is { Length: > 0 } cwd ? cwd : dir;
        var seen = new Dictionary<string, HintSeenEntry>(StringComparer.Ordinal);
        foreach (var s in state.Seen) seen.TryAdd(s.Entry.Key, s.Entry);
        var items = new List<StatsHintReportItem>();
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var i in state.Items)
        {
            if (items.Count >= MaxItems) break;
            if (!present.Add(i.Key)) continue;
            // wie die Seite: gesehen, wenn die gesehene Stufe die der Meldung erreicht; ein Aufstieg info → warn bleibt offen
            var isSeen = seen.TryGetValue(i.Key, out var e) && Rank(i.Level) <= Rank(e.Level);
            items.Add(new StatsHintReportItem(i.Rule, i.Level, ProjectOf(i.Dir, null), Cut(i.Subject)!, Cut(i.Name), i.N, i.G, i.Unit, isSeen,
                i.M, i.Disk, i.Window, i.Model));
        }
        foreach (var e in seen.Values)
        {
            if (items.Count >= MaxItems) break;
            if (present.Contains(e.Key)) continue;                                                            // steht schon (gesehen oder Aufstieg)
            if (!StatsHintRules.All.Any(r => string.Equals(r.Id, e.Rule, StringComparison.Ordinal))) continue;   // die Seite kennt die Regel nicht
            items.Add(new StatsHintReportItem(e.Rule, e.Level, ProjectOf(e.Dir, e.Cwd), Cut(e.Subject)!, Cut(e.Name), null, null, null, true));
        }
        return new StatsHintReport(checkedAt.ToUniversalTime(), items, state.FirstPass);
    }

    private static int Rank(string level) => string.Equals(level, "warn", StringComparison.Ordinal) ? 1 : 0;

    /// <summary>Schreibt den Bericht atomar; false mit kurzem Grund (Fehlertyp), wenn es misslingt. Wirft nie bei Dateifehlern.</summary>
    public static bool Write(string path, StatsHintReport report, out string? failure)
    {
        failure = null;
        try
        {
            using var buffer = new MemoryStream();
            using (var w = new Utf8JsonWriter(buffer))
            {
                w.WriteStartObject();
                w.WriteNumber("version", Version);
                w.WriteString("checkedAt", report.CheckedAt.UtcDateTime);
                if (report.Preliminary) w.WriteBoolean("preliminary", true);
                w.WriteStartArray("items");
                foreach (var i in report.Items)
                {
                    w.WriteStartObject();
                    w.WriteString("rule", i.Rule);
                    w.WriteString("level", i.Level);
                    Text(w, "project", i.Project);
                    w.WriteString("subject", i.Subject);
                    Text(w, "name", i.Name);
                    if (i.Value is { } value) w.WriteNumber("value", value); else w.WriteNull("value");
                    if (i.Limit is { } limit) w.WriteNumber("limit", limit); else w.WriteNull("limit");
                    Text(w, "unit", i.Unit);
                    w.WriteBoolean("seen", i.Seen);
                    if (i.Total is { } total) w.WriteNumber("total", total);
                    if (i.AtLeast) w.WriteBoolean("atLeast", true);
                    if (i.Window is not null) w.WriteString("window", i.Window);
                    if (i.Model is not null) w.WriteString("model", i.Model);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            StatsJsonFile.WriteAtomic(path, buffer.ToArray());
            return true;
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e) || e is ArgumentException or InvalidOperationException)   // auch ungültiges UTF-16 im Text
        {
            failure = e.GetType().Name;
            return false;
        }
    }

    /// <summary>Liest den Bericht; null = fehlt, kaputt, gesperrt oder unbekannte <c>version</c>. Schreibt nichts, wirft nie.</summary>
    public static StatsHintReport? Read(string path) => Parse(StatsJsonFile.ReadBytes(path));

    private static StatsHintReport? Parse(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Number
                || !v.TryGetInt32(out var version) || version != Version) return null;
            if (!root.TryGetProperty("checkedAt", out var c) || c.ValueKind != JsonValueKind.String || !c.TryGetDateTimeOffset(out var at)) return null;
            var items = new List<StatsHintReportItem>();
            if (root.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var e in arr.EnumerateArray())
                    if (ReadItem(e) is { } item) items.Add(item);
            var preliminary = root.TryGetProperty("preliminary", out var pre) && pre.ValueKind == JsonValueKind.True;
            return new StatsHintReport(at.ToUniversalTime(), items, preliminary);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static StatsHintReportItem? ReadItem(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        var rule = Str(e, "rule");
        var level = Str(e, "level");
        if (string.IsNullOrEmpty(rule) || string.IsNullOrEmpty(level)) return null;
        return new StatsHintReportItem(rule, level, Str(e, "project"), Str(e, "subject") ?? "", Str(e, "name"), Num(e, "value"), Num(e, "limit"),
            Str(e, "unit"), e.TryGetProperty("seen", out var s) && s.ValueKind == JsonValueKind.True, Num(e, "total"),
            e.TryGetProperty("atLeast", out var a) && a.ValueKind == JsonValueKind.True, Str(e, "window"), Str(e, "model"));
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static long? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var n) ? n : null;

    private static void Text(Utf8JsonWriter w, string name, string? value)
    {
        if (value is null) w.WriteNull(name); else w.WriteString(name, value);
    }

    private static string? Cut(string? text) =>
        text is { Length: > MaxText } ? text[..(char.IsHighSurrogate(text[MaxText - 1]) ? MaxText - 1 : MaxText)] : text;
}
