// ArtifactCalls.cs
// Stand: 2026-12-03
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Artifacts;

[System.Text.Json.Serialization.JsonConverter(typeof(LowerEnumConverter<ArtifactChange>))]
public enum ArtifactChange { Created, Updated, Deleted, Read, Opened, Linked, Mentioned }

/// <summary>Art eines Artefakts: reine Seite, Markdown, Dokument (Claude Docs) oder aus einem Typ erzeugt.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LowerEnumConverter<ArtifactKind>))]
public enum ArtifactKind { Page, Markdown, Doc, Typed }

/// <summary>
/// Ein gelesener Artefakt-Aufruf. <paramref name="Key"/> ist <c>artifact_id</c> bzw. die UUID aus <c>/code/artifact/‹uuid›</c>,
/// sonst der Link; <paramref name="AliasKey"/> die jeweils andere bekannte Kennung (Link bzw. <c>artifact_id</c>).
/// </summary>
public sealed record ArtifactCall(string ToolUseId, string Key, string Url, string? Title, ArtifactKind? Kind,
    string? TypeUrl, int? Version, ArtifactChange Change, string? AliasKey);

/// <summary>Ein Typ aus der Antwort von <c>quickstart</c> (<c>type_url</c> und Titel).</summary>
public sealed record ArtifactTypeInfo(string TypeUrl, string Title);

public static class ArtifactCalls
{
    /// <summary>Präfix der Werkzeuge von Claude Docs (auch Vorfilter in <see cref="ArtifactFileScan"/>).</summary>
    internal const string DocsPrefix = "mcp__claude_ai_Claude_Docs__";

