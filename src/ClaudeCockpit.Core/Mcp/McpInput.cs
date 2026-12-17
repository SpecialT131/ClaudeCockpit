// McpInput.cs – Eingaben der Werkzeuge von „cockpit-aufgaben“ nach dem Schema des Katalogs prüfen und lesen
// Stand: 2026-12-17
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Geprüfte Eingabe eines Werkzeugs (oberste Ebene, Kopien). Lesen nach dem Typ; ein anderer Typ oder ein fehlendes
/// Feld ergibt null.</summary>
public sealed class McpArgs
{
    private readonly IReadOnlyDictionary<string, JsonElement> _values;

    internal McpArgs(IReadOnlyDictionary<string, JsonElement> values) => _values = values;

    /// <summary>Text des Felds; null, wenn es fehlt, null ist oder kein Text.</summary>
    public string? Text(string key) =>
        _values.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Ganze Zahl des Felds (auch 30.0); null, wenn es fehlt, keine ganze Zahl ist oder nicht in <see cref="int"/> passt.</summary>
    public int? Int(string key) =>
        _values.TryGetValue(key, out var value) && McpInput.WholeNumber(value) is { } number
        && number >= int.MinValue && number <= int.MaxValue
            ? (int)number
            : null;

    /// <summary>Wahrheitswert des Felds; null, wenn es fehlt oder keiner ist.</summary>
    public bool? Bool(string key) => _values.TryGetValue(key, out var value)
        ? value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        }
        : null;

    /// <summary>Die Texte einer Liste (Kopien); null, wenn das Feld fehlt, keine Liste ist oder ein Element kein Text ist.</summary>
    public IReadOnlyList<string>? Texts(string key)
    {
        if (!_values.TryGetValue(key, out var value) || value.ValueKind != JsonValueKind.Array) return null;
        var list = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) return null;
            try
            {
                list.Add(item.GetString()!);
            }
            catch (InvalidOperationException)
            {
                return null;   // einzelnes Ersatzzeichen
            }
        }
        return list;
    }

    /// <summary>Das Feld ist da (auch mit null).</summary>
    public bool Has(string key) => _values.ContainsKey(key);

    /// <summary>Der Wert des Felds als Kopie (z. B. der Takt für AutoTaskStore.ReadDraftSchedule); null, wenn es fehlt.</summary>
    public JsonElement? Raw(string key) => _values.TryGetValue(key, out var value) ? value : null;
}

/// <summary>Prüft Eingaben nach dem Schema des Werkzeugs (Regeln im Kopf der Datei).</summary>
public static class McpInput
{
    /// <summary>Schlüsselwörter, die der Katalog nutzen darf: McpInput deutet die meisten; items, minItems und maxItems nimmt es nur an (keine Auswertung).</summary>
    internal static readonly string[] Keywords =
        ["type", "properties", "required", "additionalProperties", "minimum", "maximum", "maxLength", "description", "items", "minItems", "maxItems"];

    /// <summary>Felder für Rechte oder Ordner, die Claude nie setzen darf; auf oberster Ebene mit eigenem Satz.</summary>
    internal static readonly string[] RightsFields =
        ["approval", "allowed_tools", "allowedTools", "max_budget_usd", "maxBudgetUsd", "permission_mode", "permissionMode", "folder"];

    /// <summary>Ersatz für einen fremden Feldnamen im Protokoll.</summary>
    internal const string UnknownFieldLog = "(unbekanntes Feld)";

    private const int ShownNameMax = 64;

    /// <summary>Die geprüfte Eingabe oder null mit <paramref name="error"/> (Sätze für Claude, eine Zeile).</summary>
    public static McpArgs? Read(McpToolDefinition tool, JsonElement arguments, out string? error) =>
        Read(tool, arguments, out error, out _);

    /// <summary>Wie oben; <paramref name="fields"/> nennt für das Protokoll die Felder mit Fehler (nur bekannte Namen, ein
    /// fremder als „(unbekanntes Feld)“), leer bei Erfolg.</summary>
    internal static McpArgs? Read(McpToolDefinition tool, JsonElement arguments, out string? error, out IReadOnlyList<string> fields) =>
        Read(tool, arguments, RightsFields, out error, out fields);

