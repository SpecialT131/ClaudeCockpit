// ConfigEdit.cs – Werte in config.json als gezielte Textänderung setzen: Kommentare, Reihenfolge, Einrückung und Nachkommas
//                 bleiben
// Stand: 2026-11-05
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClaudeCockpit.Core.Config;

public static class ConfigEdit
{
    private const string DefaultUnit = "  ";

    private static readonly JsonReaderOptions ReaderOptions = new()
    {
        CommentHandling = JsonCommentHandling.Allow,
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions WriteOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Setzt Werte von Schlüsseln der obersten Ebene (<c>"theme"</c>) und verschachtelten Schlüsseln (<c>"editor.preset"</c>)
    /// im Text; Kommentare, Reihenfolge, Einrückung bleiben. Fehlender Text → neues Objekt. null, wenn der Text kein
    /// JSON-Objekt ist (dann nichts schreiben).
    /// </summary>
    public static string? SetValues(string? text, IReadOnlyList<KeyValuePair<string, string?>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return SetJsonValues(text, [.. values.Select(v => new KeyValuePair<string, JsonNode?>(v.Key, v.Value is null ? null : JsonValue.Create(v.Value)))]);
    }

    /// <summary>
    /// Wie <see cref="SetValues(string?, IReadOnlyList{KeyValuePair{string, string}})"/>, aber mit beliebigen JSON-Werten
    /// (Zahl, Objektliste wie <c>archive.projects</c>); null als Wert schreibt <c>null</c>.
    /// </summary>
    public static string? SetJsonValues(string? text, IReadOnlyList<KeyValuePair<string, JsonNode?>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var members = Group(values);
        return text is null ? SetValues(members, "{}") + "\n" : SetValues(members, text);
    }

    private static string? SetValues(List<RootMember> members, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var keysOf = members.OfType<Section>()
            .ToDictionary(s => s.Name, s => s.Values.Select(v => v.Key).ToList(), StringComparer.Ordinal);
        var found = new Dictionary<string, ObjectSpan?>(StringComparer.Ordinal);
        ObjectSpan root;
        try
        {
            var reader = new Utf8JsonReader(bytes, isFinalBlock: true, new JsonReaderState(ReaderOptions));
            if (!ReadValue(ref reader) || reader.TokenType != JsonTokenType.StartObject) return null;
            root = ReadObject(ref reader, [.. members.Select(m => m.Name)], keysOf, found);
            // Danach nur Kommentare und Leerraum (anderen Inhalt meldet der Leser selbst als Fehler).
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.Comment) return null;
            }
        }
        catch (JsonException)
        {
            return null;
        }

        var eol = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var unit = root.FirstNameStart >= 0 && LineIndent(bytes, root.FirstNameStart) is { Length: > 0 } first ? first : DefaultUnit;
        var edits = new List<Edit>();
        var rootMissing = new List<MemberText>();   // fehlende Schlüssel der obersten Ebene und neue Abschnitte, in Listenreihenfolge

        foreach (var member in members)
        {
            if (member is TopValue top)
            {
                if (root.Values.TryGetValue(top.Name, out var span)) edits.Add(new Edit(span.Start, span.End - span.Start, Json(top.Value)));
                else rootMissing.Add(_ => Member(top.Name, top.Value));
                continue;
            }

            var section = (Section)member;
            if (!found.TryGetValue(section.Name, out var obj))
            {
                rootMissing.Add(layout => SectionText(section, layout, unit));
                continue;
            }
            if (obj is null) return null;   // der Abschnitt, den ConfigStore.Load liest, ist kein Objekt

            var missing = new List<MemberText>();
            foreach (var (key, value) in section.Values)
            {
                if (obj.Values.TryGetValue(key, out var span)) edits.Add(new Edit(span.Start, span.End - span.Start, Json(value)));
                else missing.Add(_ => Member(key, value));
            }
            if (missing.Count > 0) edits.Add(Insert(bytes, obj, isRoot: false, unit, eol, missing));
        }

        if (rootMissing.Count > 0) edits.Add(Insert(bytes, root, isRoot: true, unit, eol, rootMissing));

