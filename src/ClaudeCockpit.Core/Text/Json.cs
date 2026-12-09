// Json.cs – sichere Zugriffe auf JsonElement (fehlende Felder, falsche Typen, ungültiger Text)
// Stand: 2026-10-24
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ClaudeCockpit.Core.Text;

public static class Json
{
    private const char Replacement = '�';

    public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    public static bool TryGet(this JsonElement e, string name, out JsonElement value)
    {
        value = default;
        if (e.ValueKind != JsonValueKind.Object) return false;
        try
        {
            return e.TryGetProperty(name, out value);
        }
        catch (InvalidOperationException)
        {
            return TryGetByScan(e, name, out value);
        }
    }

    /// <summary>Gültiger Text eines JSON-Strings; keine Zeichenkette oder ein einsames Ersatzzeichen → false.</summary>
    public static bool TryGetString(this JsonElement v, [NotNullWhen(true)] out string? value)
    {
        value = null;
        if (v.ValueKind != JsonValueKind.String) return false;
        try
        {
            value = v.GetString();
            return value is not null;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Text eines JSON-Strings, jedes einsame Ersatzzeichen durch U+FFFD ersetzt; keine Zeichenkette → null.</summary>
    public static string? GetStringOrReplacement(this JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.String) return null;
        if (v.TryGetString(out var s)) return s;
        try
        {
            return DecodeReplacing(v.GetRawText());
        }
        catch (InvalidOperationException)
        {
            return null; // ungültiges UTF-8 in einem aus Bytes geparsten Dokument
        }
    }

    /// <summary>Name der Eigenschaft, jedes einsame Ersatzzeichen durch U+FFFD ersetzt.</summary>
    public static string NameOrReplacement(this JsonProperty p)
    {
        try
        {
            return p.Name;
        }
        catch (InvalidOperationException)
        {
            try
            {
                return DecodeReplacing(p.ToString()); // roh: "name":wert – dekodiert bis zum Ende des Namens
            }
            catch (InvalidOperationException)
            {
                return Replacement.ToString();
            }
        }
    }

    /// <summary>String-Wert oder null; Zahlen/Booleans werden als Text geliefert; einsame Ersatzzeichen → U+FFFD.</summary>
    public static string? Str(this JsonElement e, string name) =>
        e.TryGet(name, out var v) ? Text(v, replaceInvalid: true) : null;

    /// <summary>Wie <see cref="Str"/>, aber ein Text mit einsamem Ersatzzeichen ergibt null (ungültig).</summary>
    public static string? StrictStr(this JsonElement e, string name) =>
        e.TryGet(name, out var v) ? Text(v, replaceInvalid: false) : null;

    /// <summary>Nicht leerer JSON-Text eines Feldes, ersetzend (einsame Ersatzzeichen → U+FFFD); anders als
    /// <see cref="Str"/> ergeben Zahlen, Wahrheitswerte, Objekte und nur Leerraum null. Für Anzeigetext aus Hook-Eingaben
    /// und Protokollen (<c>AttentionText</c>, <c>MainTranscriptMonitor</c>).</summary>
    public static string? TextOf(this JsonElement e, string name) =>
        e.TryGet(name, out var v) && v.GetStringOrReplacement() is { } s && !string.IsNullOrWhiteSpace(s) ? s : null;

    public static long Long(this JsonElement e, string name)
    {
        if (!e.TryGet(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)) return l;
        if (v.TryGetString(out var s) && long.TryParse(s, out l)) return l;
        return 0;
    }

    public static bool Bool(this JsonElement e, string name) =>
        e.TryGet(name, out var v) && v.ValueKind == JsonValueKind.True;

    public static JsonElement? Obj(this JsonElement e, string name) =>
        e.TryGet(name, out var v) && v.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? v : null;

    /// <summary>Kompakte Darstellung beliebiger Werte (für Parameterlisten).</summary>
    public static string Compact(JsonElement v) => v.ValueKind == JsonValueKind.String
        ? v.GetStringOrReplacement() ?? string.Empty
        : v.GetRawText();

    /// <summary>Feld, das als Objekt oder als JSON-String vorliegen kann (z. B. tool_response).</summary>
    public static JsonElement? ObjOrJsonString(this JsonElement e, string name)
    {
        if (!e.TryGet(name, out var v)) return null;
        if (v.ValueKind is JsonValueKind.Object or JsonValueKind.Array) return v;
        if (v.ValueKind == JsonValueKind.String)
        {
            var s = v.GetStringOrReplacement();
            if (!string.IsNullOrWhiteSpace(s) && (s.TrimStart().StartsWith('{') || s.TrimStart().StartsWith('[')))
            {
                try
                {
                    using var doc = JsonDocument.Parse(s);
                    return doc.RootElement.Clone();
                }
                catch (JsonException) { return v; }
            }
            return v;
        }
        return null;
    }

    private static string? Text(JsonElement v, bool replaceInvalid) => v.ValueKind switch
    {
        JsonValueKind.String => replaceInvalid ? v.GetStringOrReplacement() : v.TryGetString(out var s) ? s : null,
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => v.GetRawText(),
        _ => null,
    };

    private static bool TryGetByScan(JsonElement e, string name, out JsonElement value)
    {
        value = default;
        var found = false;
        foreach (var p in e.EnumerateObject())
        {
            bool match;
            try
            {
                match = p.NameEquals(name);
            }
            catch (InvalidOperationException)
            {
                continue; // ungültiger Name: gleicht keinem gültigen
            }
            if (match)
            {
                value = p.Value; // der letzte gilt, wie bei TryGetProperty
                found = true;
            }
        }
        return found;
    }

    /// <summary>
    /// Dekodiert ein JSON-Stringliteral, das der Parser schon geprüft hat (beginnt mit '"', nur gültige Escapes), bis
    /// zu seinem schließenden '"' und ersetzt danach jedes einsame Ersatzzeichen durch U+FFFD.
    /// </summary>
    private static string DecodeReplacing(ReadOnlySpan<char> literal)
    {
        var sb = new StringBuilder(literal.Length);
        for (var i = 1; i < literal.Length; i++)
        {
            var c = literal[i];
            if (c == '"') break;
            if (c == '\\' && i + 1 < literal.Length)
            {
                c = literal[++i];
                if (c == 'u' && i + 4 < literal.Length)
                {
                    var hex = literal.Slice(i + 1, 4);
                    sb.Append(ushort.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code)
                        ? (char)code
                        : Replacement);
                    i += 4;
                    continue;
                }
                c = c switch { 'b' => '\b', 'f' => '\f', 'n' => '\n', 'r' => '\r', 't' => '\t', _ => c };
            }
            sb.Append(c);
        }

        for (var i = 0; i < sb.Length; i++)
        {
            if (char.IsHighSurrogate(sb[i]) && i + 1 < sb.Length && char.IsLowSurrogate(sb[i + 1]))
                i++;
            else if (char.IsSurrogate(sb[i]))
                sb[i] = Replacement;
        }
        return sb.ToString();
    }
}
