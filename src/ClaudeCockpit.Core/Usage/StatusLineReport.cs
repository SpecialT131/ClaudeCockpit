// StatusLineReport.cs – Claudes JSON-Eingabe der Statuszeile, fehlertolerant gelesen
// Stand: 2026-12-21
using System.Text;
using System.Text.Json;
using System.Text.Unicode;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Usage;

/// <summary>Ein Ratenfenster aus <c>rate_limits</c>.</summary>
/// <param name="Name">Rohname, z. B. <c>seven_day</c> oder <c>five_hour</c>.</param>
/// <param name="UsedPercent">Verbrauch in Prozent.</param>
/// <param name="ResetsAt">Rücksetzzeit aus <c>resets_at</c> (Unix-Sekunden); null = fehlt oder unlesbar.</param>
public sealed record RateWindow(string Name, double UsedPercent, DateTimeOffset? ResetsAt);

/// <summary>Gelesene Eingabe der Statuszeile; null bei einem Feld heißt „fehlt oder unlesbar“.</summary>
public sealed record StatusLineReport(
    string? SessionId,
    IReadOnlyList<RateWindow>? RateLimits,
    long? ContextWindowSize,
    long? ContextTokens,
    double? ContextPercent,
    string? ModelId,
    string? ModelDisplay,
    DateTimeOffset Received,
    HookOrigin Origin)
{
    public string? CliVersion { get; init; }

    /// <summary>Liest den Body; null bei ungültigem JSON oder einer Wurzel, die kein Objekt ist. Ungültiges UTF-8 wird wie
    /// in <c>HookEvent.TryParse</c> vorher durch U+FFFD ersetzt, einsame Ersatzzeichen als Escape behandeln die Leser in
    /// <c>Json.cs</c>: Ein solches Feld fällt weg (Kennungen) oder wird ersetzt (Anzeige), nie wirft der Leser.</summary>
    public static StatusLineReport? TryParse(ReadOnlySpan<byte> body, DateTimeOffset received, HookOrigin origin)
    {
        if (body.IsEmpty) return null;
        ReadOnlySpan<byte> json = Utf8.IsValid(body) ? body : Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(body));
        try
        {
            var reader = new Utf8JsonReader(json);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            var context = Obj(root, "context_window");
            var model = Obj(root, "model");
            return new StatusLineReport(
                StrictStr(root, "session_id"),
                ReadWindows(Obj(root, "rate_limits")),
                context is { } c ? Long(c, "context_window_size") : null,
                context is { } c2 ? Long(c2, "total_input_tokens") : null,
                context is { } c3 ? Num(c3, "used_percentage") : null,
                model is { } m ? StrictStr(m, "id") : null,
                model is { } m2 ? DisplayStr(m2, "display_name") : null,
                received, origin)
            {
                CliVersion = StrictStr(root, "version"),
            };
        }
        catch (JsonException) { return null; }
    }

    private static List<RateWindow>? ReadWindows(JsonElement? limits)
    {
        if (limits is not { } obj) return null;
        var list = new List<RateWindow>();
        foreach (var property in obj.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object) continue;
            if (Num(property.Value, "used_percentage") is not { } percent) continue;
            DateTimeOffset? resets = null;
            if (Long(property.Value, "resets_at") is { } seconds)
            {
                try { resets = DateTimeOffset.FromUnixTimeSeconds(seconds); }
                catch (ArgumentOutOfRangeException) { }
            }
            list.Add(new RateWindow(property.NameOrReplacement(), percent, resets));
        }
        return list;
    }

    private static JsonElement? Obj(JsonElement parent, string name) =>
        parent.TryGet(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    private static string? StrictStr(JsonElement parent, string name) =>
        parent.TryGet(name, out var v) && v.TryGetString(out var s) ? s : null;

    private static string? DisplayStr(JsonElement parent, string name) =>
        parent.TryGet(name, out var v) ? v.GetStringOrReplacement() : null;

    private static double? Num(JsonElement parent, string name) =>
        parent.TryGet(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) &&
        double.IsFinite(d) ? d : null;

    private static long? Long(JsonElement parent, string name)
    {
        if (!parent.TryGet(name, out var v) || v.ValueKind != JsonValueKind.Number) return null;
        if (v.TryGetInt64(out var l)) return l;
        return v.TryGetDouble(out var d) && double.IsFinite(d) && Math.Abs(d) < 9e15 ? (long)d : null;
    }
}