        return Apply(bytes, edits);
    }

    // ------------------------------------------------------------------ Lesen

    /// <summary>Lage eines Objekts im Text (Byte-Positionen): <c>{</c>, <c>}</c>, Name des ersten und letzten Mitglieds, Ende
    /// des letzten Werts und die Wertspannen der gesuchten Schlüssel (der letzte gilt).</summary>
    private sealed class ObjectSpan(int open)
    {
        public int Open { get; } = open;
        public int Close { get; set; } = -1;
        public int FirstNameStart { get; set; } = -1;
        public int LastNameStart { get; set; } = -1;
        public int LastValueEnd { get; set; } = -1;
        public Dictionary<string, (int Start, int End)> Values { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// Liest die Mitglieder eines Objekts (der Leser steht auf <c>{</c>, danach auf <c>}</c>; ungültiges JSON →
    /// <see cref="JsonException"/>). Wurzel (<paramref name="keysOf"/> gesetzt): ein Mitglied, dessen Name in
    /// <paramref name="keysOf"/> steht, ist ein Abschnitt und kommt nach <paramref name="found"/> (null = kein Objekt; der
    /// letzte gleichnamige gilt). Jedes andere Mitglied mit einem der <paramref name="names"/> – in der Wurzel ein Schlüssel
    /// der obersten Ebene, in einem Abschnitt ein Schlüssel – merkt seine Wertspanne (der letzte gleichnamige gilt).
    /// </summary>
    private static ObjectSpan ReadObject(ref Utf8JsonReader reader, List<string> names,
        Dictionary<string, List<string>>? keysOf, Dictionary<string, ObjectSpan?>? found)
    {
        var obj = new ObjectSpan(checked((int)reader.TokenStartIndex));
        while (true)
        {
            if (!reader.Read()) throw new JsonException("Unvollständiges Objekt.");
            if (reader.TokenType == JsonTokenType.Comment) continue;
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                obj.Close = checked((int)reader.TokenStartIndex);
                return obj;
            }

            var nameStart = checked((int)reader.TokenStartIndex);
            var match = Match(ref reader, names);
            if (obj.FirstNameStart < 0) obj.FirstNameStart = nameStart;
            obj.LastNameStart = nameStart;

            if (!ReadValue(ref reader)) throw new JsonException("Wert fehlt.");
            var valueStart = checked((int)reader.TokenStartIndex);
            if (match is not null && found is not null && keysOf is not null && keysOf.TryGetValue(match, out var keys))
            {
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    found[match] = ReadObject(ref reader, keys, null, null);
                }
                else
                {
                    SkipValue(ref reader);
                    found[match] = null;
                }
            }
            else
            {
                SkipValue(ref reader);
                if (match is not null) obj.Values[match] = (valueStart, checked((int)reader.BytesConsumed));
            }
            obj.LastValueEnd = checked((int)reader.BytesConsumed);
        }
    }

    /// <summary>Nächstes Token außer Kommentaren; false am Ende.</summary>
    private static bool ReadValue(ref Utf8JsonReader reader)
    {
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.Comment) return true;
        }
        return false;
    }

    /// <summary>Steht der Leser auf <c>{</c> oder <c>[</c>, bis zum passenden Ende; sonst nichts.</summary>
    private static void SkipValue(ref Utf8JsonReader reader)
    {
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) reader.Skip();
    }

    /// <summary>Welcher der Namen dem Eigenschaftsnamen gleicht (nach dem Entschlüsseln von Escapes); keiner → null.</summary>
    private static string? Match(ref Utf8JsonReader reader, List<string> names)
    {
        foreach (var name in names)
        {
            try
            {
                if (reader.ValueTextEquals(name)) return name;
            }
            catch (InvalidOperationException)
            {
                return null;   // einsames Ersatzzeichen im Namen: gleicht keinem (wie Json.TryGet)
            }
        }
        return null;
    }

    // ------------------------------------------------------------------ Schreiben

    private sealed record Edit(int Position, int Length, string Text);

    /// <summary>Ein Mitglied der Wurzel, das gesetzt werden soll: ein Schlüssel der obersten Ebene oder ein Abschnitt.</summary>
    private abstract record RootMember(string Name);

    /// <summary>Schlüssel der obersten Ebene (<c>"theme"</c>) mit seinem Wert.</summary>
    private sealed record TopValue(string Name, JsonNode? Value) : RootMember(Name);

    /// <summary>Abschnitt (<c>"editor"</c>) mit den Schlüsseln darin.</summary>
    private sealed record Section(string Name, List<(string Key, JsonNode? Value)> Values) : RootMember(Name);

    /// <summary>Wie ein Mitglied stehen soll: einzeilig, sonst mit der Einrückung seiner Zeile und Zeilenende.</summary>
    private readonly record struct Layout(bool SingleLine, string Indent, string Eol);

    /// <summary>Text eines Mitglieds ohne führende Einrückung.</summary>
    private delegate string MemberText(Layout layout);

    /// <summary>Gruppiert in Schlüssel der obersten Ebene und Abschnitte (Reihenfolge des ersten Vorkommens); ein mehrfach
    /// genannter Schlüssel behält seine Stelle und bekommt den letzten Wert. Ungültige Schlüssel (Regeln im Kopf) →
    /// <see cref="ArgumentException"/>.</summary>
    private static List<RootMember> Group(IReadOnlyList<KeyValuePair<string, JsonNode?>> values)
    {
        var members = new List<RootMember>();
        foreach (var (key, value) in values)
        {
            if (key is null) throw new ArgumentException("Ein Schlüssel ist null.", nameof(values));
            var dot = key.IndexOf('.');
            if (key.Length == 0 || dot == 0 || dot == key.Length - 1 || (dot > 0 && key.IndexOf('.', dot + 1) >= 0))
                throw new ArgumentException($"Schlüssel „{key}“ ist weder „schlüssel“ noch „abschnitt.schlüssel“.", nameof(values));

            var isTop = dot < 0;
            var name = isTop ? key : key[..dot];
            var at = members.FindIndex(m => m.Name == name);
            if (at >= 0 && (members[at] is TopValue) != isTop)
                throw new ArgumentException($"„{name}“ ist in derselben Liste Schlüssel und Abschnitt.", nameof(values));

            if (isTop)
            {
                if (at >= 0) members[at] = new TopValue(name, value);
                else members.Add(new TopValue(name, value));
                continue;
            }

            var inner = key[(dot + 1)..];
            Section section;
            if (at >= 0) section = (Section)members[at];
            else members.Add(section = new Section(name, []));
            var index = section.Values.FindIndex(v => v.Key == inner);
            if (index >= 0) section.Values[index] = (inner, value);
            else section.Values.Add((inner, value));
        }
        return members;
    }

    /// <summary>Mitglieder in <paramref name="obj"/> einfügen (Regeln im Kopf).</summary>
    private static Edit Insert(byte[] bytes, ObjectSpan obj, bool isRoot, string unit, string eol, List<MemberText> members)
    {
        var singleLine = Array.IndexOf(bytes, (byte)'\n', obj.Open, obj.Close - obj.Open) < 0;
        if (obj.LastValueEnd >= 0)
        {
            if (singleLine)
                return new Edit(obj.LastValueEnd, 0, string.Concat(members.Select(m => ", " + m(new Layout(true, "", eol)))));
            var indent = LineIndent(bytes, obj.LastNameStart);
            return new Edit(obj.LastValueEnd, 0,
                string.Concat(members.Select(m => "," + eol + indent + m(new Layout(false, indent, eol)))));
        }

        // Leeres Objekt: hinter „{“; nur Leerraum innen wird ersetzt.
        var interiorBlank = true;
        for (var i = obj.Open + 1; i < obj.Close; i++)
        {
            if (bytes[i] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')) { interiorBlank = false; break; }
        }
        var interiorLength = interiorBlank ? obj.Close - obj.Open - 1 : 0;
        if (singleLine && !isRoot)
        {
            var inline = " " + string.Join(", ", members.Select(m => m(new Layout(true, "", eol))));
            return new Edit(obj.Open + 1, interiorLength, interiorBlank ? inline + " " : inline);
        }
        var objIndent = LineIndent(bytes, obj.Open);
        var memberIndent = objIndent + unit;
        var block = eol + string.Join("," + eol, members.Select(m => memberIndent + m(new Layout(false, memberIndent, eol))));
        return new Edit(obj.Open + 1, interiorLength, interiorBlank ? block + eol + objIndent : block);
    }

    /// <summary><c>"abschnitt": { … }</c> – einzeilig oder mehrzeilig mit (Einrückung + Einheit).</summary>
    private static string SectionText(Section section, Layout layout, string unit)
    {
        if (layout.SingleLine)
            return Json(section.Name) + ": { " + string.Join(", ", section.Values.Select(v => Member(v.Key, v.Value))) + " }";
        var inner = layout.Indent + unit;
        return Json(section.Name) + ": {" + layout.Eol
            + string.Join("," + layout.Eol, section.Values.Select(v => inner + Member(v.Key, v.Value))) + layout.Eol
            + layout.Indent + "}";
    }

    private static string Member(string key, JsonNode? value) => Json(key) + ": " + Json(value);

    private static string Json(JsonNode? value) => value is null ? "null" : value.ToJsonString(WriteOptions);

    private static string Json(string value) => JsonSerializer.Serialize(value, WriteOptions);

    /// <summary>Leerraum (Leerzeichen, Tabulator) am Anfang der Zeile, in der <paramref name="position"/> liegt.</summary>
    private static string LineIndent(byte[] bytes, int position)
    {
        var start = position;
        while (start > 0 && bytes[start - 1] != (byte)'\n') start--;
        var end = start;
        while (end < bytes.Length && bytes[end] is (byte)' ' or (byte)'\t') end++;
        return Encoding.UTF8.GetString(bytes, start, end - start);
    }

    /// <summary>Wendet die Änderungen an (sie überlappen nicht; gleiche Position in der Reihenfolge der Liste).</summary>
    private static string Apply(byte[] bytes, List<Edit> edits)
    {
        using var output = new MemoryStream(bytes.Length + 256);
        var cursor = 0;
        foreach (var edit in edits.Select((e, i) => (e, i)).OrderBy(x => x.e.Position).ThenBy(x => x.i).Select(x => x.e))
        {
            output.Write(bytes, cursor, edit.Position - cursor);
            output.Write(Encoding.UTF8.GetBytes(edit.Text));
            cursor = edit.Position + edit.Length;
        }
        output.Write(bytes, cursor, bytes.Length - cursor);
        return Encoding.UTF8.GetString(output.GetBuffer(), 0, checked((int)output.Length));
    }
}
