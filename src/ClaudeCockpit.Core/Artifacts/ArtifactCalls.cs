// ArtifactCalls.cs
// Stand: 2026-12-15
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

    /// <summary>Präfix der Werkzeuge des MCP-Servers claude-artifacts (auch Vorfilter in <see cref="ArtifactFileScan"/>).</summary>
    internal const string ServerPrefix = "mcp__claude-artifacts__";

    private static readonly string[] ServerTools =
        ["publish_version", "publish_files", "edit_version", "declare_capabilities", "create_from_type", "delete_artifact", "get_artifact",
         "read_artifact"];

    private static readonly Regex UuidForm = new(@"^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Untrusted = new(@"^\s*<(untrusted-document[A-Za-z0-9_-]*)>(?<in>.*)</\1>\s*\z", RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex LinkForm = new(@"^https://claude\.ai/(?:code/)?artifact/[A-Za-z0-9-]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex AtLink = new(@" at (https://claude\.ai/(?:code/)?artifact/[A-Za-z0-9-]+)", RegexOptions.CultureInvariant);
    private static readonly Regex AnyLink = new(@"https://claude\.ai/(?:code/)?artifact/[A-Za-z0-9-]+", RegexOptions.CultureInvariant);
    private static readonly Regex UuidLink = new(@"^https://claude\.ai/code/artifact/([0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})\z", RegexOptions.CultureInvariant);
    private static readonly Regex VersionText = new(@"\(Version (\d+)", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> Candidates = new(StringComparer.Ordinal)
    {
        "Artifact", "ArtifactData",
        DocsPrefix + "create", DocsPrefix + "batch", DocsPrefix + "update",
        ServerPrefix + "publish_version", ServerPrefix + "publish_files", ServerPrefix + "edit_version", ServerPrefix + "declare_capabilities",
        ServerPrefix + "create_from_type",
        ServerPrefix + "delete_artifact", ServerPrefix + "get_artifact", ServerPrefix + "read_artifact",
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
            var server = toolName.StartsWith(ServerPrefix, StringComparison.Ordinal);
            var res = ResultObject(result, out var text, out var textIsError, server);
            if (textIsError) return null;
            resultText ??= text;
            return toolName switch
            {
                "Artifact" => InterpretArtifact(toolUseId, inp, res, resultText),
                "ArtifactData" => InterpretData(toolUseId, inp, res, resultText),
                DocsPrefix + "create" or DocsPrefix + "update" or DocsPrefix + "batch" => InterpretDocs(toolName, toolUseId, inp, res, resultText),
                _ when server => InterpretServer(toolName[ServerPrefix.Length..], toolUseId, inp, res, resultText),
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

    /// <summary>Werkzeuge des Servers claude-artifacts (Regeln im Kopf). Link: Ergebnisfeld url, sonst ein Artefakt-Link in input.slug;
    /// Schlüssel: slug aus dem Ergebnis, sonst aus der Eingabe (nur UUID-Form). Bei create_from_type ist input.slug der Typ und zählt
    /// weder als Link noch als Schlüssel.</summary>
    private static ArtifactCall? InterpretServer(string tool, string id, JsonElement? inp, JsonElement? res, string? text)
    {
        if (Array.IndexOf(ServerTools, tool) < 0) return null;
        var fromType = tool == "create_from_type";
        // create_from_type: input.slug ist der Typ (UUID oder ein als Typ eingerichtetes Artefakt), nie das neue Artefakt
        var inputSlug = fromType ? null : Str(inp, "slug");
        string? link = null;
        var url = Str(res, "url");
        if (url is not null && LinkForm.IsMatch(url)) link = url;
        else if (ArtifactLinks.TryNormalize(inputSlug, out var fromInput)) link = fromInput;
        if (link is null) return null;
        var slug = Str(res, "slug");
        if (slug is null || !UuidForm.IsMatch(slug)) slug = inputSlug is not null && UuidForm.IsMatch(inputSlug) ? inputSlug : null;
        var (key, alias) = Keys(link, slug);

        var title = UnwrapUntrusted(Str(res, "title"));
        var publishes = tool is "publish_version" or "publish_files" or "edit_version";
        if (title is null && (publishes || fromType)) title = Str(inp, "title");
        if (tool == "delete_artifact") return new ArtifactCall(id, key, link, null, null, null, null, ArtifactChange.Deleted, alias);

        var version = publishes || tool is "create_from_type" or "declare_capabilities" ? Version(res, null) : null;
        switch (tool)
        {
            case "get_artifact" or "read_artifact":
                return new ArtifactCall(id, key, link, title, null, null, null, ArtifactChange.Read, alias);
            case "edit_version" or "declare_capabilities":
                return new ArtifactCall(id, key, link, title, null, null, version, ArtifactChange.Updated, alias);
            case "create_from_type":
                return new ArtifactCall(id, key, link, title, ArtifactKind.Typed, null, version, ArtifactChange.Created, alias);
            default:
            {
                var change = inputSlug is null ? ArtifactChange.Created : ArtifactChange.Updated;
                var kind = tool == "publish_version" ? ArtifactKind.Page : FilesKind(inp);
                return new ArtifactCall(id, key, link, title, kind, null, version, change, alias);
            }
        }
    }

    /// <summary>Seite nur, wenn eine der Dateien als <c>index.html</c> (<c>as</c>) veröffentlicht wird; sonst nicht eindeutig.</summary>
    private static ArtifactKind? FilesKind(JsonElement? inp)
    {
        if (inp is not { } i || !i.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array) return null;
        foreach (var f in files.EnumerateArray())
            if (Str(f, "as") is { } name && name.Equals("index.html", StringComparison.OrdinalIgnoreCase)) return ArtifactKind.Page;
        return null;
    }

    /// <summary>Entfernt einen <c>&lt;untrusted-document-…&gt;</c>-Rahmen, der genau den ganzen Wert umschließt; sonst mit Rahmen-Marke: null.</summary>
    private static string? UnwrapUntrusted(string? value)
    {
        if (value is null) return null;
        if (!value.Contains("untrusted-document", StringComparison.OrdinalIgnoreCase)) return value;
        var m = Untrusted.Match(value);
        if (!m.Success) return null;
        var inner = m.Groups["in"].Value;
        if (inner.Contains("untrusted-document", StringComparison.OrdinalIgnoreCase)) return null;
        return string.IsNullOrWhiteSpace(inner) ? null : inner.Trim();
    }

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
    private static JsonElement? ResultObject(JsonElement? result, out string? text, out bool isError, bool lenient = false)
    {
        text = null;
        isError = false;
        if (result is null) return null;
        var r = result.Value;
        if (r.ValueKind == JsonValueKind.Object) return r;
        string? s;
        if (r.ValueKind == JsonValueKind.Array)
        {
            // Inhaltsliste [{"type":"text","text":"…"}]: beim Server claude-artifacts (lenient) zuerst der erste Textteil allein als
            // JSON-Objekt; sonst und bei Claude Docs immer die Textteile zusammenfügen
            var sb = new System.Text.StringBuilder();
            var first = true;
            foreach (var part in r.EnumerateArray())
                if (part.ValueKind == JsonValueKind.Object && Str(part, "type") == "text" && Str(part, "text") is { } t)
                {
                    if (first && lenient && FirstObject(t, lenient: true) is { } head) return head;
                    first = false;
                    sb.Append(t);
                }
            s = sb.ToString();
        }
        else if (r.ValueKind == JsonValueKind.String) s = r.GetString();
        else return null;
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (s.TrimStart().StartsWith("Error", StringComparison.Ordinal)) { isError = true; return null; }
        if (FirstObject(s, lenient && r.ValueKind == JsonValueKind.String) is { } obj) return obj;
        text = s;
        return null;
    }

    /// <summary>Der Text als JSON-Objekt; mit <paramref name="lenient"/> auch, wenn nach dem ersten Objekt noch Text folgt (read_artifact: JSON, dann HTML).</summary>
    private static JsonElement? FirstObject(string s, bool lenient)
    {
        if (!s.TrimStart().StartsWith('{')) return null;
        try
        {
            using var doc = JsonDocument.Parse(s);
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc.RootElement.Clone();
        }
        catch (JsonException) { }
        if (!lenient) return null;
        try
        {
            var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(s.TrimStart()));
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc.RootElement.Clone();
        }
        catch (JsonException) { }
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