    /// <summary>Wie oben mit eigener Liste der Felder für Rechte oder Ordner (<paramref name="rightsFields"/>, nur oberste
    /// Ebene, ordinal): ein solches Feld nennt den Satz McpTexts.OwnerOnly; eine leere Liste macht jedes fremde Feld zu
    /// „unbekannt“.</summary>
    internal static McpArgs? Read(McpToolDefinition tool, JsonElement arguments, IReadOnlyCollection<string> rightsFields,
        out string? error, out IReadOnlyList<string> fields)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(rightsFields);
        using var schema = JsonDocument.Parse(tool.InputSchema);
        var problems = new Problems();
        if (arguments.ValueKind != JsonValueKind.Object)
            problems.Add("(Eingabe)", WrongTypeText("", ["object"]));   // der Dispatcher reicht nur Objekte durch
        else
            CheckValue(schema.RootElement, arguments, "", problems, rightsFields);

        if (problems.Count > 0)
        {
            error = string.Join(" ", problems.Messages);
            fields = problems.Fields;
            return null;
        }

        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in arguments.EnumerateObject())
            values[property.Name] = property.Value.Clone();
        error = null;
        fields = [];
        return new McpArgs(values);
    }

    /// <summary>Ganzzahliger Wert einer Zahl (auch 30.0 oder 1e2), sonst null.</summary>
    internal static decimal? WholeNumber(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) && number == decimal.Truncate(number)
            ? number
            : null;

    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Fehler je Feld (höchstens einer), in der Reihenfolge des Auftretens.</summary>
    private sealed class Problems
    {
        private readonly List<string> _messages = [];
        private readonly List<string> _fields = [];

        public int Count => _messages.Count;
        public IReadOnlyList<string> Messages => _messages;
        public IReadOnlyList<string> Fields => _fields;

        /// <summary><paramref name="field"/> = Name für das Protokoll (nur bekannte Namen); ein Satz kommt nur einmal.</summary>
        public void Add(string field, string message)
        {
            if (!_messages.Contains(message)) _messages.Add(message);
            if (!_fields.Contains(field)) _fields.Add(field);
        }
    }

    /// <summary><paramref name="topRights"/> nur auf oberster Ebene gesetzt (die Liste der Rechte-Felder), tiefer null.</summary>
    private static void CheckValue(JsonElement schema, JsonElement value, string path, Problems problems,
        IReadOnlyCollection<string>? topRights = null)
    {
        CheckKeywords(schema, path);
        var types = Types(schema);
        if (types.Length > 0 && !types.Any(t => Matches(t, value)))
        {
            problems.Add(path, WrongTypeText(path, types));
            return;
        }
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                CheckText(schema, value, path, types, problems);
                break;
            case JsonValueKind.Number:
                CheckNumber(schema, value, path, problems);
                break;
            case JsonValueKind.Object:
                CheckObject(schema, value, path, problems, topRights);
                break;
        }
    }

    private static void CheckText(JsonElement schema, JsonElement value, string path, string[] types, Problems problems)
    {
        string text;
        try
        {
            text = value.GetString()!;
        }
        catch (InvalidOperationException)
        {
            problems.Add(path, WrongTypeText(path, types));   // einzelnes Ersatzzeichen: kein gültiger Text
            return;
        }
        if (Limit(schema, "maxLength") is { } maxLength && text.Length > maxLength)
            problems.Add(path, McpTexts.TooLong(Shown(path), (int)maxLength));
    }

    private static void CheckNumber(JsonElement schema, JsonElement value, string path, Problems problems)
    {
        var minimum = Limit(schema, "minimum");
        var maximum = Limit(schema, "maximum");
        if (!value.TryGetDecimal(out var number))
        {
            // nur beim Typ number möglich (integer verlangt einen ganzzahligen decimal-Wert): Grenzen gelten trotzdem
            if (minimum is not null || maximum is not null) problems.Add(path, McpTexts.OutOfRange(Shown(path), minimum, maximum));
            return;
        }
        if (number < minimum || number > maximum)
            problems.Add(path, McpTexts.OutOfRange(Shown(path), minimum, maximum));
        else if (!Types(schema).Contains("number") && (number < int.MinValue || number > int.MaxValue))
            problems.Add(path, McpTexts.NumberTooLarge(Shown(path)));   // integer: McpArgs.Int liest nur int
    }

    private static void CheckObject(JsonElement schema, JsonElement value, string path, Problems problems,
        IReadOnlyCollection<string>? topRights)
    {
        var properties = schema.TryGetProperty("properties", out var declared) ? declared : default;
        var closed = false;
        if (schema.TryGetProperty("additionalProperties", out var additional))
        {
            if (additional.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidOperationException($"Schema „{path}“: additionalProperties nur als true oder false.");
            closed = additional.ValueKind == JsonValueKind.False;
        }
        var known = properties.ValueKind == JsonValueKind.Object
            ? properties.EnumerateObject().Select(p => p.Name).ToArray()
            : [];

        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            string name;
            try
            {
                name = property.Name;
            }
            catch (InvalidOperationException)
            {
                problems.Add(Join(path, UnknownFieldLog), McpTexts.InvalidFieldName);   // einzelnes Ersatzzeichen im Namen
                continue;
            }
            present.Add(name);
            if (properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(name, out var propertySchema))
                CheckValue(propertySchema, property.Value, Join(path, name), problems);
            else if (topRights is not null && topRights.Contains(name, StringComparer.Ordinal))
                problems.Add(name, McpTexts.OwnerOnly);
            else if (closed)
                problems.Add(Join(path, UnknownFieldLog), McpTexts.UnknownField(Join(path, Shown(name)), known));
        }

        if (schema.TryGetProperty("required", out var required))
        {
            if (required.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException($"Schema „{path}“: required ist keine Liste.");
            foreach (var item in required.EnumerateArray())
            {
                var name = item.GetString() ?? throw new InvalidOperationException($"Schema „{path}“: required mit null.");
                if (!present.Contains(name)) problems.Add(Join(path, name), McpTexts.MissingField(Join(path, name)));
            }
        }
    }

    /// <summary>Nur die gedeuteten Schlüsselwörter (Kopf); ein anderes ist ein Fehler des Katalogs.</summary>
    private static void CheckKeywords(JsonElement schema, string path)
    {
        if (schema.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException($"Schema „{path}“ ist kein Objekt.");
        foreach (var keyword in schema.EnumerateObject())
            if (!Keywords.Contains(keyword.Name, StringComparer.Ordinal))
                throw new InvalidOperationException($"Schema „{path}“ nutzt das Schlüsselwort „{keyword.Name}“, das McpInput nicht deutet.");
    }

    private static string[] Types(JsonElement schema)
    {
        if (!schema.TryGetProperty("type", out var type)) return [];
        var names = type.ValueKind switch
        {
            JsonValueKind.String => [type.GetString()!],
            JsonValueKind.Array => type.EnumerateArray().Select(t => t.GetString()
                ?? throw new InvalidOperationException("Schema: type mit null.")).ToArray(),
            _ => throw new InvalidOperationException("Schema: type ist weder Text noch Liste."),
        };
        foreach (var name in names)
            if (name is not ("string" or "integer" or "number" or "boolean" or "object" or "array" or "null"))
                throw new InvalidOperationException($"Schema: unbekannter Typ „{name}“.");
        return names;
    }

    private static bool Matches(string type, JsonElement value) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String,
        "integer" => WholeNumber(value) is not null,   // ganzzahlig und als decimal darstellbar, sonst „keine ganze Zahl“
        "number" => value.ValueKind == JsonValueKind.Number,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => false,
    };

    private static decimal? Limit(JsonElement schema, string keyword)
    {
        if (!schema.TryGetProperty(keyword, out var limit)) return null;
        return limit.ValueKind == JsonValueKind.Number && limit.TryGetDecimal(out var number)
            ? number
            : throw new InvalidOperationException($"Schema: {keyword} ist keine Zahl.");
    }

    private static string WrongTypeText(string path, IReadOnlyList<string> types)
    {
        var words = types.Select(t => t switch
        {
            "string" => "ein Text",
            "integer" => "eine ganze Zahl",
            "number" => "eine Zahl",
            "boolean" => "true oder false",
            "object" => "ein Objekt",
            "array" => "eine Liste",
            _ => "null",
        });
        return path.Length == 0
            ? $"Die Eingabe muss {string.Join(" oder ", words)} sein."
            : McpTexts.WrongType(Shown(path), string.Join(" oder ", words));
    }

    private static string Join(string path, string name) => path.Length == 0 ? name : path + "." + name;

    /// <summary>Ein Name aus Claudes Eingabe für die Meldung: eine Zeile ohne Steuerzeichen, höchstens 64 Zeichen.</summary>
    private static string Shown(string name) => TextUtil.CleanLine(name, ShownNameMax);
}
