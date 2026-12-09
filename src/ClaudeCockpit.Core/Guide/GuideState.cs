// GuideState.cs – Format von guide.json: Zustand der Anleitung
// Zweck: Records und Serialisierung. FromJson wirft nie: ungültige Einträge fallen einzeln weg, höchstens 64 Einträge, eine
//        neuere Datei (anderes „version“) bleibt lesbar; fehlt „install“ oder ist es unbekannt, ist die Datei unlesbar (null).
//        „gesehen“ trägt nur Kennung, Version und Datum, nie Texte oder Inhalte.
// Stand: 2026-12-04
using System.Globalization;
using System.Text.Json;

namespace ClaudeCockpit.Core.Guide;

/// <summary>Ein Hinweis mit Version (Kennung sprachneutral, z. B. <c>central.projects</c>).</summary>
public sealed record GuideItem(string Id, int V);

/// <summary>Gesehene Version und Tag (<c>yyyy-MM-dd</c>).</summary>
public sealed record GuideSeen(int V, string At);

/// <summary>Entscheidung EA12: bei der ersten Anlage schon eine <c>config.json</c> da (Bestand) oder nicht (neu).</summary>
public enum GuideInstall { New, Existing }

/// <summary>Inhalt von <c>guide.json</c>.</summary>
public sealed record GuideState(
    GuideInstall Install, bool Baselined, IReadOnlyDictionary<string, GuideSeen> Seen, int OfferStarts, bool OfferAccepted)
{
    private const int FileVersion = 1;
    private const int MaxStarts = 1000;

    /// <summary>Liest den Text; null = unlesbar (nie eine Ausnahme).</summary>
    public static GuideState? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            if (!root.TryGetProperty("install", out var installEl) || installEl.ValueKind != JsonValueKind.String) return null;
            GuideInstall install;
            switch (installEl.GetString())
            {
                case "new": install = GuideInstall.New; break;
                case "existing": install = GuideInstall.Existing; break;
                default: return null;
            }

            var baselined = root.TryGetProperty("baselined", out var b) && b.ValueKind == JsonValueKind.True;

            var seen = new Dictionary<string, GuideSeen>(StringComparer.Ordinal);
            if (root.TryGetProperty("seen", out var seenEl) && seenEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in seenEl.EnumerateObject())
                {
                    if (!GuideRules.IsValidId(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object) continue;
                    if (!entry.Value.TryGetProperty("v", out var v) || v.ValueKind != JsonValueKind.Number
                        || !v.TryGetInt32(out var version) || !GuideRules.IsValidVersion(version)) continue;
                    if (!entry.Value.TryGetProperty("at", out var at) || at.ValueKind != JsonValueKind.String
                        || !IsDate(at.GetString())) continue;
                    if (!seen.ContainsKey(entry.Name) && seen.Count >= GuideRules.MaxEntries) continue;   // die ersten 64
                    seen[entry.Name] = new GuideSeen(version, at.GetString()!);
                }
            }

            var starts = 0;
            var accepted = false;
            if (root.TryGetProperty("offer", out var offer) && offer.ValueKind == JsonValueKind.Object)
            {
                if (offer.TryGetProperty("starts", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var n))
                    starts = Math.Clamp(n, 0, MaxStarts);
                accepted = offer.TryGetProperty("accepted", out var a) && a.ValueKind == JsonValueKind.True;
            }
            return new GuideState(install, baselined, seen, starts, accepted);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Schreibweise der Datei (Einrückung, Schlüssel in fester Reihenfolge).</summary>
    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteNumber("version", FileVersion);
            w.WriteString("install", Install == GuideInstall.Existing ? "existing" : "new");
            w.WriteBoolean("baselined", Baselined);
            w.WriteStartObject("seen");
            foreach (var (id, seen) in Seen)
            {
                w.WriteStartObject(id);
                w.WriteNumber("v", seen.V);
                w.WriteString("at", seen.At);
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteStartObject("offer");
            w.WriteNumber("starts", OfferStarts);
            w.WriteBoolean("accepted", OfferAccepted);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static bool IsDate(string? text) =>
        text is not null && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