    private static readonly Regex LinkForm = new(@"^https://claude\.ai/(?:code/)?artifact/[A-Za-z0-9-]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex AtLink = new(@" at (https://claude\.ai/(?:code/)?artifact/[A-Za-z0-9-]+)", RegexOptions.CultureInvariant);
    private static readonly Regex AnyLink = new(@"https://claude\.ai/(?:code/)?artifact/[A-Za-z0-9-]+", RegexOptions.CultureInvariant);
    private static readonly Regex UuidLink = new(@"^https://claude\.ai/code/artifact/([0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\z", RegexOptions.CultureInvariant);
    private static readonly Regex VersionText = new(@"\(Version (\d+)", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> Candidates = new(StringComparer.Ordinal)
    {
        "Artifact", "ArtifactData",
        DocsPrefix + "create", DocsPrefix + "batch", DocsPrefix + "update",
    };

    /// <summary>Ob das Werkzeug überhaupt zu beachten ist (genaue Namen, kein Muster).</summary>
    public static bool IsCandidate(string? toolName) => toolName is not null && Candidates.Contains(toolName);

    /// <summary>Liest einen Aufruf; null, wenn er keinen Bezug ergibt (neu, geändert, gelöscht, gelesen, geöffnet). Wirft nie.</summary>
    public static ArtifactCall? Interpret(string toolName, string toolUseId, JsonElement? input, JsonElement? result,
        string? resultText, bool isError)
    {
        try
        {
            if (isError || !IsCandidate(toolName)) return null;
            var inp = AsObject(input);
            var res = ResultObject(result, out var text, out var textIsError);
            if (textIsError) return null;
            resultText ??= text;
            return toolName switch
            {
                "Artifact" => InterpretArtifact(toolUseId, inp, res, resultText),
                "ArtifactData" => InterpretData(toolUseId, inp, res, resultText),
                DocsPrefix + "create" or DocsPrefix + "update" or DocsPrefix + "batch" => InterpretDocs(toolName, toolUseId, inp, res, resultText),
                _ => null,
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Die Typen aus <c>quickstart.types[]</c> der Antwort von <c>quickstart</c>; sonst leer.</summary>
    public static IReadOnlyList<ArtifactTypeInfo> QuickstartTypes(string toolName, JsonElement? input, JsonElement? result)
    {
        try
        {
            if (toolName != "Artifact") return [];
            var res = ResultObject(result, out _, out _);
            if (res is null || !Obj(res.Value, "quickstart", out var qs)) return [];
            if (!qs.TryGetProperty("types", out var types) || types.ValueKind != JsonValueKind.Array) return [];
            var list = new List<ArtifactTypeInfo>();
            foreach (var t in types.EnumerateArray())
            {
                var url = Str(t, "type_url");
                var title = Str(t, "title");
                if (!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(title)) list.Add(new ArtifactTypeInfo(url!, title!));
            }
            return list;
        }
        catch
        {
            return [];
        }
    }

    private static ArtifactCall? InterpretArtifact(string id, JsonElement? inp, JsonElement? res, string? text)
    {
        var action = Str(inp, "action") ?? "publish";
        if (action is not ("publish" or "delete" or "read" or "open")) return null;
        if (Bool(inp, "asset") == true) return null;
        if (action is "read" or "open") return InterpretAccess(id, action, inp, res, text);
        // delete mit url und path (Asset-Kennung) entfernt nur ein hochgeladenes Asset, nicht das Artefakt: kein Eintrag
        if (action == "delete" && Str(inp, "path") is not null) return null;

        var link = FindLink(res, text, inp, anyInText: false);
        if (link is null) return null;
        var (key, alias) = Keys(link, Str(res, "artifact_id"));
        var title = Str(res, "title") ?? Str(inp, "title");

        if (action == "delete")
            return new ArtifactCall(id, key, link, title, null, null, null, ArtifactChange.Deleted, alias);

        var typeUrl = TypeUrlOf(res);
        var fromType = Bool(res, "created_from_type") == true;
        ArtifactKind? kind = fromType || typeUrl is not null ? ArtifactKind.Typed : KindFromPath(Str(res, "path") ?? Str(inp, "file_path"));
        var version = Version(res, text);
        var change = fromType ? ArtifactChange.Created : Bool(res, "updated") switch
        {
            true => ArtifactChange.Updated,
            false => ArtifactChange.Created,
            _ => text is not null && text.StartsWith("Updated", StringComparison.Ordinal) ? ArtifactChange.Updated
                : text is not null && text.StartsWith("Published", StringComparison.Ordinal) ? ArtifactChange.Created
                : Str(inp, "url") is not null ? ArtifactChange.Updated : ArtifactChange.Created,
        };
        return new ArtifactCall(id, key, link, title, kind, typeUrl, version, change, alias);
    }

    /// <summary>read (gelesen) und open (geöffnet): kein neues Artefakt, kein Inhalt; Titel nur aus dem Ergebnis – title,
    /// bei read sonst file_read.title, nie der Titel des Typs (file_read.type.title).</summary>
    private static ArtifactCall? InterpretAccess(string id, string action, JsonElement? inp, JsonElement? res, string? text)
    {
        var input = ArtifactLinks.TryNormalize(Str(inp, "url"), out var normalized) ? normalized : null;
        // read: nur input.url (das Ergebnis trägt file_read, sein Text nennt den Link des Typs); nur type_url → kein Bezug
        var read = action == "read";
        var link = read ? input : FindLink(res, text, null, anyInText: false) ?? input;
        if (link is null) return null;
        var (key, alias) = Keys(link, Str(res, "artifact_id"));
        var change = read ? ArtifactChange.Read : ArtifactChange.Opened;
        // leer oder nur Leerzeichen zählt als fehlend (Str); keine eigene Längengrenze, die Seiten kürzen beim Zeichnen
        var title = Str(res, "title") ?? (read ? FileReadTitle(res) : null);
        return new ArtifactCall(id, key, link, title, null, null, null, change, alias);
    }

    /// <summary>Titel aus <c>file_read.title</c> des Ergebnisses von read; null, wenn er fehlt oder leer ist.</summary>
    private static string? FileReadTitle(JsonElement? res) =>
        res is { } r && Obj(r, "file_read", out var fileRead) ? Str(fileRead, "title") : null;

    private static ArtifactCall? InterpretData(string id, JsonElement? inp, JsonElement? res, string? text)
    {
        var action = Str(inp, "action");
        if (action is not ("set" or "update" or "delete" or "batch")) return null;
        var link = FindLink(res, text, inp, anyInText: false);
        if (link is null) return null;
        var (key, alias) = Keys(link, Str(res, "artifact_id"));
        return new ArtifactCall(id, key, link, Str(res, "title"), null, null, null, ArtifactChange.Updated, alias);
    }

    private static ArtifactCall? InterpretDocs(string tool, string id, JsonElement? inp, JsonElement? res, string? text)
    {
        var link = FindLink(res, text, null, anyInText: true);
        if (link is null) return null;
        var created = tool switch
        {
            DocsPrefix + "create" => true,
            DocsPrefix + "update" => false,
            _ => inp is not null && Obj(inp.Value, "container", out var c) && c.TryGetProperty("create", out _),
        };
        var (key, alias) = Keys(link, Str(res, "artifact_id"));
        var title = Str(res, "title") ?? Str(inp, "title");
        return new ArtifactCall(id, key, link, title, ArtifactKind.Doc, null, null,
            created ? ArtifactChange.Created : ArtifactChange.Updated, alias);
    }

    // Link aus Ergebnisfeld url, dann aus dem Ergebnistext (nach „ at “; bei Docs auch irgendein Link), dann aus input.url.
    private static string? FindLink(JsonElement? res, string? text, JsonElement? inp, bool anyInText)
    {
        var url = Str(res, "url");
        if (url is not null && LinkForm.IsMatch(url)) return url;
        if (text is not null)
        {
            var m = AtLink.Match(text);
            if (m.Success) return m.Groups[1].Value;
            if (anyInText)
            {
                var any = AnyLink.Match(text);
                if (any.Success) return any.Value;
            }
        }
        var iu = Str(inp, "url");
        return iu is not null && LinkForm.IsMatch(iu) ? iu : null;
    }

    /// <summary>Schlüssel der Stufe A: <c>artifact_id</c>, sonst die UUID aus <c>/code/artifact/‹uuid›</c>, sonst der Link;
    /// Alias = der Link, wenn der Schlüssel nicht der Link ist.</summary>
    internal static (string Key, string? Alias) Keys(string link, string? artifactId)
    {
        if (!string.IsNullOrWhiteSpace(artifactId)) return (artifactId!, link);
        var m = UuidLink.Match(link);
        return m.Success ? (m.Groups[1].Value, link) : (link, null);
    }

    private static string? TypeUrlOf(JsonElement? res)
    {
        if (res is null || !Obj(res.Value, "type", out var type)) return null;
        var url = Str(type, "url");
        return string.IsNullOrWhiteSpace(url) ? null : url;
    }

    private static ArtifactKind? KindFromPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".html" or ".htm" => ArtifactKind.Page,
            ".md" or ".markdown" => ArtifactKind.Markdown,
            _ => null,
        };
    }

    private static int? Version(JsonElement? res, string? text)
    {
        if (res is not null && res.Value.TryGetProperty("seq", out var seq) && seq.ValueKind == JsonValueKind.Number && seq.TryGetInt32(out var n))
            return n;
        if (text is not null)
        {
            var m = VersionText.Match(text);
            if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var v)) return v;
        }
        return null;
    }

    // Ergebnis als Objekt: ein Objekt direkt, eine Zeichenkette (oder die Textteile einer Inhaltsliste) als JSON-Objekt, sonst nichts. „Error: …“ als Zeichenkette ist ein Fehler.
    private static JsonElement? ResultObject(JsonElement? result, out string? text, out bool isError)
    {
        text = null;
        isError = false;
        if (result is null) return null;
        var r = result.Value;
        if (r.ValueKind == JsonValueKind.Object) return r;
        string? s;
        if (r.ValueKind == JsonValueKind.Array)
        {
            // Claude Docs: Inhaltsliste [{"type":"text","text":"…"}] – die Textteile zusammenfügen
            var sb = new System.Text.StringBuilder();
            foreach (var part in r.EnumerateArray())
                if (part.ValueKind == JsonValueKind.Object && Str(part, "type") == "text" && Str(part, "text") is { } t) sb.Append(t);
            s = sb.ToString();
        }
        else if (r.ValueKind == JsonValueKind.String) s = r.GetString();
        else return null;
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (s.TrimStart().StartsWith("Error", StringComparison.Ordinal)) { isError = true; return null; }
        var trimmed = s.TrimStart();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(s);
                if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc.RootElement.Clone();
            }
            catch (JsonException) { }
        }
        text = s;
        return null;
    }

    private static JsonElement? AsObject(JsonElement? e) => e is { ValueKind: JsonValueKind.Object } ? e : null;

    private static string? Str(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } p ? Str(p, name) : null;

    private static string? Str(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? (string.IsNullOrWhiteSpace(v.GetString()) ? null : v.GetString())
            : null;

    private static bool? Bool(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null }
            : null;

    private static bool Obj(JsonElement parent, string name, out JsonElement value)
    {
        if (parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object) return true;
        value = default;
        return false;
    }
}
