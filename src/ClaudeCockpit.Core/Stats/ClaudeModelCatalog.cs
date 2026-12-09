// ClaudeModelCatalog.cs – Leser für Claudes lokalen Modellkatalog
// Zweck: Liest die zuletzt geschriebene `‹claudeRoot›\cache\model-catalog\*.json` mit wenigstens einem `runtime` (bei Gleichstand die erste nach Name; JSON-Pfad catalog.config.models[]; hat keine eines, die erste) und liefert je Modell Kennung, Namen,
//        Fenstergröße (runtime.max_input_tokens) und die Folge der Effort-Stufen (runtime.effort_levels, aufsteigend) in der
//        Reihenfolge der Datei. Fehlt `effort_levels` oder ist es null, bleibt das Modell mit leerer Liste; fehlt das
//        Fenster, ist es null. Jeder Fehler (Ordner oder Datei fehlt, kaputt, falsche Form) ergibt eine leere Liste, nie eine
//        Ausnahme; Protokoll schreibt der Dienst. Nur lesend, keine feste Liste von Modellen oder Stufen. Liest nur der Thread
//        „Statistik“.
//        Load(root, out failure) nennt dem Dienst den Typ eines Lesefehlers für seine Zeile „Modellkatalog nicht
//        lesbar (‹Typ›).“ – den Typ der Ausnahme beim Öffnen oder Lesen (etwa JsonReaderException), InvalidDataException bei
//        einer anderen Form der Datei (kein Feld catalog.config.models als Liste); null, wenn gelesen wurde oder Ordner bzw.
//        Datei fehlen (Claude hat noch keinen Katalog geschrieben, kein Fehler). Nie ein Pfad.
// Stand: 2026-12-01
using System.Text.Json;

namespace ClaudeCockpit.Core.Stats;

public sealed record CatalogModel(string Id, string Name, long? Window, IReadOnlyList<string> Efforts);

public static class ClaudeModelCatalog
{
    public static IReadOnlyList<CatalogModel> Load(string claudeRoot) => Load(claudeRoot, out _);

    /// <summary>Wie <see cref="Load(string)"/>; <paramref name="failure"/> = Typ eines Lesefehlers (Kopf), sonst null.</summary>
    public static IReadOnlyList<CatalogModel> Load(string claudeRoot, out string? failure)
    {
        failure = null;
        try
        {
            if (string.IsNullOrEmpty(claudeRoot)) return [];
            var dir = Path.Combine(claudeRoot, "cache", "model-catalog");
            if (!Directory.Exists(dir)) return [];
            // Mehrere Dateien: die zuletzt geschriebene, bei Gleichstand die erste nach Name; eine Datei ohne ein einziges `runtime`
            // (Claudes Nebendatei ‹…›.badges.json, gleich alt) gilt nur, wenn keine andere eines hat.
            IReadOnlyList<CatalogModel>? first = null;
            string? firstFailure = null;
            foreach (var file in Directory.EnumerateFiles(dir, "*.json")
                         .OrderByDescending(f => File.GetLastWriteTimeUtc(f)).ThenBy(f => f, StringComparer.Ordinal))
            {
                var models = ReadFile(file, out var hasRuntime, out var badForm);
                if (hasRuntime) return models;
                if (first is null) (first, firstFailure) = (models, badForm ? nameof(InvalidDataException) : null);
            }
            failure = firstFailure;
            return first ?? [];
        }
        catch (Exception e)
        {
            failure = e.GetType().Name;
            return [];
        }
    }

    /// <summary>Die Modelle einer Datei; andere Form → leer und <paramref name="badForm"/>. Wirft Lesefehler.</summary>
    private static List<CatalogModel> ReadFile(string file, out bool hasRuntime, out bool badForm)
    {
        hasRuntime = false;
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var doc = JsonDocument.Parse(stream);
        var result = new List<CatalogModel>();
        badForm = false;
        if (!Obj(doc.RootElement, "catalog", out var catalog) || !Obj(catalog, "config", out var config)
            || !config.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
        {
            badForm = true;
            return result;
        }
        foreach (var m in models.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Object) continue;
            var id = Str(m, "id");
            if (string.IsNullOrEmpty(id)) continue;
            long? window = null;
            var efforts = new List<string>();
            if (Obj(m, "runtime", out var rt))
            {
                hasRuntime = true;
                if (rt.TryGetProperty("max_input_tokens", out var w) && w.ValueKind == JsonValueKind.Number && w.TryGetInt64(out var n))
                    window = n;
                if (rt.TryGetProperty("effort_levels", out var e) && e.ValueKind == JsonValueKind.Array)
                    foreach (var level in e.EnumerateArray())
                        if (level.ValueKind == JsonValueKind.String && level.GetString() is { Length: > 0 } s) efforts.Add(s);
            }
            result.Add(new CatalogModel(id, Str(m, "name") is { Length: > 0 } name ? name : id, window, efforts));
        }
        return result;
    }

    private static bool Obj(JsonElement parent, string name, out JsonElement value)
    {
        value = default;
        return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;
    }

    private static string? Str(JsonElement parent, string name)
        => parent.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
